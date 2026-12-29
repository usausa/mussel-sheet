namespace MusselSheet;

using Microsoft.JSInterop;

using MusselSheet.Internal;

public sealed partial class MusselSheetView
{
    private const int MinColumnWidth = 24;

    private const int MinRowHeight = 16;

    private const int MeasureLimit = 2000;

    private const string OneLine = "0";

    internal async Task ResizeAsync(Axis axis, int first, int last, int index, int size)
    {
        var lines = LinesOf(axis);
        if (!AllowsResize(axis) || (index >= lines.Count))
        {
            return;
        }

        var actual = Math.Max(size, MinimumOf(axis, lines[index]));
        Resize(lines.Take(first..(last + 1)).Where(static x => !x.Hidden).Select(x => (x, actual)));
        await SyncMapAsync().ConfigureAwait(true);
    }

    internal async Task FitAsync(Axis axis, int first, int last)
    {
        if (!AllowsResize(axis) || (controller is not { } current))
        {
            return;
        }

        var lines = LinesOf(axis).Take(first..(last + 1)).Where(static x => !x.Hidden).ToArray();
        var measure = new ContentMeasure(styles);
        var settingsRows = SettingsRows();
        var blocks = lines.Select(x => axis == Axis.Row ? BlocksOfRow(measure, x.Index, settingsRows[x.Index]) : BlocksOfColumn(measure, x.Index, settingsRows)).ToArray();
        if (await MeasureAsync(current, axis, measure).ConfigureAwait(true) is not { } sizes)
        {
            return;
        }

        var smallest = axis == Axis.Row ? Sheet.DefaultRowHeight : 0;
        var fitted = new List<(ISizedLine Line, int Size)>();
        foreach (var (line, used) in lines.Zip(blocks))
        {
            var size = used.Select(x => sizes[x]).DefaultIfEmpty().Max();
            if (size > 0)
            {
                fitted.Add((line, Math.Max(Math.Max(size, smallest), MinimumOf(axis, line))));
            }
        }

        Resize(fitted);
        await SyncMapAsync().ConfigureAwait(true);
    }

    private async Task<List<int>?> MeasureAsync(IJSObjectReference script, Axis axis, ContentMeasure measure)
    {
        var sizes = new List<int>();
        try
        {
            foreach (var part in measure.Blocks.Chunk(MeasureLimit))
            {
                sizes.AddRange(await script.InvokeAsync<int[]>("measure", axis == Axis.Row ? "row" : "col", SheetScriptJson.ToElement(new ScriptMeasure(measure.Styles, part))).ConfigureAwait(true));
                if (IsDisposed)
                {
                    return null;
                }
            }
        }
        catch (JSDisconnectedException)
        {
            return null;
        }

        return sizes;
    }

    private int[] SettingsRows()
    {
        var rows = new int[Sheet.RowCount];
        var bounds = SheetMapBuilder.RowBounds(Sheet);
        for (var i = 0; i + 1 < bounds.Count; i++)
        {
            Array.Fill(rows, bounds[i], bounds[i], bounds[i + 1] - bounds[i]);
        }

        return rows;
    }

    private HashSet<int> BlocksOfColumn(ContentMeasure measure, int index, int[] settingsRows)
    {
        var longest = new Dictionary<int, LongestTexts>();
        for (var row = 0; row < Sheet.RowCount; row++)
        {
            if ((Sheet.Rows[row].ActualHeight == 0) || (MeasuredCell(row, index, Sheet.GetSettings(settingsRows[row], index)) is not { } cell))
            {
                continue;
            }

            var font = measure.StyleOf(cell.Settings, cell.Patch);
            if (!longest.TryGetValue(font, out var texts))
            {
                texts = new LongestTexts();
                longest.Add(font, texts);
            }

            texts.Add(cell);
        }

        HashSet<int> blocks = [.. longest.Values.SelectMany(static x => x.Cells).GroupBy(x => StyleWithBorders(measure, x), static x => x.Text).Select(x => measure.Add(x.Key, [.. x]))];
        var column = Sheet.Columns[index];
        if ((blocks.Count > 0) || !String.IsNullOrEmpty(column.Header))
        {
            blocks.Add(measure.Add(measure.StyleOf(new MeasureStyle(LayoutIsCurrent ? ColumnHeaderClass(index) : ColumnHeaderName)), [column.HeaderText]));
        }

        return blocks;
    }

    private HashSet<int> BlocksOfRow(ContentMeasure measure, int index, int settingsRow)
    {
        var blocks = new HashSet<int>();
        var known = new HashSet<ResolvedCellSettings>(ReferenceEqualityComparer.Instance);
        for (var column = 0; column < Sheet.ColumnCount; column++)
        {
            var width = Sheet.Columns[column].ActualWidth;
            var settings = Sheet.GetSettings(settingsRow, column);
            if ((width == 0) || known.Contains(settings) || (MeasuredCell(index, column, settings) is not { } cell))
            {
                continue;
            }

            if (settings.WrapText)
            {
                blocks.Add(measure.Add(StyleWithBorders(measure, cell), width, cell.Text));
                continue;
            }

            blocks.Add(measure.Add(measure.StyleOf(settings, cell.Patch), null, OneLine));
            if (settings.StyleProvider is null)
            {
                known.Add(settings);
            }
        }

        return blocks;
    }

    private MeasureCell? MeasuredCell(int row, int column, ResolvedCellSettings settings)
    {
        if (Sheet.GetMergeArea(row, column) is not null)
        {
            return null;
        }

        var (_, text, patch) = ReadCell(row, column, settings);
        var custom = (settings.Kind == CellKind.Custom) && (CustomDisplay is not null);
        return custom || ((text.Length == 0) && (settings.Kind != CellKind.Checkbox)) ? null : new MeasureCell(row, column, settings, text, patch);
    }

    private int StyleWithBorders(ContentMeasure measure, MeasureCell cell)
    {
        var borders = cell.Settings.Style.Borders;
        var edges = Sheet.GetEdges(cell.Row, cell.Column);
        var (left, top) = (cell.Column == 0 ? borders.Left : null, cell.Row == 0 ? borders.Top : null);
        if (hasHiddenLines && LayoutIsCurrent)
        {
            (edges, left, top) = LinesBeyondHidden(CellRange.Cell(cell.Row, cell.Column), edges, left, top);
        }

        return measure.StyleOf(cell.Settings, cell.Patch, edges, left, top);
    }

    private bool LayoutIsCurrent => layoutVersion == Sheet.StructureVersion;

    private IReadOnlyList<ISizedLine> LinesOf(Axis axis) => axis == Axis.Row ? Sheet.Rows : Sheet.Columns;

    private bool AllowsResize(Axis axis) => axis == Axis.Row ? AllowResizeRows : AllowResizeColumns;

    private static int MinimumOf(Axis axis, ISizedLine line) => Math.Min(axis == Axis.Row ? MinRowHeight : MinColumnWidth, line.ActualSize);

    private void Resize(IEnumerable<(ISizedLine Line, int Size)> sizes)
    {
        var changes = sizes.Where(static x => x.Line.ActualSize != x.Size).Select(static x => new SizeChange(x.Line, x.Line.Size, x.Size)).ToArray();
        if (Sheet.Resize(changes, true))
        {
            history.Record(new SizesEdited(changes));
        }
    }
}
