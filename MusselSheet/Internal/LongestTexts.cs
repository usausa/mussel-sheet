namespace MusselSheet.Internal;

internal sealed class LongestTexts
{
    private const int Limit = 20;

    private readonly PriorityQueue<MeasureCell, int> cells = new();

    private readonly HashSet<string> texts = new(StringComparer.Ordinal);

    public IEnumerable<MeasureCell> Cells => cells.UnorderedItems.Select(static x => x.Element);

    public void Add(MeasureCell cell)
    {
        cells.TryPeek(out _, out var shortest);
        var full = cells.Count == Limit;
        if (full && (cell.Text.Length * 2 <= shortest))
        {
            return;
        }

        var length = cell.Settings.WrapText ? LongestLine(cell.Text) : CellInput.CountBytes(cell.Text);
        if ((full && (length <= shortest)) || !texts.Add(cell.Text))
        {
            return;
        }

        cells.Enqueue(cell, length);
        if (full)
        {
            texts.Remove(cells.Dequeue().Text);
        }
    }

    private static int LongestLine(string text)
    {
        var longest = 0;
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            longest = Math.Max(longest, CellInput.CountBytes(line));
        }

        return longest;
    }
}
