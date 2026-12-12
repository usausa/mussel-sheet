namespace MusselSheet.Internal;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

internal static partial class FormSyntax
{
    public static string? Compile(string form, Func<char, int, string?> part)
    {
        var builder = new StringBuilder("^");
        var i = 0;
        while (i < form.Length)
        {
            var c = form[i];
            if (c is '\'' or '"')
            {
#if NET11_0_OR_GREATER
                var end = form.IndexOf(c, i + 1, StringComparison.Ordinal);
#else
                var end = form.IndexOf(c, i + 1);
#endif
                end = end < 0 ? form.Length : end;
                builder.Append(Literal(form[(i + 1)..end]));
                i = end + 1;
                continue;
            }

            if ((c == '\\') && (i + 1 < form.Length))
            {
                builder.Append(Literal(form[(i + 1)..(i + 2)]));
                i += 2;
                continue;
            }

            var count = 1;
            while ((i + count < form.Length) && (form[i + count] == c))
            {
                count++;
            }

            i += count;
            if (part(c, count) is not { } text)
            {
                return null;
            }

            builder.Append(text);
        }

        return builder.Append('$').ToString();
    }

    public static bool HasMonthName(string format)
    {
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
                i = end < 0 ? format.Length : end + 1;
                continue;
            }

            if (c == '\\')
            {
                i += 2;
                continue;
            }

            var count = 1;
            while ((i + count < format.Length) && (format[i + count] == c))
            {
                count++;
            }

            if ((c == 'M') && (count >= 3))
            {
                return true;
            }

            i += count;
        }

        return false;
    }

    public static string Alternatives(IEnumerable<string> items) =>
        String.Join('|', items.Where(static x => x.Length > 0).OrderByDescending(static x => x.Length).Select(Literal));

    public static string EitherCase(string text) => String.Concat(text.Select(EitherCase));

    public static string EitherCase(char c)
    {
        var (upper, lower) = (Char.ToUpperInvariant(c), Char.ToLowerInvariant(c));
        if ((upper == c) && (lower == c))
        {
            return Literal(c.ToString());
        }

        return (c == upper) || (c == lower) ? $"[{upper}{lower}]" : $"[{upper}{lower}{c}]";
    }

    public static string Literal(string text) => SpecialCharacter().Replace(text, static x => $"\\{x.Value}");

    public static int Number(ReadOnlySpan<char> text) => Int32.Parse(text, provider: CultureInfo.InvariantCulture);

    [GeneratedRegex(@"[.*+?^${}()|\[\]\\/-]")]
    private static partial Regex SpecialCharacter();
}
