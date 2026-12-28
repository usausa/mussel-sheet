namespace MusselSheet.Internal;

internal static class ComputationOrder
{
    public static List<SheetComputation> Sort(IReadOnlyList<SheetComputation> computations)
    {
        var order = new List<SheetComputation>(computations.Count);
        var targets = computations.Select(static x => x.CurrentRange()).ToArray();
        var numbers = new int[targets.Length];
        var lowest = new int[targets.Length];
        var open = new List<int>();
        var path = new Stack<(int Index, int Next)>();
        var visits = 0;
        for (var i = 0; i < targets.Length; i++)
        {
            if (numbers[i] == 0)
            {
                Visit(i);
            }

            while (path.TryPop(out var at))
            {
                var (current, next) = at;
                while ((next < targets.Length) && !IsUnvisited(current, next))
                {
                    next++;
                }

                if (next < targets.Length)
                {
                    path.Push((current, next));
                    Visit(next);
                }
                else if (lowest[current] == numbers[current])
                {
                    Close(open.LastIndexOf(current));
                }
            }
        }

        return order;

        void Visit(int index)
        {
            visits++;
            numbers[index] = visits;
            lowest[index] = visits;
            open.Add(index);
            path.Push((index, 0));
        }

        bool IsUnvisited(int current, int next)
        {
            if ((lowest[next] >= lowest[current]) || (targets[next] is not { } target) || !computations[current].Reads(target, targets[current]))
            {
                return false;
            }

            if (numbers[next] == 0)
            {
                return true;
            }

            lowest[current] = lowest[next];
            return false;
        }

        void Close(int start)
        {
            open.Sort(start, open.Count - start, null);
            for (var i = start; i < open.Count; i++)
            {
                lowest[open[i]] = Int32.MaxValue;
                order.Add(computations[open[i]]);
            }

            open.RemoveRange(start, open.Count - start);
        }
    }
}
