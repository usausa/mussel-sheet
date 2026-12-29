namespace MusselSheet;

using MusselSheet.Internal;

public sealed partial class MusselSheetView
{
    internal async Task<PasteResult> FillAsync(int top, int left, int bottom, int right, string text, int row, int column, string? picked = null)
    {
        if ((Sheet.RowCount == 0) || (Sheet.ColumnCount == 0))
        {
            return new PasteResult(top, left, bottom, right, null);
        }

        var range = ClipToSheet(new CellRange(top, left, bottom, right));
        picked ??= String.Equals(text, GetEditText(row, column), StringComparison.Ordinal) ? GetItem(row, column) : null;
        var (marked, rejected) = await InputCellsAsync(
            range,
            (_, _, out item) =>
            {
                item = picked;
                return text;
            },
            CellChangeReason.Input).ConfigureAwait(true);
        return new PasteResult(range.Top, range.Left, range.Bottom, range.Right, PasteMessage(marked, rejected, 0, 0));
    }

    internal Task<PasteResult> FillDownAsync(int top, int left, int bottom, int right) =>
        FillFromEdgeAsync(new CellRange(top, left, bottom, right), true);

    internal Task<PasteResult> FillRightAsync(int top, int left, int bottom, int right) =>
        FillFromEdgeAsync(new CellRange(top, left, bottom, right), false);

    internal Task<PasteResult> AutoFillAsync(int top, int left, int bottom, int right, int toTop, int toLeft, int toBottom, int toRight, bool toggle) =>
        AutoFillCoreAsync(new CellRange(top, left, bottom, right), new CellRange(toTop, toLeft, toBottom, toRight), toggle);

    internal Task<PasteResult> AutoFillDownAsync(int top, int left, int bottom, int right)
    {
        if ((Sheet.RowCount == 0) || (Sheet.ColumnCount == 0))
        {
            return Task.FromResult(new PasteResult(top, left, bottom, right, null));
        }

        var source = ClipToSheet(new CellRange(top, left, bottom, right));
        return AutoFillCoreAsync(source, new CellRange(source.Top, source.Left, FillEnd(source), source.Right), false);
    }

    internal int[] FindEdge(int row, int column, string direction)
    {
        if (!IsInSheet(row, column))
        {
            return [Math.Max(row, 0), Math.Max(column, 0)];
        }

        if (direction == "end")
        {
            return LastUsedCell();
        }

        var (dr, dc) = direction switch
        {
            "up" => (-1, 0),
            "down" => (1, 0),
            "left" => (0, -1),
            _ => (0, 1)
        };
        var filled = !IsEmpty(row, column);
        var start = Sheet.GetMergeArea(row, column);
        if (start is { } merge)
        {
            row = (dr == 0) && (Sheet.Rows[row].ActualHeight == 0) ? FirstVisible(Sheet.Rows, merge.Top, merge.Bottom) : row;
            column = (dc == 0) && (Sheet.Columns[column].ActualWidth == 0) ? FirstVisible(Sheet.Columns, merge.Left, merge.Right) : column;
        }

        var (r, c) = Step(row, column, dr, dc);
        if (!IsInSheet(r, c))
        {
            return [row, column];
        }

        var next = Step(r, c, dr, dc);

        if (filled && ShowsValue(r, c, start))
        {
            while (IsInSheet(next.Row, next.Column) && ShowsValue(next.Row, next.Column, start))
            {
                (r, c) = next;
                next = Step(r, c, dr, dc);
            }

            return [r, c];
        }

        while (!ShowsValue(r, c, start) && IsInSheet(next.Row, next.Column))
        {
            (r, c) = next;
            next = Step(r, c, dr, dc);
        }

        return [r, c];
    }

    private (int Row, int Column) Step(int row, int column, int down, int right)
    {
        do
        {
            (row, column) = (row + down, column + right);
        }
        while (IsInSheet(row, column) && ((down == 0 ? Sheet.Columns[column].ActualWidth : Sheet.Rows[row].ActualHeight) == 0));

        return (row, column);
    }

