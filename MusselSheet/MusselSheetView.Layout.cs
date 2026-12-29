namespace MusselSheet;

using System.Globalization;

using Microsoft.AspNetCore.Components;

using MusselSheet.Internal;

public sealed partial class MusselSheetView
{
    internal void OnViewportChanged(int top, int height, int left, int width)
    {
        scrollTop = Math.Max(0, top);
        viewportHeight = Math.Max(0, height);
        scrollLeft = Math.Max(0, left);
        viewportWidth = Math.Max(0, width);
        if (UpdateRange())
        {
            StateHasChanged();
        }
    }

    internal static string RowStyle(int height) =>
        String.Create(CultureInfo.InvariantCulture, $"height:{height}px;line-height:{height - 1}px;--mussel-sheet-row-h:{height}px");

    internal CellView GetCellView(int row, int column)
    {
        // A merge is drawn by its top-left cell, with right and bottom lines from its top-right and bottom-left cells
        var merged = Sheet.GetMergeArea(row, column);
        if ((merged is { } covered) && ((covered.Top != row) || (covered.Left != column)))
        {
            return hasHiddenLines && IsHiddenCell(row, column) ? CellView.HiddenCoveredCell : CellView.CoveredCell;
        }

        var settings = Sheet.GetSettings(row, column);
        var (value, text, patch) = ReadCell(row, column, settings);
        var borders = settings.Style.Borders;
        var edges = merged is { } m ? new CellEdges(Sheet.GetEdges(m.Top, m.Right).Right, Sheet.GetEdges(m.Bottom, m.Left).Bottom) : Sheet.GetEdges(row, column);
        var (left, top) = (column == 0 ? borders.Left : null, row == 0 ? borders.Top : null);
        var hidden = false;
        if (hasHiddenLines)
        {
            var area = merged ?? CellRange.Cell(row, column);
            hidden = IsHiddenArea(area);
            if (!hidden)
            {
                (edges, left, top) = LinesBeyondHidden(area, edges, left, top);
            }
        }

        var css = styles.GetCellClass(settings, edges, left, top);
        if (merged is { } range)
        {
            css += " mussel-sheet-merge " + styles.GetMergeClass(range);
        }

        if (hidden)
        {
            css += " mussel-sheet-hidden";
        }

        if (!String.IsNullOrWhiteSpace(patch?.CssClass))
        {
            css += " " + patch.CssClass.Trim();
        }

        var error = Sheet.GetError(row, column);
        if (error is not null)
        {
            css += " mussel-sheet-error";
        }

        if (ShowChanges && Sheet.IsChanged(row, column))
        {
            css += " mussel-sheet-changed";
        }

        // Edit text only when it differs from the display text, and always for a custom display
        var custom = (settings.Kind == CellKind.Custom) && (CustomDisplay is not null);
        var editText = Sheet.GetEditText(row, column);
        var edit = custom || !String.Equals(editText, text, StringComparison.Ordinal) ? editText : null;

        return new CellView(
            css,
            text,
            settings.Kind == CellKind.Text ? null : SheetMapBuilder.KindName(settings.Kind),
            settings.IsInputDisabled ? "1" : null,
            settings.ImeMode == ImeMode.Off ? "half" : null,
            edit,
            error,
            SheetStyles.GetCheckClass(settings, value),
            custom,
            (merged is { } span) && (span.Bottom > span.Top) ? span.Bottom - span.Top + 1 : null,
            (merged is { } wide) && (wide.Right > wide.Left) ? wide.Right - wide.Left + 1 : null,
            Style: patch is null ? null : SheetStyles.GetValueStyle(settings, patch));
    }

    private (object? Value, string Text, CellStyle? Patch) ReadCell(int row, int column, ResolvedCellSettings settings)
    {
        var value = Sheet.GetValue(row, column);
        var text = CellText.Display(value, settings, Sheet.Culture, Reading);
        if ((settings.Formatter is null) && (settings.StyleProvider is null))
        {
            return (value, text, null);
        }

        var format = new CellFormatContext(Sheet, new CellAddress(row, column), value, text);
        var patch = settings.StyleProvider?.Invoke(format);
        return (value, settings.Formatter?.Invoke(format) ?? text, patch);
    }

    // A row holding the top-left cell of a merge that spans rows must not skip painting (content-visibility)
    internal bool HasTallMerge(int row) =>
        Sheet.MergeAreas.Any(x => (x.Top == row) && (x.Bottom > x.Top) && (x.Left >= FrozenColumnCount) && (x.Left <= RestLast));

    // aria-rowindex is 1-based and the column header row counts as a row
    internal int AriaRowIndex(int row) => row + (DrawsColumnHeaders ? 2 : 1);

    internal int AriaColumnIndex(int column) => column + (DrawsRowHeaders ? 2 : 1);

    internal RenderFragment RenderCustomDisplay(int row, int column)
    {
        var settings = Sheet.GetSettings(row, column);
        var value = Sheet.GetValue(row, column);
        var text = Sheet.GetText(row, column);
        var context = new CellDisplayContext(Sheet, new CellAddress(row, column), settings.Editor, value, text);
        return CustomDisplay is { } display ? display(context) : builder => builder.AddContent(0, context.Text);
    }

