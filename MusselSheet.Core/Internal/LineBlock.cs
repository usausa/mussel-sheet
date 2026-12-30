namespace MusselSheet.Internal;

internal readonly record struct LineChange(Axis Axis, bool Inserted, int Index, int Count, int? Source = null, IReadOnlyList<ISizedLine>? Lines = null, bool First = false)
{
    public List<SettingsRule> Apply(IReadOnlyList<SettingsRule> rules) =>
        Inserted ? RangeTransform.Insert(rules, Axis, Index, Count, Source is not null, Source) : RangeTransform.Remove(rules, Axis, Index, Count);

    public List<CellRange> Apply(IReadOnlyList<CellRange> merges) =>
        Inserted ? RangeTransform.InsertMerges(merges, Axis, Index, Count) : RangeTransform.RemoveMerges(merges, Axis, Index, Count);
}

internal sealed class LineBlock(int index, int count)
{
    private readonly List<(int Start, int Count)> runs = [(index, count)];

    public int Index => runs[0].Start;

    public IReadOnlyList<(int Start, int Count)> Runs => runs;

    public ISizedLine? Above { get; set; }

    public void MoveTo(int start, int length)
    {
        runs.Clear();
        runs.Add((start, length));
    }

    public bool FollowPresent(LineChange change, IReadOnlyList<ISizedLine> lines, bool redoing, List<LineChange> without)
    {
        if (!change.Inserted)
        {
            Remove(change, without);
            return true;
        }

        if ((change.Lines is { } returning) && returning.Any(lines.Contains))
        {
            for (var i = 0; i < returning.Count; i++)
            {
                var single = new LineChange(change.Axis, true, change.Index + i, 1, null, [returning[i]]);
                if (lines.Contains(returning[i]))
                {
                    MakeRoom(single.Index, 1);
                    runs.Insert(runs.Count(x => x.Start < single.Index), (single.Index, 1));
                }
                else
                {
                    FollowPresent(single, lines, redoing, without);
                }
            }

            return true;
        }

        var target = change.Index - CountBefore(change.Index);
        int? source = null;
        var taken = false;
        if (change.Source is { } from)
        {
            var line = from < change.Index ? from : from - change.Count;
            taken = CountBefore(line + 1) > CountBefore(line);
            source = taken ? null : AfterInsertion(line - CountBefore(line), target, change.Count);
        }

        without.Add(change with { Index = target, Source = source, First = change.First || (redoing && runs.TrueForAll(x => x.Start >= change.Index)) });
        MakeRoom(change.Index, change.Count);
        return !taken;
    }

    public void FollowAbsent(LineChange change, List<LineChange> with)
    {
        var (place, length) = runs[0];
        if (change.Inserted)
        {
            var upper = (change.Index == place) && !change.First && (Above is { } line) ? CountThrough(change.Lines, line) : 0;
            if ((upper == 0) || (upper == change.Count))
            {
                InsertAbsent(change, (upper > 0) || (change.Index < place) || (change.First && (change.Index == place)), with);
                return;
            }

            var rest = change.Count - upper;
            var source = change.Source >= change.Index + change.Count ? change.Source - rest : change.Source;
            InsertAbsent(change with { Count = upper, Source = source, Lines = [.. change.Lines!.Take(upper)] }, true, with);
            InsertAbsent(change with { Index = change.Index + upper, Count = rest, Lines = [.. change.Lines!.Skip(upper)] }, false, with);
            return;
        }

        var end = change.Index + change.Count;
        var split = Math.Clamp(place, change.Index, end);
        if (split < end)
        {
            with.Add(change with { Index = split + length, Count = end - split });
        }

        if (split > change.Index)
        {
            with.Add(change with { Count = split - change.Index });
            MoveTo(place - (split - change.Index), length);
        }
    }

    private void InsertAbsent(LineChange change, bool above, List<LineChange> with)
    {
        var (place, length) = runs[0];
        var target = above ? change.Index : change.Index + length;
        int? source = null;
        if (change.Source is { } from)
        {
            var line = from < change.Index ? from : from - change.Count;
            source = AfterInsertion(line >= place ? line + length : line, target, change.Count);
        }

        with.Add(change with { Index = target, Source = source });
        MoveTo(above ? place + change.Count : place, length);
    }

    private static int CountThrough(IReadOnlyList<ISizedLine>? lines, ISizedLine line)
    {
        for (var i = 0; i < lines?.Count; i++)
        {
            if (lines[i] == line)
            {
                return i + 1;
            }
        }

        return 0;
    }

    private static int AfterInsertion(int line, int index, int count) => line < index ? line : line + count;

    private int CountBefore(int index)
    {
        var total = 0;
        foreach (var (start, length) in runs)
        {
            total += Math.Clamp(index - start, 0, length);
        }

        return total;
    }

    private void MakeRoom(int index, int count)
    {
        for (var i = runs.Count - 1; i >= 0; i--)
        {
            var (start, length) = runs[i];
            if (start >= index)
            {
                runs[i] = (start + count, length);
            }
            else if (start + length > index)
            {
                runs[i] = (start, index - start);
                runs.Insert(i + 1, (index + count, start + length - index));
            }
        }
    }

    private void Remove(LineChange change, List<LineChange> without)
    {
        var end = change.Index + change.Count;
        var before = CountBefore(change.Index);
        var own = CountBefore(end) - before;
        if (own < change.Count)
        {
            without.Add(change with { Index = change.Index - before, Count = change.Count - own });
        }

        for (var i = runs.Count - 1; i >= 0; i--)
        {
            var (start, length) = runs[i];
            var kept = Math.Clamp(change.Index - start, 0, length) + Math.Clamp(start + length - end, 0, length);
            if (kept == 0)
            {
                runs.RemoveAt(i);
            }
            else
            {
                runs[i] = (start < change.Index ? start : Math.Max(change.Index, start - change.Count), kept);
            }
        }
    }
}