    // Copies the edit text of the previous row or column (one selected) or the first one, through each target's rules
    private async Task<PasteResult> FillFromEdgeAsync(CellRange selection, bool down)
    {
        if ((Sheet.RowCount == 0) || (Sheet.ColumnCount == 0))
        {
            return new PasteResult(selection.Top, selection.Left, selection.Bottom, selection.Right, null);
        }

        selection = ClipToSheet(selection);
        var single = down ? selection.Top == selection.Bottom : selection.Left == selection.Right;
        var source = (down ? selection.Top : selection.Left) - (single ? 1 : 0);
        var range = (single, down) switch
        {
            (true, _) => selection,
            (false, true) => new CellRange(selection.Top + 1, selection.Left, selection.Bottom, selection.Right),
            _ => new CellRange(selection.Top, selection.Left + 1, selection.Bottom, selection.Right)
        };
        if (source < 0)
        {
            return new PasteResult(selection.Top, selection.Left, selection.Bottom, selection.Right, null);
        }

        var (marked, rejected) = await InputCellsAsync(
            range,
            (r, c, out item) => down ? CopiedText(source, c, out item) : CopiedText(r, source, out item),
            CellChangeReason.Fill,
            selection).ConfigureAwait(true);
        return new PasteResult(selection.Top, selection.Left, selection.Bottom, selection.Right, PasteMessage(marked, rejected, 0, 0));
    }

    private async Task<PasteResult> AutoFillCoreAsync(CellRange source, CellRange whole, bool toggle)
    {
        if (!FillHandleEnabled || (Sheet.RowCount == 0) || (Sheet.ColumnCount == 0))
        {
            return new PasteResult(source.Top, source.Left, source.Bottom, source.Right, null);
        }

        source = ClipToSheet(source);
        if ((FillTarget(source, ClipToSheet(whole), out var vertical) is not { } target) || (FillDirection == (vertical ? SheetFillDirection.Horizontal : SheetFillDirection.Vertical)))
        {
            return new PasteResult(source.Top, source.Left, source.Bottom, source.Right, null);
        }

        var (sourceRows, sourceColumns, targetRows, targetColumns) = (RowsOf(source), ColumnsOf(source), RowsOf(target), ColumnsOf(target));
        var filling = new SheetFillingEventArgs(Sheet, source, target, toggle);
        await HandleAsync(Filling, filling).ConfigureAwait(true);
        var kept = Relocate(sourceRows, sourceColumns);
        if (filling.Cancel || (kept is not { } movedSource) || (Relocate(targetRows, targetColumns) is not { } movedTarget))
        {
            await SyncMapAsync().ConfigureAwait(true);
            var answer = kept ?? source;
            return new PasteResult(answer.Top, answer.Left, answer.Bottom, answer.Right, null);
        }

        (source, target) = (movedSource, movedTarget);

        whole = new CellRange(Math.Min(source.Top, target.Top), Math.Min(source.Left, target.Left), Math.Max(source.Bottom, target.Bottom), Math.Max(source.Right, target.Right));
        var count = vertical ? source.Bottom - source.Top + 1 : source.Right - source.Left + 1;
        var lines = new Dictionary<int, (Func<int, object?>? Series, bool Listed)>();
        var (marked, rejected) = await InputCellsAsync(target, filling.Values is { } given ? (r, c, out item) => GivenText(given, target, r, c, out item) : TextAt, CellChangeReason.Fill, whole).ConfigureAwait(true);
        await SyncMapAsync().ConfigureAwait(true);
        return new PasteResult(whole.Top, whole.Left, whole.Bottom, whole.Right, PasteMessage(marked, rejected, 0, 0));

        string? TextAt(int row, int column, out string? item)
        {
            var line = vertical ? column : row;
            if (!lines.TryGetValue(line, out var entry))
            {
                var values = new object?[count];
                var listed = true;
                for (var i = 0; i < count; i++)
                {
                    values[i] = vertical ? SeriesValue(source.Top + i, column, ref listed) : SeriesValue(row, source.Left + i, ref listed);
                }

                entry = (FillSeries.Create(values, toggle), listed);
                lines[line] = entry;
            }

            var position = vertical ? row - source.Top : column - source.Left;
            var index = FillSeries.Mod(position, count);
            var from = vertical ? new CellAddress(source.Top + index, column) : new CellAddress(row, source.Left + index);
            if (entry.Series is not { } series)
            {
                return CopiedText(from.Row, from.Column, out item);
            }

            var next = series(position);
            if (!entry.Listed)
            {
                item = null;
                return next as string ?? ValueText(next, row, column, out item);
            }

            var items = Sheet.GetSettings(row, column).Items;
            if ((next is string text) && (CellInput.FindShown(text, items.Count > 0 ? items : Sheet.GetSettings(from.Row, from.Column).Items) is { } shown))
            {
                item = shown.Value;
                return shown.DisplayText;
            }

            return CopiedText(from.Row, from.Column, out item);
        }
    }

