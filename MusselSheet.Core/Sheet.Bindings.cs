namespace MusselSheet;

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using MusselSheet.Internal;

public sealed partial class Sheet
{
    private readonly List<ISheetBinding> bindings = [];

    private readonly ConditionalWeakTable<SheetRow, Dictionary<SheetColumn, Refusal>> refusals = [];

    internal event EventHandler? Rebound;

    // Rows and columns inserted or deleted, raised at once even inside BeginUpdate
    internal event EventHandler<SheetChangedEventArgs>? Restructured;

    internal IRowsBinding? ChangingList { get; set; }

    public SheetBinding<T> Bind<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T source)
        where T : class
    {
        var binding = new SheetBinding<T>(this, source);
        bindings.Add(binding);
        return binding;
    }

    internal void Unbind(ISheetBinding binding) => bindings.Remove(binding);

    internal void OnRebound() => Rebound?.Invoke(this, EventArgs.Empty);

    internal bool IsListRow(SheetRow row)
    {
        foreach (var binding in bindings)
        {
            if (binding.HoldsRow(row))
            {
                return true;
            }
        }

        return false;
    }

    internal bool HoldsReadOnlyItem(SheetRow row)
    {
        foreach (var binding in bindings)
        {
            if (binding.HoldsReadOnlyItem(row))
            {
                return true;
            }
        }

        return false;
    }

    internal bool HasEmptyListAt(int index)
    {
        foreach (var binding in bindings)
        {
            if (binding.HasEmptyListAt(index))
            {
                return true;
            }
        }

        return false;
    }

    internal BoundCell? FindBinding(int row, int column)
    {
        foreach (var binding in bindings)
        {
            if (binding.FindBound(row, column) is { } bound)
            {
                return bound;
            }
        }

        return null;
    }

    // Removed rows and columns live on for undo with their old index, so membership is checked by identity
    internal bool Contains(SheetRow row) => (row.Index < rowList.Count) && ReferenceEquals(rowList[row.Index], row);

    internal bool Contains(SheetColumn column) => (column.Index < columnList.Count) && ReferenceEquals(columnList[column.Index], column);

    internal bool Contains(ISizedLine line) => line is SheetRow row ? Contains(row) : (line is SheetColumn column) && Contains(column);

    internal void InsertRowsLike(int index, int count, SheetRow source)
    {
        var after = source.Index >= index ? source.Index + count : source.Index;
        PutRows(index, CreateRows(count, source.Height), RangeTransform.Insert(settings.Rules, Axis.Row, index, count, true, after), RangeTransform.InsertMerges(merges, Axis.Row, index, count), after);
    }

    // The setters can insert or delete rows and columns, so the cells of the range are taken before any binding writes
    private ValueCells? CellsFor(SheetChangedEventArgs e) =>
        (e.Kind == SheetChangeKind.Values) && (e.Range is { } range) && bindings.Exists(static x => !x.IsApplying) ? CellsOf(range) : null;

    internal void Refuse(SheetRow row, SheetColumn column, Refusal refusal)
    {
        refusals.GetOrCreateValue(row)[column] = refusal;
        SetError(row.Index, column.Index, refusal.Message);
    }

    internal void Accept(SheetRow row, SheetColumn column, BoundProperty property, object? holder)
    {
        if (!refusals.TryGetValue(row, out var refused) || !refused.TryGetValue(column, out var refusal))
        {
            return;
        }

        if ((!ReferenceEquals(refusal.Property, property) && !refusal.Owner.IsDetached) || ((holder is not null) && ReferenceEquals(refusal.Keeper?.Target, holder)))
        {
            return;
        }

        refused.Remove(column);
        if ((FindComputation(row.Index, column.Index) is not null) && String.Equals(row.Cells[column.Index]?.Error, refusal.Message, StringComparison.Ordinal))
        {
            SetError(row.Index, column.Index, null);
        }
    }

    internal void WriteComputed(SheetRow[] rows, SheetColumn column) =>
        NotifyBindings(new SheetChangedEventArgs(SheetChangeKind.Values), new ValueCells(rows, [column]));

    // Bindings are told right away, even inside BeginUpdate
    private void NotifyBindings(SheetChangedEventArgs e, ValueCells? cells)
    {
        if (bindings.Count == 0)
        {
            return;
        }

        foreach (var binding in bindings.ToArray())
        {
            binding.OnSheetChanged(e, cells);
        }
    }

    private ValueCells CellsOf(CellRange range)
    {
        var top = Math.Max(range.Top, 0);
        var left = Math.Max(range.Left, 0);
        var rows = CollectionsMarshal.AsSpan(rowList)[top..Math.Max(Math.Min(range.Bottom + 1, rowList.Count), top)];
        var columns = CollectionsMarshal.AsSpan(columnList)[left..Math.Max(Math.Min(range.Right + 1, columnList.Count), left)];
        return new ValueCells(rows.ToArray(), columns.ToArray());
    }
}
