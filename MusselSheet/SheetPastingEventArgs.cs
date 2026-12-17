namespace MusselSheet;

public sealed class SheetPastingEventArgs : EventArgs
{
    public Sheet Sheet { get; }

    public CellRange Range { get; }

    public IReadOnlyList<IReadOnlyList<string>> Values { get; }

    public int OverflowRows { get; }

    public int InsertedRows { get; }

    public bool AddRows { get; set; }

    public bool Cancel { get; set; }

    internal SheetPastingEventArgs(Sheet sheet, CellRange range, IReadOnlyList<IReadOnlyList<string>> values, int overflowRows, int insertedRows)
    {
        Sheet = sheet;
        Range = range;
        Values = values;
        OverflowRows = overflowRows;
        InsertedRows = insertedRows;
    }
}
