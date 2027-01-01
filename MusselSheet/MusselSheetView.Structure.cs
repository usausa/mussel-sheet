namespace MusselSheet;

using MusselSheet.Internal;

public sealed partial class MusselSheetView
{
    // The sheet map is sent before returning, because JS moves to the new row right away
    internal async Task<bool> AddRowFromScriptAsync(int row, int column)
    {
        if ((LastRowEnterMode != SheetLastRowEnterMode.AddRow) || !IsEditable(row, column))
        {
            return false;
        }

        var (anchor, cellColumn) = (Sheet.Rows[row], Sheet.Columns[column]);
        var inserting = new SheetRowsInsertingEventArgs(Sheet, row + 1, 1);
        await HandleAsync(RowsInserting, inserting).ConfigureAwait(true);
        if (inserting.Cancel || !Sheet.Contains(anchor) || !Sheet.Contains(cellColumn))
        {
            return false;
        }

        // Undo returns to the cell where Enter was pressed; redo goes back to the added row
        var index = anchor.Index + 1;
        var rows = Sheet.CreateRows(1, anchor.Height);
        var before = StepAreaOf(CellRange.Cell(anchor.Index, cellColumn.Index));
        var after = StepAreaOf(CellRange.Cell(index, cellColumn.Index), (rows[0], rows[0]));
        Perform(new RowsEdited(true, rows, index, false, before, after));
        await SyncMapAsync().ConfigureAwait(true);
        return true;
    }

    // The sheet map is sent before returning, because JS selects the returned range right away
    internal async Task<int[]?> ChangeStructureAsync(string action, int top, int left, int bottom, int right, int row, int column)
    {
        if ((Sheet.RowCount == 0) || (Sheet.ColumnCount == 0))
        {
            return null;
        }

        var selection = ClipToSheet(new CellRange(top, left, bottom, right));
        var active = new CellAddress(Math.Clamp(row, selection.Top, selection.Bottom), Math.Clamp(column, selection.Left, selection.Right));
        var result = action switch
        {
            "insertRowsAbove" when AllowInsertRows => await InsertRowsAsync(selection, active, false).ConfigureAwait(true),
            "insertRowsBelow" when AllowInsertRows => await InsertRowsAsync(selection, active, true).ConfigureAwait(true),
            "deleteRows" when AllowDeleteRows => await DeleteRowsAsync(selection, active).ConfigureAwait(true),
            "insertColumnsLeft" when AllowInsertColumns => await InsertColumnsAsync(selection, active, false).ConfigureAwait(true),
            "insertColumnsRight" when AllowInsertColumns => await InsertColumnsAsync(selection, active, true).ConfigureAwait(true),
            "deleteColumns" when AllowDeleteColumns => await DeleteColumnsAsync(selection, active).ConfigureAwait(true),
            _ => null
        };
        if (result is not { } after)
        {
            return null;
        }

        await SyncMapAsync().ConfigureAwait(true);
        var (range, cell) = after;
        return [range.Top, range.Left, range.Bottom, range.Right, cell.Row, cell.Column];
    }

    private async Task<(CellRange Range, CellAddress Active)?> InsertRowsAsync(CellRange selection, CellAddress active, bool below) =>
        await InsertRowsAsync(selection, null, selection.Bottom - selection.Top + 1, below).ConfigureAwait(true) is { } entry
            ? (entry.After.Range, new CellAddress(entry.Index, entry.After.Range.Left + active.Column - selection.Left))
            : null;

