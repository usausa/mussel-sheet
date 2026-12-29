namespace MusselSheet.Internal;

using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

// Must stay in step with normalizeText and checkInput in MusselSheet.js: change both together
internal static partial class CellInput
{
    private const string ScriptDot = "[^\\n\\r\\u2028\\u2029]";

    // What the width step changes or drops: full-width ASCII, U+3000, U+2212, bidi marks and other scripts' digits
    private static readonly SearchValues<char> WidthCharacters = SearchValues.Create(
        String.Concat(Enumerable.Range(0xFF01, 0xFF5E - 0xFF01 + 1).Select(static x => (char)x)) + "\u3000\u2212\u200E\u200F\u061C" +
        String.Concat(Enumerable.Range(0x80, 0xFF01 - 0x80).Select(static x => (char)x).Where(Char.IsDigit)));

    internal static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(200);

    private static readonly ConcurrentDictionary<(string Decimal, string Group), Regex> NumberPatterns = new();

    private static readonly ConcurrentDictionary<string, Regex?> Patterns = new(StringComparer.Ordinal);

    // JavaScript's whitespace and .NET's together, so both sides trim the same
    private static readonly char[] TrimCharacters =
    [
        '\t', '\n', '\v', '\f', '\r', ' ', '\u0085', '\u00A0', '\u1680', '\u2000', '\u2001', '\u2002', '\u2003', '\u2004', '\u2005',
        '\u2006', '\u2007', '\u2008', '\u2009', '\u200A', '\u2028', '\u2029', '\u202F', '\u205F', '\u3000', '\uFEFF'
    ];

    private static readonly string ScriptSpaces = String.Concat(TrimCharacters.Where(static x => x != (char)0x85));

    // Line breaks, then width per kind, then the mask; text that does not fit the mask is left for validation
    public static string Normalize(string text, ResolvedCellSettings settings, ReadingRules reading)
    {
        text = NormalizeLines(text, settings.WrapText);
        var mask = ActiveMask(settings);
        var normalized = mask is null ? Normalize(text, settings.Kind, reading) : NormalizeWidth(text, reading);
        return (mask is not null) && (FormatMask(normalized, mask) is { } formatted) ? formatted : normalized;
    }

    public static string NormalizeLines(string text, bool multiline)
    {
        if (!text.AsSpan().ContainsAny('\r', '\n'))
        {
            return text;
        }

        return multiline ? LineBreak().Replace(text, "\n") : LineBreak().Replace(text, string.Empty);
    }

    // The width step every language shares, then the language's own readings
    public static string Normalize(string text, CellKind kind, ReadingRules reading) => kind switch
    {
        CellKind.List => text.Trim(TrimCharacters),
        CellKind.Date => reading.DateReadings?.Convert(NormalizeWidth(text, reading)) ?? NormalizeWidth(text, reading),
        CellKind.Number or CellKind.Time or CellKind.Checkbox => NormalizeWidth(text, reading),
        _ => text
    };

    public static string? ActiveMask(ResolvedCellSettings settings) =>
        (settings.Kind is CellKind.Text or CellKind.Mask) && !String.IsNullOrEmpty(settings.Mask) ? settings.Mask : null;

    // Separators in the mask may be left out of the input or typed as another separator character
    public static string? FormatMask(string text, string mask)
    {
        var builder = new StringBuilder(mask.Length);
        var i = 0;
        for (var m = 0; m < mask.Length; m++)
        {
            var token = mask[m];
            var escaped = (token == '\\') && (m + 1 < mask.Length);
            if (escaped)
            {
                token = mask[++m];
            }

            if (!escaped && (token is '9' or 'A' or 'X'))
            {
                if ((i >= text.Length) || !FitsMask(token, text[i]))
                {
                    return null;
                }

                builder.Append(text[i++]);
                continue;
            }

            if ((i < text.Length) && ((text[i] == token) || (!Char.IsAsciiLetterOrDigit(token) && IsSeparator(text[i]))))
            {
                i++;
            }

            builder.Append(token);
        }

        return i == text.Length ? builder.ToString() : null;
    }

