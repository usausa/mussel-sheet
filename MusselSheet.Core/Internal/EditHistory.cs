namespace MusselSheet.Internal;

// Records user actions only; changes made by the app are not recorded
internal sealed class EditHistory
{
    private readonly LinkedList<EditEntry> undo = new();

    private readonly Stack<EditEntry> redo = new();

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

    public void Clear()
    {
        Generation++;
        undo.Clear();
        redo.Clear();
    }
}

internal abstract record EditEntry
{
    public EditEntry? JoinedTo { get; set; }
}

internal sealed record CellsEdited(IReadOnlyList<CellChange> Changes, EditArea? Area = null) : EditEntry;

// Corners are held as objects, so the area follows inserted and deleted rows and columns
internal sealed record EditArea(SheetRow Top, SheetColumn Left, SheetRow Bottom, SheetColumn Right);

// Holds the row and column objects themselves, so entries that point at their cells stay valid
internal abstract record StructureEdited(bool Inserted, int Index, bool InheritFromNext, CellRange Before, CellRange After) : EditEntry
{
    // Whether the rows are in the sheet now; rows the app removed are not put back by redo
    public bool Present { get; set; }

    public IReadOnlyList<SettingsRule>? RulesWith { get; set; }

    public IReadOnlyList<SettingsRule>? RulesWithout { get; set; }

    public IReadOnlyList<CellRange>? MergesWith { get; set; }

    public IReadOnlyList<CellRange>? MergesWithout { get; set; }
}

// Above is the row just above the block (null at the top); the block is put back directly below it
internal sealed record RowsEdited(bool Inserted, SheetRow? Above, IReadOnlyList<SheetRow> Rows, int Index, bool InheritFromNext, CellRange Before, CellRange After)
    : StructureEdited(Inserted, Index, InheritFromNext, Before, After);

// Left is the column just left of the block (null at the far left); the block is put back directly right of it
internal sealed record ColumnsEdited(bool Inserted, SheetColumn? Left, IReadOnlyList<SheetColumn> Columns, int Index, bool InheritFromNext, CellRange Before, CellRange After)
    : StructureEdited(Inserted, Index, InheritFromNext, Before, After)
{
    public IReadOnlyDictionary<SheetRow, CellData?[]>? Cells { get; set; }
}

internal sealed record SizesEdited(IReadOnlyList<SizeChange> Changes) : EditEntry;

internal sealed record HiddenEdited(IReadOnlyList<ISizedLine> Lines, bool Hidden) : EditEntry;

internal readonly record struct SizeChange(ISizedLine Line, int? Before, int? After);

// Row and column are held as objects, so the change still finds its cell after rows or columns shift
internal sealed record CellChange(SheetRow Row, SheetColumn Column, CellSnapshot Before, CellSnapshot After);

internal readonly record struct CellSnapshot(object? Value, string? Input, string? Error, bool Failed = false);