    private object? SeriesValue(int row, int column, ref bool listed)
    {
        var value = Sheet.GetValue(row, column);
        var settings = Sheet.GetSettings(row, column);
        if (CellText.ItemOf(value, settings, Sheet.Culture) is { } item)
        {
            return item.DisplayText;
        }

        if ((settings.Kind != CellKind.List) || (settings.Items.Count == 0))
        {
            listed = false;
            return value;
        }

        return value is null ? null : CellText.Edit(value, settings, Sheet.Culture, Reading);
    }

    private string CopiedText(int row, int column, out string? item)
    {
        item = GetItem(row, column);
        return Sheet.GetEditText(row, column);
    }

    private string? GivenText(IReadOnlyList<IReadOnlyList<object?>> values, CellRange target, int row, int column, out string? item)
    {
        var (r, c) = (row - target.Top, column - target.Left);
        return ValueText((r < values.Count) && (c < values[r].Count) ? values[r][c] : null, row, column, out item);
    }

    private string? ValueText(object? value, int row, int column, out string? item)
    {
        var settings = Sheet.GetSettings(row, column);
        item = CellText.ItemOf(value, settings, Sheet.Culture)?.Value;
        return value is null ? null : CellText.Edit(value, settings, Sheet.Culture, Reading);
    }

    private static CellRange? FillTarget(CellRange source, CellRange whole, out bool vertical)
    {
        vertical = true;
        if (whole.Bottom > source.Bottom)
        {
            return new CellRange(source.Bottom + 1, source.Left, whole.Bottom, source.Right);
        }

        if (whole.Top < source.Top)
        {
            return new CellRange(whole.Top, source.Left, source.Top - 1, source.Right);
        }

        vertical = false;
        if (whole.Right > source.Right)
        {
            return new CellRange(source.Top, source.Right + 1, source.Bottom, whole.Right);
        }

        return whole.Left < source.Left ? new CellRange(source.Top, whole.Left, source.Bottom, source.Left - 1) : null;
    }

    // As in Excel: follows the column to the left (else right) and stops before a row that already has values
    private int FillEnd(CellRange source)
    {
        var below = source.Bottom + 1;
        if (below >= Sheet.RowCount)
        {
            return source.Bottom;
        }

        var column = (source.Left > 0) && !IsEmpty(below, source.Left - 1)
            ? source.Left - 1
            : (source.Right + 1 < Sheet.ColumnCount) && !IsEmpty(below, source.Right + 1)
                ? source.Right + 1
                : -1;
        var end = source.Bottom;
        while ((column >= 0) && (end + 1 < Sheet.RowCount) && !IsEmpty(end + 1, column) && IsEmptyRow(end + 1, source.Left, source.Right))
        {
            end++;
        }

        return end;
    }

    private bool IsEmptyRow(int row, int left, int right)
    {
        for (var c = left; c <= right; c++)
        {
            if (!IsEmpty(row, c))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsEmpty(int row, int column) => Sheet.GetValue(row, column) is null or "";

    private bool ShowsValue(int row, int column, CellRange? start) =>
        !IsEmpty(row, column) ||
        ((Sheet.GetMergeArea(row, column) is { } merge) && (merge != start) && (FirstVisible(merge) == (row, column)) && !IsEmpty(merge.Top, merge.Left));

    private (int Row, int Column) FirstVisible(CellRange range) =>
        (FirstVisible(Sheet.Rows, range.Top, range.Bottom), FirstVisible(Sheet.Columns, range.Left, range.Right));

    private int[] LastUsedCell()
    {
        var (bottom, right) = (0, 0);
        for (var r = 0; r < Sheet.RowCount; r++)
        {
            for (var c = 0; c < Sheet.ColumnCount; c++)
            {
                if (!IsEmpty(r, c))
                {
                    var (row, column) = (Sheet.GetMergeArea(r, c) is { } merge) && !Sheet.IsCovered(r, c) ? FirstVisible(merge) : (r, c);
                    bottom = Math.Max(bottom, row);
                    right = Math.Max(right, column);
                }
            }
        }

        return [LastVisible(Sheet.Rows, bottom), LastVisible(Sheet.Columns, right)];
    }
}