    private async Task<RowsEdited?> InsertRowsAsync(CellRange selection, SheetColumn[]? pasteColumns, int count, bool below)
    {
        var (rows, columns) = (RowsOf(selection), ColumnsOf(selection));
        var anchor = rows[below ? ^1 : 0];
        var inserting = new SheetRowsInsertingEventArgs(Sheet, below ? anchor.Index + 1 : anchor.Index, count);
        await HandleAsync(RowsInserting, inserting).ConfigureAwait(true);
        var selected = Relocate(rows, columns, selection);
        var across = pasteColumns is null ? (selected.Left, selected.Right) : Span(pasteColumns);
        if (inserting.Cancel || !Sheet.Contains(anchor) || (across is not { } span))
        {
            return null;
        }

        var index = below ? anchor.Index + 1 : anchor.Index;
        var added = Sheet.CreateRows(count, anchor.Height);
        var after = StepAreaOf(new CellRange(index, span.First, index + count - 1, span.Last), (added[0], added[^1]));
        var entry = new RowsEdited(true, added, index, !below, StepAreaOf(selected), after);
        Perform(entry);
        return entry;
    }

    private async Task<(CellRange Range, CellAddress Active)?> DeleteRowsAsync(CellRange selection, CellAddress active)
    {
        var count = selection.Bottom - selection.Top + 1;
        if (!LeavesVisible(Axis.Row, selection.Top, selection.Bottom))
        {
            return null;
        }

        var (rows, columns) = (RowsOf(selection), ColumnsOf(selection));
        if (Array.Exists(rows, Sheet.HoldsReadOnlyItem))
        {
            return null;
        }

        var deleting = new SheetRowsDeletingEventArgs(Sheet, selection.Top, count);
        await HandleAsync(RowsDeleting, deleting).ConfigureAwait(true);
        if (deleting.Cancel || (Span(rows) is not { } left) || !LeavesVisible(Axis.Row, left.First, left.Last) || Array.Exists(rows, Sheet.HoldsReadOnlyItem))
        {
            return null;
        }

        var moved = Relocate(rows, columns, selection);
        var area = StepAreaOf(moved);
        var entry = new RowsEdited(false, rows, moved.Top, false, area, area) { Present = true };
        Perform(entry);
        return Clipped(selection, active, moved);
    }

    private async Task<(CellRange Range, CellAddress Active)?> InsertColumnsAsync(CellRange selection, CellAddress active, bool right)
    {
        var count = selection.Right - selection.Left + 1;
        var (rows, columns) = (RowsOf(selection), ColumnsOf(selection));
        var anchor = columns[right ? ^1 : 0];
        var inserting = new SheetColumnsInsertingEventArgs(Sheet, right ? anchor.Index + 1 : anchor.Index, count);
        await HandleAsync(ColumnsInserting, inserting).ConfigureAwait(true);
        if (inserting.Cancel || !Sheet.Contains(anchor))
        {
            return null;
        }

        var index = right ? anchor.Index + 1 : anchor.Index;
        var before = Relocate(rows, columns, selection);
        var after = new CellRange(before.Top, index, before.Bottom, index + count - 1);
        var added = Sheet.CreateColumns(count, anchor.Width);
        var entry = new ColumnsEdited(true, added, index, !right, StepAreaOf(before), StepAreaOf(after, (added[0], added[^1])));
        Perform(entry);
        return (after, new CellAddress(before.Top + active.Row - selection.Top, index));
    }

    private async Task<(CellRange Range, CellAddress Active)?> DeleteColumnsAsync(CellRange selection, CellAddress active)
    {
        var count = selection.Right - selection.Left + 1;
        if (!LeavesVisible(Axis.Column, selection.Left, selection.Right))
        {
            return null;
        }

        var (rows, columns) = (RowsOf(selection), ColumnsOf(selection));
        var deleting = new SheetColumnsDeletingEventArgs(Sheet, selection.Left, count);
        await HandleAsync(ColumnsDeleting, deleting).ConfigureAwait(true);
        if (deleting.Cancel || (Span(columns) is not { } left) || !LeavesVisible(Axis.Column, left.First, left.Last))
        {
            return null;
        }

        var moved = Relocate(rows, columns, selection);
        var area = StepAreaOf(moved);
        var entry = new ColumnsEdited(false, columns, moved.Left, false, area, area) { Present = true };
        Perform(entry);
        return Clipped(selection, active, moved);
    }

