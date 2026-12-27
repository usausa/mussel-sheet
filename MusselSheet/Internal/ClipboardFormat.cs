namespace MusselSheet.Internal;

using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

// Must stay in step with parseClipboard, toTsv and toHtml in MusselSheet.js: change both together
internal static partial class ClipboardFormat
{
    // A <style> class like Excel's own copy keeps leading zeros; mso-data-placement keeps <br> in the cell
    private const string ExcelStyle = "<style>.istext{mso-number-format:\"\\@\";}br{mso-data-placement:same-cell;}</style>";

    private const string TextCell = "<td class=\"istext\" style='mso-number-format:\"\\@\"'>";

    private static readonly SearchValues<char> CellBreaks = SearchValues.Create("\t\r\n");

    // Drops one trailing line break, as Excel writes one; a cell without a closing quote is read unquoted
    public static List<string[]> Parse(string? text)
    {
        var rows = new List<string[]>();
        if (String.IsNullOrEmpty(text))
        {
            return rows;
        }

        text = TrimLastNewline(text);
        var row = new List<string>();
        var index = 0;
        while (true)
        {
            var (cell, next) = ReadCell(text, index);
            row.Add(cell);
            if (next >= text.Length)
            {
                rows.Add([.. row]);
                return rows;
            }

            if (text[next] == '\t')
            {
                index = next + 1;
                continue;
            }

            rows.Add([.. row]);
            row.Clear();
            index = next + ((text[next] == '\r') && (next + 1 < text.Length) && (text[next + 1] == '\n') ? 2 : 1);
        }
    }

    public static string ToTsv(IEnumerable<IReadOnlyList<string>> rows)
    {
        var builder = new StringBuilder();
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Count; c++)
            {
                if (c > 0)
                {
                    builder.Append('\t');
                }

                builder.Append(Quote(row[c]));
            }

            builder.Append("\r\n");
        }

        return builder.ToString();
    }

    public static string ToHtml(IReadOnlyList<IReadOnlyList<string>> rows, Func<int, int, bool> isText)
    {
        var builder = new StringBuilder(ExcelStyle).Append("<table>");
        for (var r = 0; r < rows.Count; r++)
        {
            builder.Append("<tr>");
            for (var c = 0; c < rows[r].Count; c++)
            {
                builder.Append(isText(r, c) ? TextCell : "<td>").Append(BreakLines(KeepSpaces(Escape(rows[r][c])))).Append("</td>");
            }

            builder.Append("</tr>");
        }

        return builder.Append("</table>").ToString();
    }

    // Spaces that HTML would drop are written as Excel's own copy writes them
    private static string KeepSpaces(string text) =>
        DroppedSpaces.Replace(text, static x => $"<span style=\"mso-spacerun:yes\">{String.Concat(Enumerable.Repeat("&nbsp;", x.Length - 1))} </span>").Replace("\t", "&#9;", StringComparison.Ordinal);

    [GeneratedRegex(@" {2,}|(?<![^\r\n]) | (?![^\r\n])")]
    private static partial Regex DroppedSpaces { get; }

    private static string BreakLines(string text) =>
        text.Replace("\r\n", "<br>", StringComparison.Ordinal).Replace("\n", "<br>", StringComparison.Ordinal).Replace("\r", "<br>", StringComparison.Ordinal);

    private static string TrimLastNewline(string text)
    {
        if (text.EndsWith("\r\n", StringComparison.Ordinal))
        {
            return text[..^2];
        }

#if NET11_0_OR_GREATER
        return (text.EndsWith('\n', StringComparison.Ordinal) || text.EndsWith('\r', StringComparison.Ordinal)) ? text[..^1] : text;
#else
        return (text.EndsWith('\n') || text.EndsWith('\r')) ? text[..^1] : text;
#endif
    }

    private static (string Cell, int Next) ReadCell(string text, int index)
    {
        if ((index < text.Length) && (text[index] == '"') && (ReadQuoted(text, index) is { } quoted))
        {
            return quoted;
        }

        var end = text.AsSpan(index).IndexOfAny(CellBreaks);
        return end < 0 ? (text[index..], text.Length) : (text[index..(index + end)], index + end);
    }

    private static (string Cell, int Next)? ReadQuoted(string text, int index)
    {
        var builder = new StringBuilder();
        for (var i = index + 1; i < text.Length; i++)
        {
            if (text[i] != '"')
            {
                builder.Append(text[i]);
                continue;
            }

            if ((i + 1 < text.Length) && (text[i + 1] == '"'))
            {
                builder.Append('"');
                i++;
                continue;
            }

            var next = i + 1;
            return (next >= text.Length) || (text[next] is '\t' or '\r' or '\n') ? (builder.ToString(), next) : null;
        }

        return null;
    }

    // The same five characters as escapeHtml in MusselSheet.js
    private static string Escape(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&#39;", StringComparison.Ordinal);

    private static string Quote(string cell) =>
#if NET11_0_OR_GREATER
        cell.AsSpan().ContainsAny(CellBreaks) || cell.StartsWith('"', StringComparison.Ordinal)
#else
        cell.AsSpan().ContainsAny(CellBreaks) || cell.StartsWith('"')
#endif
            ? "\"" + cell.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : cell;
}
