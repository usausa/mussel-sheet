namespace MusselSheet.Internal;

using System.Runtime.CompilerServices;

internal interface ISheetBinding
{
    bool IsApplying { get; }

    void OnSheetChanged(SheetChangedEventArgs e, ValueCells? targets);

    BoundCell? FindBound(int row, int column);

    bool HoldsRow(SheetRow row);

    bool HoldsReadOnlyItem(SheetRow row);

    bool HasEmptyListAt(int index);
}

internal interface IRowsBinding
{
    void OnValues(ValueCells cells);

    void OnRowsInserted(int index, int count);

    void OnRowsRemoved(int index, int count, IReadOnlyList<SheetRow> removed);

    void OnColumnsInserted(int index, int count);

    void Remember(SheetChangedEventArgs e);

    void OnSourceChanged(string? name, bool reload);

    BoundCell? FindBound(int row, int column);

    CellRange Frame { get; }

    bool Holds(SheetRow row);

    bool HoldsReadOnlyItem(SheetRow row);

    bool IsEmptyAt(int index);

    void Detach();
}

internal readonly record struct BoundCell(object? Target, BoundProperty Property);

internal sealed record Refusal(BindingSync Owner, BoundProperty Property, string Message, WeakReference? Keeper);

internal sealed class ValueCells(SheetRow[] rows, SheetColumn[] columns)
{
    public SheetRow[] Rows { get; } = rows;

    public bool Contains(SheetColumn column) => Array.IndexOf(columns, column) >= 0;

    public bool Contains(SheetRow row, SheetColumn column) => (Array.IndexOf(Rows, row) >= 0) && Contains(column);

    public CellRange? CurrentRange(Sheet sheet)
    {
        var top = Int32.MaxValue;
        var bottom = -1;
        foreach (var row in Rows)
        {
            if (sheet.Contains(row))
            {
                top = Math.Min(top, row.Index);
                bottom = Math.Max(bottom, row.Index);
            }
        }

        var left = Int32.MaxValue;
        var right = -1;
        foreach (var column in columns)
        {
            if (sheet.Contains(column))
            {
                left = Math.Min(left, column.Index);
                right = Math.Max(right, column.Index);
            }
        }

        return (bottom < 0) || (right < 0) ? null : new CellRange(top, left, bottom, right);
    }
}

internal sealed class BindingSync
{
    private readonly ConditionalWeakTable<CellData, object?> remembered = [];

    private int applying;

    public BindingSync(Sheet sheet)
    {
        Sheet = sheet;
    }

    public Sheet Sheet { get; }

    public bool IsDetached { get; set; }

    // True while the binding itself changes the sheet, so it can ignore the resulting change notifications
    public bool IsApplying => applying > 0;

    // The computations run after the binding is done, so it writes their results to the properties
    public void Apply(Action action)
    {
        using var held = Sheet.HoldComputations();
        applying++;
        try
        {
            action();
        }
        finally
        {
            applying--;
        }
    }

    // Skips values the property type cannot take; a setter exception becomes the error mark; true when the cell is to show the property back
    public bool Write(object target, BoundProperty property, SheetRow row, SheetColumn column)
    {
        if (!property.CanWrite || !IsCurrent(row, column) || !property.TryConvert(Sheet.GetValue(row.Index, column.Index), target, out var value))
        {
            return false;
        }

        var held = Equals(property.Get(target), value);
        var error = held ? null : AppCall.Catch((property, target, value), static x => x.property.Set(x.target, x.value))?.Message;
        var kept = (error is not null) && Holds(target, property, value);

        // The setter can insert or delete rows and columns, so the cell is found again
        if (!IsCurrent(row, column))
        {
            return false;
        }

        if (error is not null)
        {
            if (!Sheet.IsFailed(row.Index, column.Index))
            {
                Sheet.Refuse(row, column, new Refusal(this, property, error, kept ? new WeakReference(target) : null));
            }

            return false;
        }

        Sheet.Accept(row, column, property, held ? target : null);
        return true;
    }

    private static bool Holds(object target, BoundProperty property, object? value)
    {
        var holds = false;
        AppCall.Catch(() => holds = Equals(property.Get(target), value), static x => x());
        return holds;
    }

    public void Show(object target, BoundProperty property, int row, int column)
    {
        if (Sheet.FindComputation(row, column) is { } computation)
        {
            computation.WriteLater(Sheet.Rows[row]);
        }
        else
        {
            ShowValue(target, property, row, column);
        }
    }

    public void Remember(object target, BoundProperty property, CellData? data)
    {
        if (data?.Error is not null)
        {
            remembered.AddOrUpdate(data, property.Get(target));
        }
    }

    public void ShowRestored(object target, BoundProperty property, int row, int column)
    {
        if ((Sheet.Rows[row].Cells[column] is { } data) && remembered.TryGetValue(data, out var before))
        {
            remembered.Remove(data);
            if (Equals(property.Get(target), before))
            {
                return;
            }
        }

        Show(target, property, row, column);
    }

    public void ShowWritten(object target, BoundProperty property, int row, int column)
    {
        if (!Sheet.IsFailed(row, column))
        {
            ShowValue(target, property, row, column);
        }
    }

    // Does nothing when the value is the same, which keeps the typed text and the error mark; a covered cell holds no value
    private void ShowValue(object target, BoundProperty property, int row, int column)
    {
        var value = property.Get(target);
        if (!Sheet.IsCovered(row, column) && !property.IsSame(Sheet.GetValue(row, column), value))
        {
            Apply(() => Sheet.SetValue(row, column, value));
        }
    }

    private bool IsCurrent(SheetRow row, SheetColumn column) => Sheet.Contains(row) && Sheet.Contains(column);

    public void Clear(int row, int column)
    {
        if ((Sheet.GetValue(row, column) is not null) && (Sheet.FindComputation(row, column) is null))
        {
            Apply(() => Sheet.SetValue(row, column, null));
        }
    }
}