    // A computation can throw when the rows or columns are already in place, so the step is recorded all the same
    private void Perform(StructureEdited entry)
    {
        history.Settle(Sheet.Rules);
        try
        {
            ApplyStructure(entry, true, false);
        }
        finally
        {
            history.Record(entry);
            FollowNested();
        }
    }

    private CellRange? ReplayStructure(StructureEdited entry, bool redo, bool shifts)
    {
        if (history.GoesBack(entry, redo))
        {
            return null;
        }

        history.Settle(Sheet.Rules, entry);
        var present = entry.Present;
        try
        {
            return ApplyStructure(entry, redo, shifts);
        }
        finally
        {
            if (entry.Present == present)
            {
                history.Stall(entry, redo);
            }

            FollowNested();
        }
    }

    private StructureEdited Divide(StructureEdited entry, bool redo)
    {
        if (!entry.Present || (entry.Inserted == redo))
        {
            return entry;
        }

        history.Settle(Sheet.Rules, entry);
        if (!CanDivide(entry))
        {
            return entry;
        }

        var lines = entry.Lines;
        var (first, last) = (lines[0].Index, lines[^1].Index);
        var taken = redo ? entry.After : entry.Before;
        taken = taken with { Range = Moved(taken.Range, entry.Axis, first - entry.Index) };
        var put = redo ? entry.Before : entry.After;
        var range = put.Range;
        put = put with { Range = entry.Axis == Axis.Row ? new CellRange(first, range.Left, last, range.Right) : new CellRange(range.Top, first, range.Bottom, last) };
        var (before, after) = redo ? (put, taken) : (taken, put);
        var (rules, merges) = (entry.RulesWith, entry.MergesWith);
        var parts = new List<StructureEdited>();
        for (var end = lines.Count; end > 0;)
        {
            var start = end - 1;
            while ((start > 0) && (lines[start - 1].Index == lines[start].Index - 1))
            {
                start--;
            }

            var index = lines[start].Index;
            var run = lines.Take(start..end);
            StructureEdited part = entry.Axis == Axis.Row
                ? new RowsEdited(entry.Inserted, [.. run.Cast<SheetRow>()], index, entry.InheritFromNext, before, after)
                : new ColumnsEdited(entry.Inserted, [.. run.Cast<SheetColumn>()], index, entry.InheritFromNext, before, after);
            var removal = new LineChange(entry.Axis, false, index, end - start);
            (part.Present, part.RulesWith, part.MergesWith) = (true, rules, merges);
            rules = start == 0 ? entry.RulesWithout : rules is null ? null : removal.Apply(rules);
            merges = merges is null ? null : removal.Apply(merges);
            (part.RulesWithout, part.MergesWithout) = (rules, merges);
            parts.Add(part);
            end = start;
        }

        history.Divide(entry, parts, redo);
        return parts[0];
    }

    private bool CanDivide(StructureEdited entry) => entry switch
    {
        RowsEdited { Rows: var rows } => (Span(rows) is null) && rows.All(Sheet.Contains) && LeavesVisible(rows) && !rows.Any(Sheet.HoldsReadOnlyItem),
        ColumnsEdited { Columns: var columns } => (Span(columns) is null) && columns.All(Sheet.Contains) && LeavesVisible(columns),
        _ => false
    };

    private CellRange? ApplyStructure(StructureEdited entry, bool redo, bool shifts)
    {
        var target = redo ? entry.After : entry.Before;
        var put = entry.Inserted == redo;
        historyShifts = shifts;
        try
        {
            return entry switch
            {
                RowsEdited rows => put ? PutBack(rows, target) : TakeAway(rows, target),
                ColumnsEdited columns => put ? PutBack(columns, target) : TakeAway(columns, target),
                _ => null
            };
        }
        finally
        {
            historyShifts = false;
        }
    }

