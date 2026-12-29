namespace MusselSheet;

using MusselSheet.Internal;

public sealed partial class MusselSheetView
{
    private const string ColumnHeaderName = "mussel-sheet-colhead-cell";

    private readonly HashSet<int> hiddenRowsWithMerge = [];

    private bool hasHiddenLines;

    internal async Task HideAsync(Axis axis, int first, int last, bool hidden)
    {
        if (!AllowsHide(axis) || (hidden && !LeavesVisible(axis, first, last)))
        {
            return;
        }

        var lines = LinesOf(axis).Take(first..(last + 1)).Where(x => x.Hidden != hidden).ToArray();
        if (Sheet.Hide(lines, hidden))
        {
            history.Record(new HiddenEdited(lines, hidden));
        }

        await SyncMapAsync().ConfigureAwait(true);
    }

    internal string RowHeaderClass(int row) => HeaderClass("mussel-sheet-rowhead", rowLayout, Sheet.Rows, row, AllowHideRows);

    private string ColumnHeaderClass(int column) => HeaderClass(ColumnHeaderName, columnLayout, Sheet.Columns, column, AllowHideColumns);

    private static string HeaderClass(string name, AxisLayout layout, IReadOnlyList<ISizedLine> lines, int index, bool marks)
    {
        if (!layout.HasEmpty)
        {
            return name;
        }

        if (layout.IsEmpty(index))
        {
            return name + " mussel-sheet-hidden";
        }

        if (!marks)
        {
            return name;
        }

        if (HasHidden(lines, index + 1, layout.LastEmptyAfter(index)))
        {
            name += " mussel-sheet-hidden-after";
        }

        return (layout.Start(index) == 0) && HasHidden(lines, 0, index - 1) ? name + " mussel-sheet-hidden-before" : name;
    }

    private static bool HasHidden(IReadOnlyList<ISizedLine> lines, int first, int last)
    {
        for (var i = first; i <= last; i++)
        {
            if (lines[i].Hidden)
            {
                return true;
            }
        }

        return false;
    }

    private void RefreshHidden()
    {
        hasHiddenLines = rowLayout.HasEmpty || columnLayout.HasEmpty;
        hiddenRowsWithMerge.Clear();
        if (rowLayout.HasEmpty)
        {
            hiddenRowsWithMerge.UnionWith(Sheet.MergeAreas.Where(x => rowLayout.IsEmpty(x.Top) && !IsHiddenArea(x)).Select(static x => x.Top));
        }
    }

    private bool DrawsRow(int row) => !IsVirtualized || !rowLayout.IsEmpty(row) || hiddenRowsWithMerge.Contains(row);

    private bool IsHiddenCell(int row, int column) => rowLayout.IsEmpty(row) || columnLayout.IsEmpty(column);

    private bool IsHiddenArea(CellRange range) =>
        (rowLayout.Start(range.Top) == rowLayout.End(range.Bottom)) || (columnLayout.Start(range.Left) == columnLayout.End(range.Right));

    private (CellEdges Edges, CellBorder? Left, CellBorder? Top) LinesBeyondHidden(CellRange range, CellEdges edges, CellBorder? left, CellBorder? top)
    {
        var right = edges.Right;
        var farColumn = columnLayout.LastEmptyAfter(range.Right);
        if ((farColumn > range.Right) && ((Sheet.GetMergeArea(range.Top, farColumn) is not { } beside) || (beside.Right == farColumn)))
        {
            right = Wider(right, Sheet.GetEdges(range.Top, farColumn).Right);
        }

        var bottom = edges.Bottom;
        var farRow = rowLayout.LastEmptyAfter(range.Bottom);
        if ((farRow > range.Bottom) && ((Sheet.GetMergeArea(farRow, range.Left) is not { } below) || (below.Bottom == farRow)))
        {
            bottom = Wider(bottom, Sheet.GetEdges(farRow, range.Left).Bottom);
        }

        if ((range.Left > 0) && (columnLayout.Start(range.Left) == 0))
        {
            left = Wider(Sheet.GetEdges(range.Top, range.Left - 1).Right, Sheet.GetSettings(range.Top, 0).Style.Borders.Left);
        }

        if ((range.Top > 0) && (rowLayout.Start(range.Top) == 0))
        {
            top = Wider(Sheet.GetEdges(range.Top - 1, range.Left).Bottom, Sheet.GetSettings(0, range.Left).Style.Borders.Top);
        }

        return (new CellEdges(right, bottom), left, top);
    }

    private static CellBorder? Wider(CellBorder? near, CellBorder? far) => WidthOf(far) > WidthOf(near) ? far : near;

    private static int WidthOf(CellBorder? border) => border?.Style switch
    {
        null or BorderLineStyle.None => 0,
        BorderLineStyle.Medium => 2,
        BorderLineStyle.Thick or BorderLineStyle.DoubleLine => 3,
        _ => 1
    };

    private bool AllowsHide(Axis axis) => axis == Axis.Row ? AllowHideRows : AllowHideColumns;

    private bool LeavesVisible(IReadOnlyList<ISizedLine> hiding) =>
        LinesOf(hiding[0] is SheetRow ? Axis.Row : Axis.Column).Except(hiding).Any(static x => x.ActualSize > 0);

    private bool LeavesVisible(Axis axis, int first, int last)
    {
        var lines = LinesOf(axis);
        for (var i = 0; i < lines.Count; i++)
        {
            if (((i < first) || (i > last)) && (lines[i].ActualSize > 0))
            {
                return true;
            }
        }

        return false;
    }

    private static int FirstVisible(IReadOnlyList<ISizedLine> lines, int first, int last)
    {
        for (var i = first; i <= last; i++)
        {
            if (lines[i].ActualSize > 0)
            {
                return i;
            }
        }

        return first;
    }

    private static int LastVisible(IReadOnlyList<ISizedLine> lines, int index)
    {
        for (var i = index; i >= 0; i--)
        {
            if (lines[i].ActualSize > 0)
            {
                return i;
            }
        }

        return index;
    }
}
