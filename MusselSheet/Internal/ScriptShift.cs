namespace MusselSheet.Internal;

internal sealed record ScriptShift(string Axis, int Index, int Count)
{
    private bool IsRow => Axis == "row";

    public static bool Follow(ScriptShift[] shifts, ref int row, ref int column)
    {
        var (bottom, right) = (row, column);
        return Follow(shifts, ref row, ref column, ref bottom, ref right);
    }

    public static bool Follow(ScriptShift[] shifts, ref int top, ref int left, ref int bottom, ref int right)
    {
        foreach (var shift in shifts)
        {
            if (!(shift.IsRow ? shift.Move(ref top, ref bottom) : shift.Move(ref left, ref right)))
            {
                return false;
            }
        }

        return true;
    }

    public static bool Follow(ScriptShift[] shifts, ref int top, ref int left, ref int bottom, ref int right, ref int row, ref int column)
    {
        foreach (var shift in shifts)
        {
            (row, column) = shift.IsRow ? (shift.Place(row), column) : (row, shift.Place(column));
        }

        if (!Follow(shifts, ref top, ref left, ref bottom, ref right))
        {
            return false;
        }

        (row, column) = (Math.Clamp(row, top, bottom), Math.Clamp(column, left, right));
        return true;
    }

    public static bool Follow(ScriptShift[] shifts, string axis, ref int first, ref int last)
    {
        foreach (var shift in shifts.Where(x => x.Axis == axis))
        {
            if (!shift.Move(ref first, ref last))
            {
                return false;
            }
        }

        return true;
    }

    public static bool Follow(ScriptShift[] shifts, string axis, ref int first, ref int last, ref int index)
    {
        foreach (var shift in shifts.Where(x => x.Axis == axis))
        {
            index = shift.Place(index);
        }

        if (!Follow(shifts, axis, ref first, ref last))
        {
            return false;
        }

        index = Math.Clamp(index, first, last);
        return true;
    }

    private bool Move(ref int first, ref int last)
    {
        if (Count > 0)
        {
            first += first >= Index ? Count : 0;
            last += last >= Index ? Count : 0;
        }
        else
        {
            first = first < Index ? first : Math.Max(Index, first + Count);
            last = last < Index ? last : Math.Max(Index - 1, last + Count);
        }

        return first <= last;
    }

    private int Place(int value) =>
        value < Index ? value : (Count > 0) || (value >= Index - Count) ? value + Count : Index;
}
