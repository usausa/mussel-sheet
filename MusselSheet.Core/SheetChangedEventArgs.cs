namespace MusselSheet;

using MusselSheet.Internal;

public sealed class SheetChangedEventArgs : EventArgs
{
    public SheetChangeKind Kind { get; }

    public CellRange? Range { get; }

    public int Index { get; }

    public int Count { get; }

    internal IReadOnlyList<SheetRow> RemovedRows { get; init; } = [];

    internal IReadOnlyList<SheetColumn> RemovedColumns { get; init; } = [];

    internal IReadOnlyDictionary<SheetRow, CellData?[]>? RemovedCells { get; init; }

    internal int? InheritedFrom { get; init; }

    public SheetChangedEventArgs(SheetChangeKind kind, CellRange? range = null, int index = 0, int count = 0)
    {
        Kind = kind;
        Range = range;
        Index = index;
        Count = count;
    }

    internal CellData? RemovedCell(SheetRow row, SheetColumn column)
    {
        if (IsAt(RemovedRows, row.Index - Index, row))
        {
            return row.Sheet.Contains(column) ? row.Cells[column.Index] : null;
        }

        return IsAt(RemovedColumns, column.Index - Index, column) && (RemovedCells?.GetValueOrDefault(row) is { } cells) ? cells[column.Index - Index] : null;
    }

    private static bool IsAt<T>(IReadOnlyList<T> lines, int position, T line)
        where T : class =>
        (position >= 0) && (position < lines.Count) && ReferenceEquals(lines[position], line);
}