    public static string MaskDisplay(string mask)
    {
        var builder = new StringBuilder(mask.Length);
        for (var m = 0; m < mask.Length; m++)
        {
            if ((mask[m] == '\\') && (m + 1 < mask.Length))
            {
                m++;
            }

            builder.Append(mask[m]);
        }

        return builder.ToString();
    }

    public static bool IsAllowed(string text, SheetCharacterSet set)
    {
        if (set == SheetCharacters.None)
        {
            return true;
        }

        foreach (var rune in text.EnumerateRunes())
        {
            if (!set.Contains(rune.Value))
            {
                return false;
            }
        }

        return true;
    }

    public static string CharacterMessage(SheetCharacterSet set, SheetTexts texts) =>
        texts.CharacterSets.GetValueOrDefault(set.Name) ?? set.Message ?? texts.Characters;

    // A corrected string value is validated by the corrected text, not the typed one
    public static string? Check(string text, ResolvedCellSettings settings, InputContext context, out object? value, out bool converted, Func<object?, object?>? correct = null) =>
        Check(text, settings, context, out value, out converted, out _, correct);

    public static string? Check(string text, ResolvedCellSettings settings, InputContext context, out object? value, out bool converted, out bool omitsYear, Func<object?, object?>? correct = null, string? item = null)
    {
        converted = TryConvert(text, settings, context, out value, out var error, out omitsYear, item);
        if (converted && (correct is not null))
        {
            var corrected = correct(value);
            if (!Equals(corrected, value))
            {
                text = corrected as string ?? text;
            }

            value = corrected;
        }

        error ??= Validate(value, text, settings, context);
        return error is null ? null : settings.ErrorMessage ?? error;
    }

    public static bool TryConvert(string text, ResolvedCellSettings settings, InputContext context, out object? value, out string? error) =>
        TryConvert(text, settings, context, out value, out error, out _);

    public static bool TryConvert(string text, ResolvedCellSettings settings, InputContext context, out object? value, out string? error, out bool omitsYear, string? item = null)
    {
        value = null;
        error = null;
        omitsYear = false;
        if (text.Length == 0)
        {
            return true;
        }

        switch (settings.Kind)
        {
            case CellKind.Number when TryParseNumber(text, context.Reading, out var number):
                value = number;
                return true;
            case CellKind.Number:
                error = context.Texts.Number;
                return false;
            case CellKind.Date when TryParseDate(text, context, out var date, out omitsYear):
                value = date;
                return true;
            case CellKind.Date:
                error = context.DateMessage;
                return false;
            case CellKind.Time when TryParseTime(text, context.Reading, out var time):
                value = time;
                return true;
            case CellKind.Time:
                error = context.Texts.Time;
                return false;
            case CellKind.Checkbox when Boolean.TryParse(text, out var flag):
                value = flag;
                return true;
            case CellKind.Checkbox:
                error = context.Texts.Check;
                return false;
            case CellKind.List:
                return TryMatchItem(text, item, settings.Items, context.Texts, out value, out error);
            case CellKind.AutoComplete:
                value = FindItem(text, item, settings.Items) ?? text;
                return true;
            default:
                value = text;
                return true;
        }
    }

    public static string? Validate(object? value, string text, ResolvedCellSettings settings, InputContext context)
    {
        var texts = context.Texts;
        if (value is null or "")
        {
            return settings.Required ? texts.Required : null;
        }

        return CheckRange(value, settings, context) ?? CheckLength(value, text, settings, texts) ?? CheckCharacters(value, settings, texts) ??
            CheckPattern(text, settings.Kind == CellKind.Checkbox ? null : settings.Pattern, texts);
    }

    public static string? FormatBound(CellBound? bound, ResolvedCellSettings settings, CultureInfo culture, string dateFormat, DateRules dates) =>
        (bound is { } value) && !IsOtherType(value, settings.Kind) ? FormatLimit(value, settings, culture, dateFormat, dates) : null;