    private void OwnStructure(Action change)
    {
        ownStructure++;
        nestedChanges = null;
        try
        {
            change();
        }
        finally
        {
            ownStructure--;
        }
    }

    // Null if the rows are already in or the app merged cells across their place; otherwise target shifted to where they went
    private CellRange? PutBack(RowsEdited entry, StepArea target)
    {
        if (entry.Present || entry.Rows.Any(Sheet.Contains))
        {
            return null;
        }

        var index = entry.Block.Index;
        if (MergedAcross(entry, Axis.Row, index))
        {
            return null;
        }

        var before = Sheet.Rules.ToArray();
        var rules = RulesToPut(entry, Axis.Row, index, entry.Rows.Count, Sheet.RowCount);
        var (merges, mergesBefore) = MergesToPut(entry, Axis.Row, index, entry.Rows.Count);
        (entry.RulesWith, entry.RulesWithout, entry.Present) = (rules, before, true);
        (entry.MergesWith, entry.MergesWithout) = (merges, mergesBefore);
        var source = SourceOf(entry, index, entry.Rows.Count, Sheet.RowCount);
        OwnStructure(() => Sheet.PutRows(index, entry.Rows, rules, merges, source));
        return Shift(target, Axis.Row, index - entry.Index);
    }

    // Null if the rows are not in the sheet, the app removed some, no other row shows, or one holds an element of a read-only list
    private CellRange? TakeAway(RowsEdited entry, StepArea target)
    {
        if (!entry.Present || (Span(entry.Rows) is null) || !LeavesVisible(entry.Rows) || entry.Rows.Any(Sheet.HoldsReadOnlyItem))
        {
            return null;
        }

        var (index, count) = (entry.Rows[0].Index, entry.Rows.Count);
        entry.Block.MoveTo(index, count);
        entry.Block.Above = index > 0 ? Sheet.Rows[index - 1] : null;
        var before = Sheet.Rules.ToArray();
        var rules = RulesToTake(entry, Axis.Row, index, count);
        var (merges, mergesBefore) = MergesToTake(entry, Axis.Row, index, count);
        (entry.RulesWith, entry.RulesWithout, entry.Present) = (before, rules, false);
        (entry.MergesWith, entry.MergesWithout) = (mergesBefore, merges);
        OwnStructure(() => Sheet.TakeRows(index, count, rules, merges));
        return Shift(target, Axis.Row, index - entry.Index);
    }

    private CellRange? PutBack(ColumnsEdited entry, StepArea target)
    {
        if (entry.Present || entry.Columns.Any(Sheet.Contains))
        {
            return null;
        }

        var index = entry.Block.Index;
        if (MergedAcross(entry, Axis.Column, index))
        {
            return null;
        }

        var before = Sheet.Rules.ToArray();
        var rules = RulesToPut(entry, Axis.Column, index, entry.Columns.Count, Sheet.ColumnCount);
        var (merges, mergesBefore) = MergesToPut(entry, Axis.Column, index, entry.Columns.Count);
        var cells = entry.Cells;
        (entry.RulesWith, entry.RulesWithout, entry.Present, entry.Cells) = (rules, before, true, null);
        (entry.MergesWith, entry.MergesWithout) = (merges, mergesBefore);
        OwnStructure(() => Sheet.PutColumns(index, entry.Columns, cells, rules, merges));
        return Shift(target, Axis.Column, index - entry.Index);
    }

