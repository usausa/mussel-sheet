namespace MusselSheet.Internal;

using System.Globalization;
using System.Text;

internal sealed class NameRules
{
    private NameRules(IReadOnlyList<string> months, string am, string pm)
    {
        Months = months;
        Am = am;
        Pm = pm;
    }

    public static NameRules None { get; } = new([], string.Empty, string.Empty);

    public IReadOnlyList<string> Months { get; }

    public string Am { get; }

    public string Pm { get; }

    public static NameRules From(DateTimeFormatInfo format, Func<string, string> date, Func<string, string> time)
    {
        var english = DateTimeFormatInfo.InvariantInfo;
        var own = MonthPairs(format, date);
        var other = MonthPairs(english, date);
        var months = Owned(12, [Whole(own), Shortened(own), Whole(other), Shortened(other)]);

        var (am, pm) = (time(format.AMDesignator), time(format.PMDesignator));
        var (englishAm, englishPm) = (time(english.AMDesignator), time(english.PMDesignator));
        var designators = Owned(2, [[(am, 0), (pm, 1)], Initials(am, pm), [(englishAm, 0), (englishPm, 1)], Initials(englishAm, englishPm)]);
        return new(months, designators[0], designators[1]);
    }

    private static (string Short, string Full, int Month)[] MonthPairs(DateTimeFormatInfo format, Func<string, string> normalize)
    {
        var (shortNames, fullNames) = (format.AbbreviatedMonthNames, format.MonthNames);
        var (shortGenitive, fullGenitive) = (format.AbbreviatedMonthGenitiveNames, format.MonthGenitiveNames);
        return
        [
            .. Enumerable.Range(0, 12).Select(x => (normalize(shortNames[x]), normalize(fullNames[x]), x)),
            .. Enumerable.Range(0, 12).Select(x => (normalize(shortGenitive[x]), normalize(fullGenitive[x]), x))
        ];
    }

    private static IEnumerable<(string Name, int Owner)> Whole(IEnumerable<(string Short, string Full, int Month)> pairs)
    {
        foreach (var (shortName, fullName, month) in pairs)
        {
            yield return (shortName, month);
            yield return (fullName, month);
        }
    }

    private static IEnumerable<(string Name, int Owner)> Shortened(IEnumerable<(string Short, string Full, int Month)> pairs)
    {
        foreach (var (shortName, fullName, month) in pairs)
        {
            var stem = shortName is [.., '.'] ? shortName[..^1] : shortName;
            yield return (stem, month);
            if ((stem.Length == 0) || !fullName.StartsWith(stem, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var end = stem.Length;
            while (end < fullName.Length)
            {
                end += StringInfo.GetNextTextElementLength(fullName, end);
                if (end < fullName.Length)
                {
                    yield return (fullName[..end], month);
                }
            }
        }
    }

    private static IEnumerable<(string Name, int Owner)> Initials(string am, string pm)
    {
        if ((am.Length == 0) || (pm.Length == 0) || !Rune.TryGetRuneAt(am, 0, out var first) || !Rune.TryGetRuneAt(pm, 0, out var second))
        {
            yield break;
        }

        if (!Rune.IsLetter(first) || !Rune.IsLetter(second) || (Rune.ToUpperInvariant(first) == Rune.ToUpperInvariant(second)))
        {
            yield break;
        }

        yield return (first.ToString(), 0);
        yield return (second.ToString(), 1);
    }

    private static string[] Owned(int count, IEnumerable<IEnumerable<(string Name, int Owner)>> steps)
    {
        var owners = new Dictionary<string, (string Name, int Owner)>(StringComparer.Ordinal);
        foreach (var step in steps)
        {
            var found = new Dictionary<string, (string Name, int Owner)>(StringComparer.Ordinal);
            foreach (var (name, owner) in step)
            {
                if (!name.EnumerateRunes().Any(Rune.IsLetter) || name.EnumerateRunes().Any(Rune.IsDigit))
                {
                    continue;
                }

                var key = name.ToUpperInvariant();
                if (owners.ContainsKey(key))
                {
                    continue;
                }

                if (found.TryGetValue(key, out var other))
                {
                    found[key] = other.Owner == owner ? other : (other.Name, -1);
                    continue;
                }

                found.Add(key, (name, owner));
            }

            foreach (var (key, value) in found)
            {
                owners.Add(key, value);
            }
        }

        return [.. Enumerable.Range(0, count).Select(x => Pattern(owners.Values.Where(y => y.Owner == x).Select(static y => y.Name)))];
    }

    private static string Pattern(IEnumerable<string> names)
    {
        var root = new Branch();
        foreach (var name in names)
        {
            var branch = root;
            foreach (var token in Tokens(name))
            {
                branch = branch.Next(token);
            }

            branch.IsEnd = true;
        }

        return root.ToString();
    }

    private static IEnumerable<string> Tokens(string name)
    {
        var i = 0;
        while (i < name.Length)
        {
            if (!Char.IsWhiteSpace(name[i]))
            {
                yield return FormSyntax.EitherCase(name[i++]);
                continue;
            }

            var spaces = new SortedSet<char> { ' ' };
            while ((i < name.Length) && Char.IsWhiteSpace(name[i]))
            {
                spaces.Add(name[i++]);
            }

            yield return spaces.Count == 1 ? " *" : $"[{String.Concat(spaces)}]*";
        }
    }

    private sealed class Branch
    {
        private readonly List<(string Token, Branch Branch)> next = [];

        public bool IsEnd { get; set; }

        public Branch Next(string token)
        {
            foreach (var (key, branch) in next)
            {
                if (String.Equals(key, token, StringComparison.Ordinal))
                {
                    return branch;
                }
            }

            var added = new Branch();
            next.Add((token, added));
            return added;
        }

        public override string ToString()
        {
            if (next.Count == 0)
            {
                return string.Empty;
            }

            var body = String.Join('|', next.Select(static x => x.Token + x.Branch));
            return IsEnd ? $"(?:{body})?" : next.Count == 1 ? body : $"(?:{body})";
        }
    }
}
