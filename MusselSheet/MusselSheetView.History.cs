namespace MusselSheet;

using MusselSheet.Internal;

public sealed partial class MusselSheetView
{
    internal async Task<int[]?> UndoFromScriptAsync(bool redo)
    {
        var (_, target) = await ApplyHistoryAsync(redo, false).ConfigureAwait(true);
        return target is { } range ? [range.Top, range.Left, range.Bottom, range.Right] : null;
    }

    private async Task<bool> RunHistoryAsync(bool redo)
    {
        var (applied, target) = await ApplyHistoryAsync(redo, true).ConfigureAwait(true);
        if (target is { } range)
        {
            await InvokeScriptAsync("setSelection", range.Top, range.Left, range.Bottom, range.Right).ConfigureAwait(true);
        }

        return applied;
    }

    private async Task<(bool Applied, CellRange? Target)> ApplyHistoryAsync(bool redo, bool shifts)
    {
        var changed = false;
        CellRange? target = null;
        using (HoldRender())
        {
            var entry = redo ? history.TakeRedo() : history.TakeUndo();
            while (entry is not null)
            {
                entry = entry is StructureEdited taken ? Divide(taken, redo) : entry;
                var range = entry switch
                {
                    CellsEdited edited => await ApplyEditAsync(edited, redo).ConfigureAwait(true),
                    StructureEdited structure => ReplayStructure(structure, redo, shifts),
                    _ => null
                };
                target = range ?? target;
                changed |= entry switch
                {
                    SizesEdited sizes => Sheet.Resize(sizes.Changes, redo),
                    HiddenEdited lines => ((lines.Hidden != redo) || LeavesVisible(lines.Lines)) && Sheet.Hide(lines.Lines, lines.Hidden == redo),
                    _ => false
                };
                entry = redo ? history.TakeJoinedRedo(entry) : history.TakeJoinedUndo(entry);
            }
        }

        // Undo or redo may have added or removed rows, so send the new sheet map before JS moves
        await SyncMapAsync().ConfigureAwait(true);
        return (changed || (target is not null), target);
    }

    private async Task<CellRange?> ApplyEditAsync(CellsEdited entry, bool redo)
    {
        var reason = redo ? CellChangeReason.Redo : CellChangeReason.Undo;
        var changes = redo ? entry.Changes : entry.Changes.Reverse();
        var applied = new List<CellChange>();
        using var rendering = HoldRender();
        using (Sheet.BeginUpdate())
        {
            foreach (var change in changes)
            {
                if (!TryLocate(change, out var row, out var column) || Sheet.IsCovered(row, column))
                {
                    continue;
                }

                var snapshot = redo ? change.After : change.Before;
                var old = Sheet.GetValue(row, column);
                Sheet.SetInput(row, column, snapshot.Value, snapshot.Input, snapshot.Error, snapshot.Failed);
                applied.Add(change);
                await HandleAsync(CellCommitted, new CellCommittedEventArgs(Sheet, new CellAddress(change.Row.Index, change.Column.Index), old, snapshot.Value, snapshot.Error, reason)).ConfigureAwait(true);
            }
        }

        CellRange? target = null;
        foreach (var change in applied)
        {
            if (TryLocate(change, out var row, out var column))
            {
                target = target is { } t
                    ? new CellRange(Math.Min(t.Top, row), Math.Min(t.Left, column), Math.Max(t.Bottom, row), Math.Max(t.Right, column))
                    : CellRange.Cell(row, column);
            }
        }

        // Reselects the whole area of a range operation, or the changed cells if a corner row or column is gone
        if ((entry.Area is { } area) && Sheet.Contains(area.Top) && Sheet.Contains(area.Bottom) && Sheet.Contains(area.Left) && Sheet.Contains(area.Right))
        {
            var located = new CellRange(area.Top.Index, area.Left.Index, area.Bottom.Index, area.Right.Index);
            target = target is { } t
                ? new CellRange(Math.Min(t.Top, located.Top), Math.Min(t.Left, located.Left), Math.Max(t.Bottom, located.Bottom), Math.Max(t.Right, located.Right))
                : located;
        }

        return target;
    }

    private EditArea AreaOf(CellRange range) =>
        new(Sheet.Rows[range.Top], Sheet.Columns[range.Left], Sheet.Rows[range.Bottom], Sheet.Columns[range.Right]);

    private StepArea StepAreaOf(CellRange range, (ISizedLine First, ISizedLine Last)? added = null)
    {
        if ((Sheet.RowCount == 0) || (Sheet.ColumnCount == 0))
        {
            return new StepArea(range, null);
        }

        var present = ClipToSheet(range);
        var (top, bottom) = added is (SheetRow first, SheetRow last) ? (first, last) : (Sheet.Rows[present.Top], Sheet.Rows[present.Bottom]);
        var (left, right) = added is (SheetColumn start, SheetColumn end) ? (start, end) : (Sheet.Columns[present.Left], Sheet.Columns[present.Right]);
        return new StepArea(range, new EditArea(top, left, bottom, right));
    }

    private bool TryLocate(CellChange change, out int row, out int column)
    {
        row = change.Row.Index;
        column = change.Column.Index;
        return Sheet.Contains(change.Row) && Sheet.Contains(change.Column);
    }
}