    private CellRange? TakeAway(ColumnsEdited entry, StepArea target)
    {
        if (!entry.Present || (Span(entry.Columns) is null) || !LeavesVisible(entry.Columns))
        {
            return null;
        }

        var (index, count) = (entry.Columns[0].Index, entry.Columns.Count);
        entry.Block.MoveTo(index, count);
        entry.Block.Above = index > 0 ? Sheet.Columns[index - 1] : null;
        var before = Sheet.Rules.ToArray();
        var rules = RulesToTake(entry, Axis.Column, index, count);
        var (merges, mergesBefore) = MergesToTake(entry, Axis.Column, index, count);
        var cells = new Dictionary<SheetRow, CellData?[]>();
        (entry.RulesWith, entry.RulesWithout, entry.Present, entry.Cells) = (before, rules, false, cells);
        (entry.MergesWith, entry.MergesWithout) = (mergesBefore, merges);
        OwnStructure(() => Sheet.TakeColumns(index, count, rules, merges, cells));
        return Shift(target, Axis.Column, index - entry.Index);
    }

    private void FollowStructure(SheetChangedEventArgs e)
    {
        var change = ChangeOf(e);
        if (ownStructure == 0)
        {
            if (history.CanUndo || history.CanRedo)
            {
                history.Follow([change], Sheet.Rules);
            }
        }
        else if (nestedChanges is null)
        {
            nestedChanges = [];
        }
        else
        {
            nestedChanges.Add(change);
        }
    }

    private void FollowNested()
    {
        if (nestedChanges is { Count: > 0 } changes)
        {
            history.Follow(changes, Sheet.Rules);
        }

        nestedChanges = null;
    }

    private LineChange ChangeOf(SheetChangedEventArgs e)
    {
        var axis = e.Kind is SheetChangeKind.RowsInserted or SheetChangeKind.RowsDeleted ? Axis.Row : Axis.Column;
        var inserted = e.Kind is SheetChangeKind.RowsInserted or SheetChangeKind.ColumnsInserted;
        var returns = inserted && (axis == Axis.Row ? Sheet.Rows[e.Index].WasRemoved : Sheet.Columns[e.Index].WasRemoved);
        return new LineChange(axis, inserted, e.Index, e.Count, e.InheritedFrom, returns ? [.. LinesOf(axis).Skip(e.Index).Take(e.Count)] : null);
    }

    private bool MergedAcross(StructureEdited entry, Axis axis, int index) =>
        (entry.MergesWithout is { } without) && Sheet.MergeAreas.Any(x => Straddles(x, axis, index) && !without.Contains(x));

    private static bool Straddles(CellRange merge, Axis axis, int index) =>
        axis == Axis.Row ? (merge.Top < index) && (merge.Bottom >= index) : (merge.Left < index) && (merge.Right >= index);

    // The earlier rules if unchanged, plus shifted ones the app appended; otherwise inherited from the neighbor
    private List<SettingsRule> RulesToPut(StructureEdited entry, Axis axis, int index, int count, int total)
    {
        var current = Sheet.Rules;
        if ((entry.RulesWith is { } with) && (entry.RulesWithout is { } without) && StartsWith(current, without))
        {
            return [.. with, .. RangeTransform.Insert([.. current.Skip(without.Count)], axis, index, count, false, null)];
        }

        var source = SourceOf(entry, index, count, total);
        return RangeTransform.Insert(current, axis, index, count, source is not null, source);
    }

    private static int? SourceOf(StructureEdited entry, int index, int count, int total)
    {
        var source = entry.InheritFromNext ? index + count : index - 1;
        if ((source < 0) || (source >= total + count))
        {
            source = entry.InheritFromNext ? index - 1 : index + count;
        }

        return (source < 0) || (source >= total + count) ? null : source;
    }

    private List<SettingsRule> RulesToTake(StructureEdited entry, Axis axis, int index, int count)
    {
        var current = Sheet.Rules;
        if ((entry.RulesWith is { } with) && (entry.RulesWithout is { } without) && StartsWith(current, with))
        {
            return [.. without, .. RangeTransform.Remove([.. current.Skip(with.Count)], axis, index, count)];
        }

        return RangeTransform.Remove(current, axis, index, count);
    }