    private static bool IsAuto(string? value) =>
        String.IsNullOrWhiteSpace(value) || value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase);

    private static string SpacerStyle(int height) => String.Create(CultureInfo.InvariantCulture, $"height:{height}px");

    protected override bool ShouldRender()
    {
        if (renderHold > 0)
        {
            renderHeld = true;
            return false;
        }

        Refresh();
        return true;
    }

    private RenderHold HoldRender()
    {
        renderHold++;
        return new RenderHold(ReleaseRender);
    }

    private void ReleaseRender()
    {
        renderHold--;
        if ((renderHold == 0) && renderHeld && !IsDisposed)
        {
            renderHeld = false;
            StateHasChanged();
        }
    }

    private void Refresh()
    {
        if (renderHold > 0)
        {
            return;
        }

        if (layoutVersion != Sheet.StructureVersion)
        {
            layoutVersion = Sheet.StructureVersion;
            rowLayout.Reset(Sheet.RowCount, i => Sheet.Rows[i].ActualHeight);
            columnLayout.Reset(Sheet.ColumnCount, i => Sheet.Columns[i].ActualWidth);
            contentWidth = HeaderWidth + columnLayout.Total;
            RefreshHidden();
            styles.Update(Sheet, rowLayout, columnLayout, HeaderWidth, FrozenColumnCount);
            UpdateColumns(true);
        }

        UpdateRange();
    }

    private bool UpdateRange()
    {
        var rows = UpdateRows();
        var columns = UpdateColumns(false);
        return rows || columns;
    }

    // A changed range bumps ColumnVersion so rows re-render, and rebuilds the CSS of the rest container
    private bool UpdateColumns(bool force)
    {
        var frozenWidth = columnLayout.Start(Math.Min(FrozenColumnCount, columnLayout.Count));
        var (first, last) = IsColumnVirtualized
            ? columnLayout.GetRange(scrollLeft + frozenWidth, Math.Max(1, ViewportWidth() - HeaderWidth - frozenWidth), Math.Max(0, OverscanColumnCount))
            : (0, Sheet.ColumnCount - 1);
        first = IncludeMergeStarts(first, last, FrozenColumnCount, x => (x.Left, x.Right));
        if (!force && (first == firstColumn) && (last == lastColumn))
        {
            return false;
        }

        firstColumn = first;
        lastColumn = last;
        ColumnVersion++;
        styles.UpdateColumns(columnLayout, FrozenColumnCount, RestFirst, RestLast);
        return true;
    }

    private bool UpdateRows()
    {
        var frozenHeight = rowLayout.Start(Math.Min(FrozenRowCount, rowLayout.Count));
        var (first, last) = IsVirtualized
            ? rowLayout.GetRange(scrollTop + frozenHeight, Math.Max(1, ViewportHeight() - HeaderHeight - frozenHeight), Math.Max(0, OverscanCount))
            : (0, Sheet.RowCount - 1);
        first = IncludeMergeStarts(first, last, FrozenRowCount, x => (x.Top, x.Bottom));
        if ((first == firstRow) && (last == lastRow))
        {
            return false;
        }

        firstRow = first;
        lastRow = last;
        return true;
    }

    // Moves the start back to the top-left cell of an overlapping merge, which draws it; frozen ones are always drawn
    private int IncludeMergeStarts(int first, int last, int frozen, Func<CellRange, (int Start, int End)> span)
    {
        var changed = true;
        while (changed)
        {
            changed = false;
            var start = Math.Max(first, frozen);
            foreach (var range in Sheet.MergeAreas)
            {
                var (from, to) = span(range);
                if ((from < start) && (from >= frozen) && (to >= start) && (from <= last))
                {
                    first = from;
                    changed = true;
                    break;
                }
            }
        }

        return first;
    }

    private int ViewportWidth()
    {
        if (viewportWidth > 0)
        {
            return viewportWidth;
        }

        var text = Width.Trim();
        return text.EndsWith("px", StringComparison.OrdinalIgnoreCase)
            && Int32.TryParse(text.AsSpan(0, text.Length - 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var px)
                ? px
                : DefaultViewportWidth;
    }

    private int ViewportHeight()
    {
        if (viewportHeight > 0)
        {
            return viewportHeight;
        }

        var text = Height.Trim();
        return text.EndsWith("px", StringComparison.OrdinalIgnoreCase)
            && Int32.TryParse(text.AsSpan(0, text.Length - 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var px)
                ? px
                : DefaultViewportHeight;
    }

    // Where JS reports a scroll: half the overscan inside the drawn range, so it comes before the edge is reached
    private (int Top, int Bottom, int Left, int Right) Thresholds()
    {
        var (top, bottom) = (Int32.MinValue, Int32.MaxValue);
        if (IsVirtualized && (lastRow >= firstRow))
        {
            var margin = Math.Max(1, OverscanCount) * Sheet.DefaultRowHeight / 2;
            var frozen = FrozenRowCount;
            top = BodyFirst > frozen ? rowLayout.Start(BodyFirst) - rowLayout.Start(frozen) + margin : Int32.MinValue;
            bottom = lastRow < Sheet.RowCount - 1 ? HeaderHeight + rowLayout.End(lastRow) - margin : Int32.MaxValue;
        }

        var (left, right) = (Int32.MinValue, Int32.MaxValue);
        if (IsColumnVirtualized && (lastColumn >= firstColumn))
        {
            var margin = Math.Max(1, OverscanColumnCount) * Sheet.DefaultColumnWidth / 2;
            var frozen = FrozenColumnCount;
            left = RestFirst > frozen ? columnLayout.Start(RestFirst) - columnLayout.Start(frozen) + margin : Int32.MinValue;
            right = lastColumn < Sheet.ColumnCount - 1 ? HeaderWidth + columnLayout.End(lastColumn) - margin : Int32.MaxValue;
        }

        return (top, bottom, left, right);
    }

    private sealed class RenderHold(Action release) : IDisposable
    {
        private Action? release = release;

        public void Dispose()
        {
            release?.Invoke();
            release = null;
        }
    }
}
