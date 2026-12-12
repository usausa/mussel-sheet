namespace MusselSheet.Internal;

using System.Text.RegularExpressions;

internal sealed class TimeRules
{
    private readonly Regex[] forms;

    public TimeRules(IEnumerable<string> forms, NameRules names, string separator)
    {
        Patterns = [.. forms.Select(x => Pattern(x, names, separator)).OfType<string>()];
        this.forms = [.. Patterns.Select(static x => new Regex(x, RegexOptions.CultureInvariant, CellInput.PatternTimeout))];
    }

    public static TimeRules None { get; } = new([], NameRules.None, string.Empty);

    public IReadOnlyList<string> Patterns { get; }

    public bool? TryRead(string text, out TimeOnly time)
    {
        time = default;
        foreach (var form in forms)
        {
            var match = form.Match(text);
            if (!match.Success)
            {
                continue;
            }

            var hour = Number(match.Groups["hour"]);
            var (minute, second) = (Number(match.Groups["minute"]), Number(match.Groups["second"]));
            var pm = match.Groups["pm"].Success;
            if (pm || match.Groups["am"].Success)
            {
                if (hour > 12)
                {
                    return false;
                }

                hour = (hour % 12) + (pm ? 12 : 0);
            }

            if ((hour > 23) || (minute > 59) || (second > 59))
            {
                return false;
            }

            time = new TimeOnly(hour, minute, second);
            return true;
        }

        return null;
    }

    private static int Number(Group group) => group.Success ? FormSyntax.Number(group.ValueSpan) : 0;

    private static string? Pattern(string form, NameRules names, string separator)
    {
        var fields = new HashSet<char>();
        var twelve = false;
        var colon = separator is "" or ":" ? ":" : $"(?::|{FormSyntax.Literal(separator)})";
        var pattern = FormSyntax.Compile(form, Part);
        return fields.Contains('H') && (twelve == fields.Contains('t')) && (!fields.Contains('s') || fields.Contains('m')) ? pattern : null;

        string? Part(char symbol, int count)
        {
            if ((symbol is 'H' or 'h' or 'm' or 's' or 't') && ((count > 2) || !fields.Add(symbol == 'h' ? 'H' : symbol)))
            {
                return null;
            }

            twelve |= symbol == 'h';
            return symbol switch
            {
                'H' or 'h' => "(?<hour>[0-9]{1,2})",
                'm' => "(?<minute>[0-9]{1,2})",
                's' => "(?<second>[0-9]{1,2})",
                't' => (names.Am.Length > 0) && (names.Pm.Length > 0) ? $"(?:(?<am>{names.Am})|(?<pm>{names.Pm}))" : null,
                ':' => String.Concat(Enumerable.Repeat(colon, count)),
                ' ' => " *",
                _ => FormSyntax.Literal(new string(symbol, count))
            };
        }
    }
}
