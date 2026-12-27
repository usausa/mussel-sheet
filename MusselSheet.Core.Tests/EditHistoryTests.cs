namespace MusselSheet;

using MusselSheet.Internal;

public sealed class EditHistoryTests
{
    [Fact]
    public void UndoAndRedoMoveEntriesBetweenTheStacks()
    {
        var history = new EditHistory();
        var first = Entry();
        var second = Entry();
        history.Record(first);
        history.Record(second);

        Assert.Same(second, history.TakeUndo());
        Assert.True(history.CanRedo);
        Assert.Same(second, history.TakeRedo());
        Assert.Same(second, history.TakeUndo());
        Assert.Same(first, history.TakeUndo());
        Assert.Null(history.TakeUndo());
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void OnlyClearingStartsANewGeneration()
    {
        var history = new EditHistory();
        var first = history.Generation;
        history.Record(Entry());
        history.TakeUndo();
        history.TakeRedo();
        var kept = history.Generation;

        history.Clear();

        Assert.Equal(first, kept);
        Assert.Equal(first + 1, history.Generation);
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void RecordingClearsRedo()
    {
        var history = new EditHistory();
        history.Record(Entry());
        history.TakeUndo();

        history.Record(Entry());

        Assert.False(history.CanRedo);
        Assert.Null(history.TakeRedo());
    }

    [Fact]
    public void OldestEntriesAreDroppedOverTheLimit()
    {
        var history = new EditHistory { Limit = 2 };
        EditEntry[] entries = [Entry(), Entry(), Entry()];
        foreach (var entry in entries)
        {
            history.Record(entry);
        }

        Assert.Same(entries[2], history.TakeUndo());
        Assert.Same(entries[1], history.TakeUndo());
        Assert.Null(history.TakeUndo());
    }

    [Fact]
    public void ALowerLimitDropsTheOldestEntriesAtOnce()
    {
        var history = new EditHistory();
        EditEntry[] entries = [Entry(), Entry(), Entry(), Entry()];
        history.Record(entries[0]);
        history.Record(entries[1], entries[0]);
        history.Record(entries[2]);
        history.Record(entries[3]);

        history.Limit = 2;
        var kept = history.UndoOrder.ToList();
        history.Limit = 5;
        history.Limit = 0;

        Assert.Equal([entries[3], entries[2]], kept);
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void AJoinedEntryIsTakenWithTheOneBeforeIt()
    {
        var history = new EditHistory();
        var (earlier, first, joined) = (Entry(), Entry(), Entry());
        history.Record(earlier);
        history.Record(first);
        history.Record(joined, first);

        Assert.Same(joined, history.TakeUndo());
        Assert.Same(first, history.TakeJoinedUndo(joined));
        Assert.Null(history.TakeJoinedUndo(first));
        Assert.Same(first, history.TakeRedo());
        Assert.Null(history.TakeJoinedRedo(earlier));
        Assert.Same(joined, history.TakeJoinedRedo(first));
        Assert.Null(history.TakeJoinedRedo(joined));
        Assert.Same(joined, history.TakeUndo());
    }

    [Fact]
    public void EntriesRecordedOneByOneAreTakenOneByOne()
    {
        var history = new EditHistory();
        var (first, second) = (Entry(), Entry());
        history.Record(first);
        history.Record(second);

        history.TakeUndo();
        var undone = history.TakeJoinedUndo(second);
        history.TakeUndo();
        history.TakeRedo();
        var redone = history.TakeJoinedRedo(first);

        Assert.Null(undone);
        Assert.Null(redone);
        Assert.Same(second, history.TakeRedo());
    }

    [Fact]
    public void AnEntryIsNotJoinedToOneThatIsNoLongerTheLast()
    {
        var history = new EditHistory();
        var (first, other, second) = (Entry(), Entry(), Entry());
        history.Record(first);
        history.Record(other);
        history.Record(second, first);
        var behind = second.JoinedTo;

        history.Clear();
        history.Record(first);
        history.TakeUndo();
        history.Record(second, first);

        Assert.Null(behind);
        Assert.Null(second.JoinedTo);
        Assert.Same(second, history.TakeUndo());
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void ARecordBetweenJoinedEntriesEndsTheStep()
    {
        var history = new EditHistory();
        var (first, joined, other) = (Entry(), Entry(), Entry());
        history.Record(first);
        history.Record(joined, first);
        history.TakeUndo();

        history.Record(other);

        Assert.Null(history.TakeJoinedUndo(joined));
        Assert.Same(other, history.TakeUndo());
        Assert.Null(history.TakeJoinedUndo(other));
        Assert.Same(first, history.TakeUndo());
    }

    [Fact]
    public void JoinedEntriesCountAsOneStepAndAreDroppedTogether()
    {
        var history = new EditHistory { Limit = 2 };
        EditEntry[] entries = [Entry(), Entry(), Entry(), Entry()];
        history.Record(entries[0]);
        history.Record(entries[1], entries[0]);
        history.Record(entries[2]);
        var full = history.UndoOrder.ToArray();

        history.Record(entries[3]);

        Assert.Equal([entries[2], entries[1], entries[0]], full, ReferenceEqualityComparer.Instance);
        Assert.Equal([entries[3], entries[2]], history.UndoOrder, ReferenceEqualityComparer.Instance);
    }

    [Fact]
    public void NothingIsKeptWithoutALimitToFillEvenWhenJoined()
    {
        var history = new EditHistory { Limit = 0 };
        var first = Entry();
        history.Record(first);
        history.Record(Entry(), first);

        Assert.False(history.CanUndo);
    }

    private static CellsEdited Entry() => new([]);
}
