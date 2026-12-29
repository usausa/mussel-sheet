namespace MusselSheet.Internal;

internal sealed class AxisLayout
{
    private int[] offsets = [0];

    public int Count => offsets.Length - 1;

    public int Total => offsets[^1];

    public bool HasEmpty { get; private set; }

    public void Reset(int count, Func<int, int> sizeOf)
    {
        var values = new int[count + 1];
        var empty = false;
        for (var i = 0; i < count; i++)
        {
            var size = sizeOf(i);
            values[i + 1] = values[i] + size;
            empty |= size == 0;
        }

        (offsets, HasEmpty) = (values, empty);
    }

    public int Start(int index) => offsets[index];

    public int End(int index) => offsets[index + 1];

    public bool IsEmpty(int index) => offsets[index] == offsets[index + 1];

    public int LastEmptyAfter(int index)
    {
        while ((index + 1 < Count) && IsEmpty(index + 1))
        {
            index++;
        }

        return index;
    }

    public int IndexAt(int position)
    {
        var low = 0;
        var high = Math.Max(Count - 1, 0);
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (offsets[mid] <= position)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return low;
    }

    // Returns (0, -1) when there are no items
    public (int First, int Last) GetRange(int start, int length, int overscan)
    {
        if (Count == 0)
        {
            return (0, -1);
        }

        var first = IndexAt(start);
        var last = IndexAt(start + Math.Max(length, 1) - 1);
        return HasEmpty
            ? (Outward(first, overscan, -1), Outward(last, overscan, 1))
            : (Math.Max(0, first - overscan), Math.Min(Count - 1, last + overscan));
    }

    private int Outward(int index, int count, int step)
    {
        while ((count > 0) && (index + step >= 0) && (index + step < Count))
        {
            index += step;
            count -= IsEmpty(index) ? 0 : 1;
        }

        return index;
    }
}
