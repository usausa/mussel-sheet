namespace MusselSheet;

public sealed class SheetFillingEventArgs : EventArgs
{
    public Sheet Sheet { get; }

    public CellRange Source { get; }

    public CellRange Target { get; }

    public bool Toggled { get; }

    public IReadOnlyList<IReadOnlyList<object?>>? Values { get; set; }

    public bool Cancel { get; set; }

    internal SheetFillingEventArgs(Sheet sheet, CellRange source, CellRange target, bool toggled)
    {
        Sheet = sheet;
        Source = source;
        Target = target;
        Toggled = toggled;
    }
}
