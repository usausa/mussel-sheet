namespace MusselSheet;

using MusselSheet.Internal;

public sealed class SheetColumn : ISizedLine
{
    private int? width;

    private bool hidden;

    internal SheetColumn(Sheet sheet, int? initialWidth)
    {
        Sheet = sheet;
        width = initialWidth;
    }

    public Sheet Sheet { get; }

    public int Index { get; internal set; }

    internal bool WasRemoved { get; set; }

    public int? Width
    {
        get => width;
        set
        {
            if (width != value)
            {
                width = value;
                Sheet.NotifyLayout();
            }
        }
    }

    public bool Hidden
    {
        get => hidden;
        set
        {
            if (hidden != value)
            {
                hidden = value;
                Sheet.NotifyLayout();
            }
        }
    }

    public int ActualWidth => hidden ? 0 : width ?? Sheet.DefaultColumnWidth;

    public string? Header
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                Sheet.NotifyLayout();
            }
        }
    }

    public string HeaderText => Header ?? CellAddress.ColumnName(Index);

    int? ISizedLine.Size
    {
        get => width;
        set => width = value;
    }

    bool ISizedLine.Hidden
    {
        get => hidden;
        set => hidden = value;
    }

    int ISizedLine.ActualSize => ActualWidth;
}
