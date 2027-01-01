namespace MusselSheet.Internal;

// Records user actions only; changes made by the app are not recorded
internal sealed class EditHistory
{
    private readonly LinkedList<EditEntry> undo = new();

    private readonly Stack<EditEntry> redo = new();

    private (StructureEdited Step, bool Redo)? stalled;

    public int Limit
    {
        get;
        set
        {
            var reduced = value < field;
            field = value;
            if (reduced)
            {
                Trim();
            }
        }
    } = 100;

    public bool CanUndo => undo.Count > 0;

    public bool CanRedo => redo.Count > 0;

    public int Generation { get; private set; }

    public IEnumerable<EditEntry> UndoOrder
    {
        get
        {
            for (var node = undo.Last; node is not null; node = node.Previous)
            {
                yield return node.Value;
            }
        }
    }

    public IEnumerable<EditEntry> RedoOrder => redo;

    public void Record(EditEntry entry, EditEntry? joinedTo = null)
    {
        entry.JoinedTo = ReferenceEquals(undo.Last?.Value, joinedTo) ? joinedTo : null;
        undo.AddLast(entry);
        Trim();
        redo.Clear();
    }

    private void Trim()
    {
        var limit = Math.Max(Limit, 0);
        while ((undo.Count > limit) && (undo.Count(x => x.JoinedTo is null) > limit))
        {
            do
            {
                undo.RemoveFirst();
            }
            while (undo.First?.Value.JoinedTo is not null);
        }
    }

    public EditEntry? TakeUndo()
    {
        if (undo.Last is not { } node)
        {
            return null;
        }

        undo.RemoveLast();
        redo.Push(node.Value);
        return node.Value;
    }

    public EditEntry? TakeRedo()
    {
        if (!redo.TryPop(out var entry))
        {
            return null;
        }

        undo.AddLast(entry);
        return entry;
    }

    public EditEntry? TakeJoinedUndo(EditEntry taken) =>
        (taken.JoinedTo is { } joined) && ReferenceEquals(undo.Last?.Value, joined) ? TakeUndo() : null;

    public EditEntry? TakeJoinedRedo(EditEntry taken) =>
        redo.TryPeek(out var next) && ReferenceEquals(next.JoinedTo, taken) ? TakeRedo() : null;

    public void Divide(StructureEdited taken, IReadOnlyList<StructureEdited> parts, bool redoing)
    {
        StructureEdited[] order = redoing ? [.. parts] : [.. parts.Reverse()];
        if (redoing)
        {
            undo.RemoveLast();
        }
        else
        {
            redo.Pop();
        }

        if (redo.TryPeek(out var next) && ReferenceEquals(next.JoinedTo, taken))
        {
            next.JoinedTo = order[^1];
        }

        order[0].JoinedTo = taken.JoinedTo;
        for (var i = 1; i < order.Length; i++)
        {
            order[i].JoinedTo = order[i - 1];
        }

        var kept = redoing ? 1 : order.Length - 1;
        foreach (var part in order.Take(kept))
        {
            undo.AddLast(part);
        }

        foreach (var part in order.Skip(kept).Reverse())
        {
            redo.Push(part);
        }
    }

    public void Clear()
    {
        Generation++;
        undo.Clear();
        redo.Clear();
        stalled = null;
    }

    public void Follow(List<LineChange> changes, IReadOnlyList<SettingsRule> rules)
    {
        var (undone, redone) = (changes, changes);
        if (stalled is { } last)
        {
            List<LineChange> all = [.. last.Step.Move(last.Step.Present, last.Redo), .. changes];
            (undone, redone) = last.Redo ? (changes, all) : (all, changes);
            stalled = null;
        }

        Follow(UndoOrder, false, undone, rules);
        Follow(RedoOrder, true, redone, rules);
    }

    public void Settle(IReadOnlyList<SettingsRule> rules, StructureEdited? taken = null)
    {
        if (stalled is not { } last)
        {
            return;
        }

        var behind = last.Redo ? RedoOrder : UndoOrder;
        stalled = null;
        Follow(taken is null ? behind : behind.Prepend(taken), last.Redo, last.Step.Move(last.Step.Present, last.Redo), rules);
    }

    public bool GoesBack(StructureEdited step, bool redoing)
    {
        if ((stalled is not { } last) || !ReferenceEquals(last.Step, step) || (last.Redo == redoing))
        {
            return false;
        }

        stalled = null;
        return true;
    }

    public void Stall(StructureEdited step, bool redoing)
    {
        if (step.Toggles(redoing))
        {
            stalled = (step, redoing);
            return;
        }

        var behind = (redoing ? UndoOrder : RedoOrder).SkipWhile(x => !ReferenceEquals(x, step)).Skip(1);
        Follow(behind, !redoing, step.Move(!step.Present, !redoing), step.Present ? step.RulesWithout : step.RulesWith);
    }

    private static void Follow(IEnumerable<EditEntry> entries, bool redoing, List<LineChange> changes, IReadOnlyList<SettingsRule>? rules)
    {
        if (changes.Count == 0)
        {
            return;
        }

        foreach (var step in entries.OfType<StructureEdited>())
        {
            (changes, rules) = step.Follow(changes, rules, redoing);
            if (changes.Count == 0)
            {
                return;
            }
        }
    }
}

internal abstract record EditEntry
{
    public EditEntry? JoinedTo { get; set; }
}