    // The earlier merges if unchanged, which brings back dropped ones; otherwise the current ones shifted, with the step's own merges where no merge is
    private (IReadOnlyList<CellRange> Next, IReadOnlyList<CellRange> Before) MergesToPut(StructureEdited entry, Axis axis, int index, int count)
    {
        var before = Sheet.MergeAreas.ToArray();
        if ((entry.MergesWith is { } with) && (entry.MergesWithout is { } without) && before.SequenceEqual(without))
        {
            return (with, before);
        }

        var next = RangeTransform.InsertMerges(before, axis, index, count);
        foreach (var merge in entry.MergesWith ?? [])
        {
            var left = RangeTransform.RemoveMerges([merge], axis, index, count);
            if ((left is [var kept]) && !before.Contains(kept))
            {
                continue;
            }

            CellRange? current = left is [var image] ? RangeTransform.InsertMerges([image], axis, index, count)[0] : null;
            if ((current == merge) || next.Exists(x => (x != current) && x.Intersects(merge)))
            {
                continue;
            }

            if (current is { } old)
            {
                next.Remove(old);
            }

            next.Add(merge);
        }

        return (next, before);
    }

    private (IReadOnlyList<CellRange> Next, IReadOnlyList<CellRange> Before) MergesToTake(StructureEdited entry, Axis axis, int index, int count)
    {
        var before = Sheet.MergeAreas.ToArray();
        if ((entry.MergesWith is { } with) && (entry.MergesWithout is { } without) && before.SequenceEqual(with))
        {
            return (without, before);
        }

        return (RangeTransform.RemoveMerges(before, axis, index, count), before);
    }

    // Compared by reference: any row or column change or added rule produces new rule objects
    private static bool StartsWith(IReadOnlyList<SettingsRule> rules, IReadOnlyList<SettingsRule> prefix)
    {
        if (rules.Count < prefix.Count)
        {
            return false;
        }

        for (var i = 0; i < prefix.Count; i++)
        {
            if (!ReferenceEquals(rules[i], prefix[i]))
            {
                return false;
            }
        }

        return true;
    }

    private CellRange? Shift(StepArea area, Axis axis, int delta)
    {
        if ((Sheet.RowCount == 0) || (Sheet.ColumnCount == 0))
        {
            return null;
        }

        var range = Moved(area.Range, axis, delta);
        if (area.Corners is { } corners)
        {
            var (top, bottom) = Sheet.Contains(corners.Top) && Sheet.Contains(corners.Bottom) ? (corners.Top.Index, corners.Bottom.Index) : (range.Top, range.Bottom);
            var (left, right) = Sheet.Contains(corners.Left) && Sheet.Contains(corners.Right) ? (corners.Left.Index, corners.Right.Index) : (range.Left, range.Right);
            range = new CellRange(top, left, bottom, right);
        }

        return ClipToSheet(range);
    }

    private static CellRange Moved(CellRange range, Axis axis, int delta) => axis == Axis.Row
        ? new CellRange(range.Top + delta, range.Left, range.Bottom + delta, range.Right)
        : new CellRange(range.Top, range.Left + delta, range.Bottom, range.Right + delta);

    private (CellRange Range, CellAddress Active) Clipped(CellRange selection, CellAddress active, CellRange moved)
    {
        var clipped = ClipToSheet(moved);
        var (row, column) = (moved.Top + active.Row - selection.Top, moved.Left + active.Column - selection.Left);
        return (clipped, new CellAddress(Math.Clamp(row, clipped.Top, clipped.Bottom), Math.Clamp(column, clipped.Left, clipped.Right)));
    }

    private CellRange ClipToSheet(CellRange range)
    {
        var top = Math.Clamp(range.Top, 0, Sheet.RowCount - 1);
        var left = Math.Clamp(range.Left, 0, Sheet.ColumnCount - 1);
        return new CellRange(top, left, Math.Clamp(range.Bottom, top, Sheet.RowCount - 1), Math.Clamp(range.Right, left, Sheet.ColumnCount - 1));
    }
}
