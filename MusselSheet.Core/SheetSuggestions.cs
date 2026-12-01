namespace MusselSheet;

using MusselSheet.Internal;

public static class SheetSuggestions
{
    public static Task<IReadOnlyList<string>> Column(CellSuggestionContext context)
    {
        var sheet = context.Sheet;
        var (current, column) = (context.Address.Row, context.Address.Column);
        var provider = sheet.GetSettings(current, column).SuggestionProvider;
        var key = CellInput.MatchKey(context.Text);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var head = new List<string>();
        var rest = new List<string>();
        for (var row = 0; row < sheet.RowCount; row++)
        {
            if ((row == current) || ((sheet.GetValue(row, column) is null) && (sheet.GetInputText(row, column) is null)) || !Equals(sheet.GetSettings(row, column).SuggestionProvider, provider))
            {
                continue;
            }

            var text = sheet.GetEditText(row, column);
            var label = CellInput.MatchKey(text);
            if ((label.Length == 0) || !seen.Add(label))
            {
                continue;
            }

            if (label.StartsWith(key, StringComparison.Ordinal))
            {
                head.Add(text);
            }
            else if (label.Contains(key, StringComparison.Ordinal))
            {
                rest.Add(text);
            }
        }

        var comparer = StringComparer.Create(sheet.Culture, false);
        head.Sort(comparer);
        rest.Sort(comparer);
        return Task.FromResult<IReadOnlyList<string>>([.. head, .. rest]);
    }
}