internal sealed record CellsEdited(IReadOnlyList<CellChange> Changes, EditArea? Area = null) : EditEntry;

// Corners are held as objects, so the area follows inserted and deleted rows and columns
internal sealed record EditArea(SheetRow Top, SheetColumn Left, SheetRow Bottom, SheetColumn Right);

internal readonly record struct StepArea(CellRange Range, EditArea? Corners);

// Holds the row and column objects themselves, so entries that point at their cells stay valid
internal abstract record StructureEdited(Axis Axis, IReadOnlyList<ISizedLine> Lines, bool Inserted, int Index, bool InheritFromNext, StepArea Before, StepArea After) : EditEntry
{
    // Whether the rows are in the sheet now; rows the app removed are not put back by redo
    public bool Present { get; set; }

    public LineBlock Block { get; } = new(Index, Lines.Count);

    public IReadOnlyList<SettingsRule>? RulesWith { get; set; }

    public IReadOnlyList<SettingsRule>? RulesWithout { get; set; }

    public IReadOnlyList<CellRange>? MergesWith { get; set; }

    public IReadOnlyList<CellRange>? MergesWithout { get; set; }

    public bool Toggles(bool redoing) => Present != (Inserted == redoing);

    public List<LineChange> Move(bool insert, bool first)
    {
        if (!Present)
        {
            return [new LineChange(Axis, insert, Block.Index, Lines.Count, null, insert ? Lines : null, first)];
        }

        var runs = Block.Runs.Select(x => new LineChange(Axis, insert, x.Start, x.Count, null, null, first));
        return insert ? [.. runs] : [.. runs.Reverse()];
    }

    public (List<LineChange> Changes, IReadOnlyList<SettingsRule>? Rules) Follow(List<LineChange> changes, IReadOnlyList<SettingsRule>? rules, bool redoing)
    {
        var other = new List<LineChange>(changes.Count);
        var known = true;
        foreach (var change in changes)
        {
            if (change.Axis != Axis)
            {
                other.Add(change);
            }
            else if (Present)
            {
                known &= Block.FollowPresent(change, Lines, redoing, other);
            }
            else
            {
                Block.FollowAbsent(change, other);
            }
        }

        var (with, without) = Present ? (changes, other) : (other, changes);
        MergesWith = Moved(MergesWith, with);
        MergesWithout = Moved(MergesWithout, without);
        (RulesWith, RulesWithout) = (Moved(RulesWith, with), Moved(RulesWithout, without));
        var expected = Present ? RulesWith : RulesWithout;
        if (!known || (rules is null) || (expected is null) || (CurrentOf(rules, expected) is not { } kept))
        {
            (RulesWith, RulesWithout) = (null, null);
            return (Toggles(redoing) ? other : changes, null);
        }

        (RulesWith, RulesWithout) = Present ? (kept, RulesWithout) : (RulesWith, kept);
        return Toggles(redoing) ? (other, Present ? RulesWithout : RulesWith) : (changes, rules);
    }

    private static IReadOnlyList<SettingsRule>? CurrentOf(IReadOnlyList<SettingsRule> rules, IReadOnlyList<SettingsRule> expected)
    {
        if (rules.Count < expected.Count)
        {
            return null;
        }

        var same = true;
        for (var i = 0; i < expected.Count; i++)
        {
            if (!ReferenceEquals(rules[i], expected[i]))
            {
                if (rules[i] != expected[i])
                {
                    return null;
                }

                same = false;
            }
        }

        return same ? expected : [.. rules.Take(expected.Count)];
    }

    private static IReadOnlyList<SettingsRule>? Moved(IReadOnlyList<SettingsRule>? rules, List<LineChange> changes)
    {
        for (var i = 0; (i < changes.Count) && (rules is { Count: > 0 }); i++)
        {
            rules = changes[i].Apply(rules);
        }

        return rules;
    }

    private static IReadOnlyList<CellRange>? Moved(IReadOnlyList<CellRange>? merges, List<LineChange> changes)
    {
        for (var i = 0; (i < changes.Count) && (merges is { Count: > 0 }); i++)
        {
            merges = changes[i].Apply(merges);
        }

        return merges;
    }
}

internal sealed record RowsEdited(bool Inserted, IReadOnlyList<SheetRow> Rows, int Index, bool InheritFromNext, StepArea Before, StepArea After)
    : StructureEdited(Axis.Row, Rows, Inserted, Index, InheritFromNext, Before, After);

internal sealed record ColumnsEdited(bool Inserted, IReadOnlyList<SheetColumn> Columns, int Index, bool InheritFromNext, StepArea Before, StepArea After)
    : StructureEdited(Axis.Column, Columns, Inserted, Index, InheritFromNext, Before, After)
{
    public IReadOnlyDictionary<SheetRow, CellData?[]>? Cells { get; set; }
}

internal sealed record SizesEdited(IReadOnlyList<SizeChange> Changes) : EditEntry;

internal sealed record HiddenEdited(IReadOnlyList<ISizedLine> Lines, bool Hidden) : EditEntry;

internal readonly record struct SizeChange(ISizedLine Line, int? Before, int? After);

// Row and column are held as objects, so the change still finds its cell after rows or columns shift
internal sealed record CellChange(SheetRow Row, SheetColumn Column, CellSnapshot Before, CellSnapshot After);

internal readonly record struct CellSnapshot(object? Value, string? Input, string? Error, bool Failed = false);