    private static string? FormatLimit(CellBound value, ResolvedCellSettings settings, CultureInfo culture, string dateFormat, DateRules dates)
    {
        if (value.Number is { } number)
        {
            return CellText.Format(number, settings.Kind == CellKind.Number ? settings.Format ?? "G" : "G", culture);
        }

        if (value.Date is { } date)
        {
            return CellText.FormatDate(date, settings.Kind == CellKind.Date ? settings.Format ?? dateFormat : dateFormat, culture, dates);
        }

        return value.Time is { } time ? CellText.Format(time, settings.Kind == CellKind.Time ? settings.Format ?? "HH:mm" : "HH:mm", culture) : null;
    }

    public static string? ScriptPattern(string? pattern) => String.IsNullOrEmpty(pattern) || (PatternOf(pattern) is null) ? null : pattern;

    private static Regex? PatternOf(string pattern) =>
        Patterns.GetOrAdd(pattern, static key =>
        {
            if (HasCategory(key) || (AsScriptReads(key) is not { } translated))
            {
                return null;
            }

            try
            {
                return new Regex($"^(?:{translated})$(?![\\s\\S])", RegexOptions.ECMAScript, PatternTimeout);
            }
            catch (ArgumentException)
            {
                return null;
            }
        });

    // The pattern as the browser reads it, or null when .NET reads it another way: \S in a class, \A, \z, \Z, \G, \e, [], class subtraction and (? groups other than (?:, (?=, (?! and (?<
    private static string? AsScriptReads(string pattern)
    {
        var builder = new StringBuilder(pattern.Length);
        var inClass = false;
        for (var i = 0; i < pattern.Length; i++)
        {
            var ch = pattern[i];
            var rest = pattern.AsSpan(i + 1);
            if ((ch == '\\') && !rest.IsEmpty)
            {
                var next = pattern[++i];
                switch (next)
                {
                    case 's':
                        builder.Append(inClass ? ScriptSpaces : $"[{ScriptSpaces}]");
                        break;
                    case 'S' when !inClass:
                        builder.Append("[^").Append(ScriptSpaces).Append(']');
                        break;
                    case 'S' or 'A' or 'z' or 'Z' or 'G' or 'e':
                        return null;
                    default:
                        builder.Append(ch).Append(next);
                        break;
                }

                continue;
            }

            if (inClass)
            {
                if ((ch == '-') && rest.StartsWith('['))
                {
                    return null;
                }

                inClass = ch != ']';
            }
            else if (ch == '.')
            {
                builder.Append(ScriptDot);
                continue;
            }
            else if (ch == '[')
            {
                if (rest.StartsWith(']') || rest.StartsWith("^]"))
                {
                    return null;
                }

                inClass = true;
            }
            else if ((ch == '(') && rest.StartsWith('?') && ((rest.Length < 2) || (rest[1] is not (':' or '=' or '!' or '<'))))
            {
                return null;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    private static bool HasCategory(string pattern)
    {
        for (var i = 0; i + 1 < pattern.Length; i++)
        {
            if (pattern[i] != '\\')
            {
                continue;
            }

            if (pattern[i + 1] is 'p' or 'P')
            {
                return true;
            }

            i++;
        }

        return false;
    }

    public static int CountCharacters(string text)
    {
        var count = 0;
        foreach (var unused in text.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    public static int CountBytes(ReadOnlySpan<char> text)
    {
        if (Ascii.IsValid(text))
        {
            return text.Length;
        }

        var count = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            count += SheetCharacters.Halfwidth.Contains(rune.Value) ? 1 : 2;
        }

        return count;
    }

    [GeneratedRegex("^([0-9]{4})[/.-]([0-9]{1,2})[/.-]([0-9]{1,2})$")]
    private static partial Regex YearFirstDateText();

    [GeneratedRegex("^([0-9]{2})[/.-]([0-9]{1,2})[/.-]([0-9]{1,2})$")]
    private static partial Regex ShortYearFirstDateText();

    [GeneratedRegex("^([0-9]{1,2})[/.-]([0-9]{1,2})[/.-]([0-9]{2}|[0-9]{4})$")]
    private static partial Regex YearLastDateText();

    [GeneratedRegex("^([0-9]{1,2})[/.-]([0-9]{1,2})$")]
    private static partial Regex YearlessDateText();

    [GeneratedRegex("^(?:[0-9]{4}|[0-9]{6}|[0-9]{8})$")]
    private static partial Regex DigitsDateText();

    [GeneratedRegex("^([0-9]{1,2}):([0-9]{1,2})(?::([0-9]{1,2}))?$")]
    private static partial Regex TimeText();

    [GeneratedRegex("\r\n|\n|\r")]
    private static partial Regex LineBreak();

    // Same as parseNumber in MusselSheet.js; a plain space also counts where the group separator is a space
    private static bool TryParseNumber(string text, ReadingRules reading, out decimal number)
    {
        number = 0;
        if (!text.AsSpan().ContainsAnyInRange('0', '9') || !NumberPattern(reading).IsMatch(text))
        {
            return false;
        }

        var plain = text;
        if (IsBlankSeparator(reading.GroupSeparator))
        {
            plain = text.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("\u00A0", string.Empty, StringComparison.Ordinal).Replace("\u202F", string.Empty, StringComparison.Ordinal);
        }
        else if (reading.GroupSeparator.Length > 0)
        {
            plain = text.Replace(reading.GroupSeparator, string.Empty, StringComparison.Ordinal);
        }

        plain = plain.Replace(reading.DecimalSeparator, ".", StringComparison.Ordinal);
        return Decimal.TryParse(plain, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number);
    }

    private static Regex NumberPattern(ReadingRules reading) =>
        NumberPatterns.GetOrAdd((reading.DecimalSeparator, reading.GroupSeparator), static key =>
        {
            var group = IsBlankSeparator(key.Group) ? "|[ \u00A0\u202F]" : key.Group.Length > 0 ? $"|{Regex.Escape(key.Group)}" : string.Empty;
            return new Regex($"^[+-]?(?:[0-9](?:[0-9]{group})*)?(?:{Regex.Escape(key.Decimal)}[0-9]+)?$", RegexOptions.CultureInvariant, PatternTimeout);
        });

    private static bool IsBlankSeparator(string separator) => (separator.Length > 0) && Char.IsWhiteSpace(separator[0]);

    // Same as matchDate in MusselSheet.js: the language's forms first, then / - . in culture order or year first
    private static bool TryParseDate(string text, InputContext context, out DateOnly date, out bool omitsYear)
    {
        var (today, reading) = (context.Today, context.Reading);
        if (reading.Dates.TryRead(text, today, out date, out omitsYear) is { } read)
        {
            return read;
        }

        date = default;
        if (!TrySplitDate(text, reading, out var yearText, out var monthText, out var dayText))
        {
            return false;
        }

        omitsYear = yearText.IsEmpty;

        var year = yearText.IsEmpty ? today.Year : Int32.Parse(yearText, provider: CultureInfo.InvariantCulture);
        if (yearText.Length == 2)
        {
            year = FullYear(year);
        }

        return TryCreateDate(year, Int32.Parse(monthText, provider: CultureInfo.InvariantCulture), Int32.Parse(dayText, provider: CultureInfo.InvariantCulture), out date);
    }

    internal static bool TryCreateDate(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if ((year is < 1 or > 9999) || (month is < 1 or > 12) || (day < 1) || (day > DateTime.DaysInMonth(year, month)))
        {
            return false;
        }

        date = new DateOnly(year, month, day);
        return true;
    }

    private static bool TrySplitDate(string text, ReadingRules reading, out ReadOnlySpan<char> year, out ReadOnlySpan<char> month, out ReadOnlySpan<char> day)
    {
        var order = reading.DateOrder;
        year = month = day = default;

        // Some cultures write "5. 11. 2025." and "5.11.2025."
        text = text.Replace(". ", ".", StringComparison.Ordinal).TrimEnd('.').Trim(TrimCharacters);
        if (YearFirstDateText().Match(text) is { Success: true } iso)
        {
            year = iso.Groups[1].ValueSpan;
            month = iso.Groups[2].ValueSpan;
            day = iso.Groups[3].ValueSpan;
            return true;
        }

        var full = order == DateOrder.YearMonthDay ? ShortYearFirstDateText().Match(text) : YearLastDateText().Match(text);
        if (full.Success)
        {
            var (y, m, d) = order switch
            {
                DateOrder.YearMonthDay => (full.Groups[1], full.Groups[2], full.Groups[3]),
                DateOrder.MonthDayYear => (full.Groups[3], full.Groups[1], full.Groups[2]),
                _ => (full.Groups[3], full.Groups[2], full.Groups[1])
            };
            year = y.ValueSpan;
            month = m.ValueSpan;
            day = d.ValueSpan;
            return true;
        }

        if (YearlessDateText().Match(text) is { Success: true } yearless)
        {
            var dayFirst = order == DateOrder.DayMonthYear;
            month = yearless.Groups[dayFirst ? 2 : 1].ValueSpan;
            day = yearless.Groups[dayFirst ? 1 : 2].ValueSpan;
            return true;
        }

        if (DigitsDateText().IsMatch(text))
        {
            // ymd: yyyyMMdd, yyMMdd or MMdd; mdy: MMddyyyy, MMddyy or MMdd; dmy: ddMMyyyy, ddMMyy or ddMM
            var digits = text.AsSpan();
            var yearFirst = order == DateOrder.YearMonthDay;
            var dayFirst = order == DateOrder.DayMonthYear;
            year = yearFirst ? digits[..^4] : digits[4..];
            var back = yearFirst ? digits[^4..] : digits[..4];
            month = dayFirst ? back[2..] : back[..2];
            day = dayFirst ? back[..2] : back[2..];
            return true;
        }

        return false;
    }

    // Same pivot as Excel
    internal static int FullYear(int year) => year < 30 ? 2000 + year : 1900 + year;

    // The culture's separator is read as well as ':'
    private static bool TryParseTime(string text, ReadingRules reading, out TimeOnly time)
    {
        if (reading.Times.TryRead(text, out time) is { } read)
        {
            return read;
        }

        var match = TimeText().Match(reading.TimeSeparator is "" or ":" ? text : text.Replace(reading.TimeSeparator, ":", StringComparison.Ordinal));
        if (!match.Success)
        {
            return false;
        }

        var hour = Int32.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
        var minute = Int32.Parse(match.Groups[2].ValueSpan, CultureInfo.InvariantCulture);
        var second = match.Groups[3].Success ? Int32.Parse(match.Groups[3].ValueSpan, CultureInfo.InvariantCulture) : 0;
        if ((hour > 23) || (minute > 59) || (second > 59))
        {
            return false;
        }

        time = new TimeOnly(hour, minute, second);
        return true;
    }

    private static bool TryMatchItem(string text, string? picked, IReadOnlyList<CellListItem> items, SheetTexts texts, out object? value, out string? error)
    {
        value = null;
        error = null;
        if (items.Count == 0)
        {
            value = text;
            return true;
        }

        value = FindItem(text, picked, items);
        if (value is null)
        {
            error = texts.List;
            return false;
        }

        return true;
    }

    private static string? FindItem(string text, string? picked, IReadOnlyList<CellListItem> items)
    {
        if (items.Count == 0)
        {
            return null;
        }

        var halfwidth = ToHalfwidth(text);
        string? shown = null;
        string? valued = null;
        foreach (var item in items)
        {
            var isShown = SameText(ToHalfwidth(item.DisplayText), halfwidth);
            if (!isShown && ((item.Text is null) || !SameText(ToHalfwidth(item.Value), halfwidth)))
            {
                continue;
            }

            if ((isShown && (picked is null)) || String.Equals(item.Value, picked, StringComparison.Ordinal))
            {
                return item.Value;
            }

            if (isShown)
            {
                shown ??= item.Value;
            }
            else
            {
                valued ??= item.Value;
            }
        }

        return shown ?? valued;
    }

    public static CellListItem? FindShown(string text, IReadOnlyList<CellListItem> items)
    {
        var halfwidth = ToHalfwidth(text);
        return items.FirstOrDefault(x => SameText(ToHalfwidth(x.DisplayText), halfwidth));
    }

    // Letter by letter in lower case; the browser lowers each letter the same way
    private static bool SameText(ReadOnlySpan<char> x, ReadOnlySpan<char> y)
    {
        while (!x.IsEmpty && !y.IsEmpty)
        {
            var readX = Rune.DecodeFromUtf16(x, out var first, out var lengthX);
            var readY = Rune.DecodeFromUtf16(y, out var second, out var lengthY);
            var same = (readX == OperationStatus.Done) && (readY == OperationStatus.Done) ? Rune.ToLowerInvariant(first) == Rune.ToLowerInvariant(second) : x[0] == y[0];
            if (!same)
            {
                return false;
            }

            x = x[lengthX..];
            y = y[lengthY..];
        }

        return x.IsEmpty && y.IsEmpty;
    }

    private static bool IsItemValue(string text, ResolvedCellSettings settings)
    {
        if (settings.Kind != CellKind.AutoComplete)
        {
            return false;
        }

        foreach (var item in settings.Items)
        {
            if (String.Equals(item.Value, text, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string? CheckRange(object value, ResolvedCellSettings settings, InputContext context)
    {
        var minimum = SameType(settings.Minimum, value);
        var maximum = SameType(settings.Maximum, value);
        var (below, above) = value switch
        {
            decimal number => ((minimum?.Number is { } low) && (number < low), (maximum?.Number is { } high) && (number > high)),
            DateOnly date => ((minimum?.Date is { } low) && (date < low), (maximum?.Date is { } high) && (date > high)),
            TimeOnly time => ((minimum?.Time is { } low) && (time < low), (maximum?.Time is { } high) && (time > high)),
            _ => (false, false)
        };
        if (!below && !above)
        {
            return null;
        }

        var lowText = minimum is { } lowest ? FormatLimit(lowest, settings, context.Culture, context.DateFormat, context.Dates) : null;
        var highText = maximum is { } highest ? FormatLimit(highest, settings, context.Culture, context.DateFormat, context.Dates) : null;
        if ((lowText is not null) && (highText is not null))
        {
            return InputContext.Fill(context.Texts.Between, lowText, highText);
        }

        return lowText is not null ? InputContext.Fill(context.Texts.AtLeast, lowText) : InputContext.Fill(context.Texts.AtMost, highText ?? string.Empty);
    }

    private static CellBound? SameType(CellBound? bound, object value)
    {
        var same = value switch
        {
            decimal => bound?.Number is not null,
            DateOnly => bound?.Date is not null,
            TimeOnly => bound?.Time is not null,
            _ => false
        };
        return same ? bound : null;
    }

    private static bool IsOtherType(CellBound bound, CellKind kind) => kind switch
    {
        CellKind.Number => bound.Number is null,
        CellKind.Date => bound.Date is null,
        CellKind.Time => bound.Time is null,
        _ => false
    };

    private static string? CheckLength(object value, string text, ResolvedCellSettings settings, SheetTexts texts)
    {
        if ((value is decimal) && (settings.Kind == CellKind.Number))
        {
            return (settings.MaxLength is { } maxDigits) && (CountDigits(text) > maxDigits) ? InputContext.Fill(texts.MaxDigits, maxDigits) : null;
        }

        if (value is not string characters)
        {
            return null;
        }

        if ((settings.MaxLength is { } maxLength) && (CountCharacters(characters) > maxLength))
        {
            return InputContext.Fill(texts.MaxLength, maxLength);
        }

        if ((settings.MaxByteLength is { } maxByteLength) && (CountBytes(characters) > maxByteLength))
        {
            return InputContext.Fill(texts.MaxByteLength, maxByteLength);
        }

        return null;
    }

    private static int CountDigits(string text)
    {
        var count = 0;
        foreach (var ch in text)
        {
            if (Char.IsAsciiDigit(ch))
            {
                count++;
            }
        }

        return count;
    }

    private static string? CheckCharacters(object value, ResolvedCellSettings settings, SheetTexts texts)
    {
        if ((value is not string text) || (settings.Kind is not (CellKind.Text or CellKind.Mask or CellKind.AutoComplete)) || IsItemValue(text, settings))
        {
            return null;
        }

        if (!IsAllowed(text, settings.CharacterRestriction))
        {
            return CharacterMessage(settings.CharacterRestriction, texts);
        }

        return (ActiveMask(settings) is { } mask) && (FormatMask(text, mask) is null) ? InputContext.Fill(texts.Mask, MaskDisplay(mask)) : null;
    }

    public static string MatchKey(string text) => LowerText(ToHalfwidth(text.Trim(TrimCharacters)));

    private static string LowerText(string text)
    {
        var changed = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.ToLowerInvariant(rune) != rune)
            {
                changed = true;
                break;
            }
        }

        if (!changed)
        {
            return text;
        }

        var buffer = new TextBuffer(stackalloc char[TextBuffer.StackLength], text.Length);
        Span<char> letter = stackalloc char[2];
        foreach (var rune in text.EnumerateRunes())
        {
            buffer.Append(letter[..Rune.ToLowerInvariant(rune).EncodeToUtf16(letter)]);
        }

        return buffer.ToStringAndClear();
    }

    private static string NormalizeWidth(string text, ReadingRules reading)
    {
        var width = ToHalfwidth(text);
        return (reading.Readings?.Convert(width) ?? width).Trim(TrimCharacters);
    }

    // Text with nothing to change is returned as it is. The result is never longer than the text.
    private static string ToHalfwidth(string text)
    {
        var source = text.AsSpan();
        var first = source.IndexOfAny(WidthCharacters);
        if (first < 0)
        {
            return text;
        }

        var buffer = new TextBuffer(stackalloc char[TextBuffer.StackLength], text.Length);
        buffer.Append(source[..first]);
        foreach (var ch in source[first..])
        {
            switch (ch)
            {
                case >= '\uFF01' and <= '\uFF5E':
                    buffer.Append((char)(ch - 0xFEE0));
                    break;
                case '\u3000':
                    buffer.Append(' ');
                    break;
                case '\u2212':
                    buffer.Append('-');
                    break;
                case '\u200E' or '\u200F' or '\u061C':
                    break;
                case > '\u007F' when Char.IsDigit(ch):
                    buffer.Append((char)('0' + CharUnicodeInfo.GetDecimalDigitValue(ch)));
                    break;
                default:
                    buffer.Append(ch);
                    break;
            }
        }

        return buffer.ToStringAndClear();
    }

    private static bool FitsMask(char token, char ch) => token switch
    {
        '9' => Char.IsAsciiDigit(ch),
        'A' => Char.IsAsciiLetter(ch),
        _ => Char.IsAsciiLetterOrDigit(ch)
    };

    private static bool IsSeparator(char ch) => (ch <= 0x7F) && !Char.IsAsciiLetterOrDigit(ch);

    // The pattern must match the whole text; an invalid pattern is not validated, same as in JS
    private static string? CheckPattern(string text, string? pattern, SheetTexts texts)
    {
        if (String.IsNullOrEmpty(pattern))
        {
            return null;
        }

        try
        {
            return (PatternOf(pattern) is not { } regex) || regex.IsMatch(text) ? null : texts.Pattern;
        }
        catch (RegexMatchTimeoutException)
        {
            return texts.Pattern;
        }
    }
}
