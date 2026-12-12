namespace MusselSheet.Internal;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

// Keep readForms and formatDate in MusselSheet.js in step: the browser runs the same compiled forms
internal sealed class DateRules
{
    private static readonly string[] MonthGroups = ["month1", "month2", "month3", "month4", "month5", "month6", "month7", "month8", "month9", "month10", "month11", "month12"];

    private readonly Regex[] forms;

    private readonly string? monthNames;

    public DateRules(IEnumerable<SheetEra> eras, SheetEraFirstYear? firstYear, IEnumerable<string> forms, NameRules names)
    {
        Eras = [.. eras];
        FirstYear = firstYear;
        monthNames = MonthNames(names.Months);
        Patterns = [.. forms.Select(Pattern).OfType<string>()];
        this.forms = [.. Patterns.Select(static x => new Regex(x, RegexOptions.CultureInvariant, CellInput.PatternTimeout))];
    }

    public static DateRules None { get; } = new([], null, [], NameRules.None);

    public IReadOnlyList<SheetEra> Eras { get; }

    public SheetEraFirstYear? FirstYear { get; }

    public IReadOnlyList<string> Patterns { get; }

    public static bool IsEraFormat(string format)
    {
        var quote = '\0';
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
            }
            else if (c is '\'' or '"')
            {
                quote = c;
            }
            else if (c == '\\')
            {
                i++;
            }
            else if (c is 'g' or 'e')
            {
                return true;
            }
        }

        return false;
    }

    // g, gg, ggg: era initial, short name, name; e, ee: era year (e before the unit writes year 1 as the first-year text)
    public string Format(DateOnly date, string format, CultureInfo culture, string? beforeEras = null)
    {
        var era = EraOf(date);
        if (era is null)
        {
            return date.ToString(beforeEras ?? culture.DateTimeFormat.ShortDatePattern, culture);
        }

        var names = culture.DateTimeFormat;
        var eraYear = date.Year - era.Start.Year + era.FirstYear;
        var builder = new StringBuilder();
        var i = 0;
        while (i < format.Length)
        {
            var c = format[i];
            if (c is '\'' or '"')
            {
#if NET11_0_OR_GREATER
                var end = format.IndexOf(c, i + 1, StringComparison.Ordinal);
#else
                var end = format.IndexOf(c, i + 1);
#endif
                end = end < 0 ? format.Length : end;
                builder.Append(format, i + 1, end - i - 1);
                i = end + 1;
                continue;
            }

            if (c == '\\')
            {
                if (i + 1 < format.Length)
                {
                    builder.Append(format[i + 1]);
                }

                i += 2;
                continue;
            }

            var count = 1;
            while ((i + count < format.Length) && (format[i + count] == c))
            {
                count++;
            }

            builder.Append(c switch
            {
                'g' => count >= 3 ? era.Name : count == 2 ? era.ShortName : era.Initial,
                'e' when (count == 1) && (eraYear == era.FirstYear) && (FirstYear is { } first) && format.AsSpan(i + count).StartsWith(first.Unit, StringComparison.Ordinal) => first.Text,
                'e' => eraYear.ToString(count >= 2 ? "00" : "0", CultureInfo.InvariantCulture),
                'y' => count >= 3 ? date.Year.ToString("0000", CultureInfo.InvariantCulture) : (date.Year % 100).ToString("00", CultureInfo.InvariantCulture),
                'M' when count >= 3 => MonthName(names, date.Month, count == 3, IsGenitive(format, i, count)),
                'M' => date.Month.ToString(count == 2 ? "00" : "0", CultureInfo.InvariantCulture),
                'd' => count >= 4 ? names.GetDayName(date.DayOfWeek) : count == 3 ? names.GetAbbreviatedDayName(date.DayOfWeek) : date.Day.ToString(count == 2 ? "00" : "0", CultureInfo.InvariantCulture),
                _ => new string(c, count)
            });
            i += count;
        }

        return builder.ToString();
    }

    // null: no form matched; false: a form matched but no such date (an era year may run past the era's end)
    public bool? TryRead(string text, DateOnly today, out DateOnly date) => TryRead(text, today, out date, out _);

    public bool? TryRead(string text, DateOnly today, out DateOnly date, out bool omitsYear)
    {
        date = default;
        omitsYear = false;
        if (Match(text) is not { } match)
        {
            return null;
        }

        omitsYear = !match.Groups["year"].Success && !match.Groups["eraYear"].Success;

        SheetEra? era = null;
        int year;
        if (match.Groups["eraYear"] is { Success: true } eraYearGroup)
        {
            era = FindEra(match);
            var eraYear = eraYearGroup.ValueSpan.SequenceEqual(FirstYear?.Text) ? era.FirstYear : FormSyntax.Number(eraYearGroup.ValueSpan);
            if (eraYear < era.FirstYear)
            {
                return false;
            }

            year = era.Start.Year + eraYear - era.FirstYear;
        }
        else
        {
            var yearGroup = match.Groups["year"];
            year = !yearGroup.Success ? today.Year : yearGroup.Length == 2 ? CellInput.FullYear(FormSyntax.Number(yearGroup.ValueSpan)) : FormSyntax.Number(yearGroup.ValueSpan);
        }

        var month = match.Groups["month"] is { Success: true } monthGroup ? FormSyntax.Number(monthGroup.ValueSpan) : MonthOf(match);
        return CellInput.TryCreateDate(year, month, FormSyntax.Number(match.Groups["day"].ValueSpan), out date) && ((era is null) || (date >= era.Start));
    }

    private static string? MonthNames(IEnumerable<string> months)
    {
        var groups = String.Join('|', months.Select(static (x, i) => x.Length == 0 ? string.Empty : $"(?<{MonthGroups[i]}>{x})").Where(static x => x.Length > 0));
        return groups.Length == 0 ? null : $"(?:{groups})";
    }

    private static int MonthOf(Match match)
    {
        for (var i = 0; i < MonthGroups.Length; i++)
        {
            if (match.Groups[MonthGroups[i]].Success)
            {
                return i + 1;
            }
        }

        return 0;
    }

    private static string MonthName(DateTimeFormatInfo names, int month, bool abbreviated, bool genitive) => (abbreviated, genitive) switch
    {
        (true, false) => names.GetAbbreviatedMonthName(month),
        (false, false) => names.GetMonthName(month),
        (true, true) => names.AbbreviatedMonthGenitiveNames[month - 1],
        _ => names.MonthGenitiveNames[month - 1]
    };

    private static bool IsGenitive(string format, int index, int count)
    {
        var before = format.AsSpan(0, index);
        var last = before.LastIndexOf('d');
        if ((last >= 0) && (last - before[..last].LastIndexOfAnyExcept('d') <= 2))
        {
            return true;
        }

        var after = format.AsSpan(index + count);
        var first = after.IndexOf('d');
        if (first < 0)
        {
            return false;
        }

        var run = after[first..].IndexOfAnyExcept('d');
        return (run < 0 ? after.Length - first : run) <= 2;
    }

    private Match? Match(string text)
    {
        foreach (var form in forms)
        {
            var match = form.Match(text);
            if (match.Success)
            {
                return match;
            }
        }

        return null;
    }

    private SheetEra? EraOf(DateOnly date)
    {
        SheetEra? found = null;
        foreach (var era in Eras)
        {
            if ((era.Start <= date) && ((found is null) || (era.Start > found.Start)))
            {
                found = era;
            }
        }

        return found;
    }

    private SheetEra FindEra(Match match)
    {
        var (name, shortName, initial) = (match.Groups["era"], match.Groups["short"], match.Groups["initial"]);
        foreach (var era in Eras)
        {
            if ((name.Success && name.ValueSpan.SequenceEqual(era.Name)) ||
                (shortName.Success && shortName.ValueSpan.SequenceEqual(era.ShortName)) ||
                (initial.Success && initial.ValueSpan.Equals(era.Initial, StringComparison.OrdinalIgnoreCase)))
            {
                return era;
            }
        }

        return Eras[^1];
    }

    // The display format's symbols, with '/' for any of / . - and optional spaces; null when the form cannot be read
    private string? Pattern(string form)
    {
        var fields = new HashSet<char>();
        var pattern = FormSyntax.Compile(form, (c, count) => (c is 'g' or 'e' or 'y' or 'M' or 'd') && !fields.Add(c) ? null : Part(c, count));
        var hasDate = fields.Contains('M') && fields.Contains('d');
        var hasYears = !fields.Contains('y') || !fields.Contains('e');
        var hasEraYear = !fields.Contains('g') || fields.Contains('e');
        return hasDate && hasYears && hasEraYear ? pattern : null;
    }

    private string? Part(char symbol, int count)
    {
        switch (symbol)
        {
            case 'g':
                var eras = count >= 3
                    ? FormSyntax.Alternatives(Eras.Select(static x => x.Name))
                    : count == 2
                        ? FormSyntax.Alternatives(Eras.Select(static x => x.ShortName))
                        : String.Join('|', Eras.Where(static x => x.Initial.Length > 0).Select(static x => FormSyntax.EitherCase(x.Initial)));
                return eras.Length == 0 ? null : $"(?<{(count >= 3 ? "era" : count == 2 ? "short" : "initial")}>{eras})";
            case 'e':
                var firstYear = FirstYear is { } first ? $"{FormSyntax.Literal(first.Text)}|" : string.Empty;
                return Eras.Count == 0 ? null : $"(?<eraYear>{firstYear}[0-9]{{1,{Math.Max(count, 2)}}})";
            case 'y':
                return count == 2 ? "(?<year>[0-9]{2})" : "(?<year>[0-9]{4})";
            case 'M':
                return count >= 3 ? monthNames : "(?<month>[0-9]{1,2})";
            case 'd':
                return count >= 3 ? null : "(?<day>[0-9]{1,2})";
            case '/':
                return String.Concat(Enumerable.Repeat("[/.-]", count));
            case ' ':
                return " *";
            default:
                return FormSyntax.Literal(new string(symbol, count));
        }
    }
}
