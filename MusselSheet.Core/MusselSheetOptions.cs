namespace MusselSheet;

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;

using MusselSheet.Internal;
using MusselSheet.Languages;

public sealed class MusselSheetOptions
{
    private readonly ConcurrentDictionary<string, (DateRules Dates, TimeRules Times)> forms = new(StringComparer.Ordinal);

    private readonly ConditionalWeakTable<CultureInfo, ReadingRules> readings = [];

    public MusselSheetOptions()
    {
        BuiltInLanguages.AddTo(this);
    }

    public IDictionary<string, SheetCulture> Cultures { get; } = new Dictionary<string, SheetCulture>(StringComparer.OrdinalIgnoreCase);

    public MusselSheetDefaults Defaults { get; } = new();

    public IDictionary<string, string?> ReadyKeys { get; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    public IDictionary<string, string?> EditingKeys { get; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    public SheetMenuOptions Menu { get; } = new();

    internal static MusselSheetOptions Default { get; } = new();

    internal T? Find<T>(CultureInfo culture, Func<SheetCulture, T?> pick)
        where T : class
    {
        for (var current = culture; ; current = current.Parent)
        {
            if (Cultures.TryGetValue(current.Name, out var settings) && (pick(settings) is { } value) && (value is not string { Length: 0 }))
            {
                return value;
            }

            if (current.Name.Length == 0)
            {
                return null;
            }
        }
    }

    internal T? FindValue<T>(CultureInfo culture, Func<SheetCulture, T?> pick)
        where T : struct
    {
        for (var current = culture; ; current = current.Parent)
        {
            if (Cultures.TryGetValue(current.Name, out var settings) && (pick(settings) is { } value))
            {
                return value;
            }

            if (current.Name.Length == 0)
            {
                return null;
            }
        }
    }

    internal SheetTexts TextsFor(CultureInfo uiCulture) => Find(uiCulture, x => x.Texts) ?? SheetTexts.English;

    internal string DateFormatFor(CultureInfo culture) => Find(culture, x => x.DateFormat) ?? culture.DateTimeFormat.ShortDatePattern;

    internal DayOfWeek FirstDayOfWeekFor(CultureInfo culture) => FindValue(culture, x => x.FirstDayOfWeek) ?? culture.DateTimeFormat.FirstDayOfWeek;

    internal DateRules DatesFor(CultureInfo culture) => ReadingFor(culture).Dates;

    internal ReadingRules ReadingFor(CultureInfo culture)
    {
        if (!readings.TryGetValue(culture, out var reading))
        {
            var editFormat = ReadingRules.LiteralSeparators(Find(culture, static x => x.EditDateFormat) ?? ReadingRules.EditFormat(culture));
            reading = ReadingRules.From(culture) with
            {
                EditDateFormat = editFormat,
                EditMonthNames = ReadingRules.MonthNamesFor(editFormat, culture),
                DateFormat = DateFormatFor(culture),
                Readings = Find(culture, static x => x.Readings),
                DateReadings = Find(culture, static x => x.DateReadings)
            };
            var (dates, times) = FormsFor(culture, reading);
            reading = reading with { Dates = dates, Times = times };
            readings.AddOrUpdate(culture, reading);
        }

        return reading;
    }

    // Cached per culture, so configure the options before the first sheet is shown
    private (DateRules Dates, TimeRules Times) FormsFor(CultureInfo culture, ReadingRules reading)
    {
        var names = culture.DateTimeFormat;
        var key = String.Join('\n', [culture.Name, names.TimeSeparator, names.AMDesignator, names.PMDesignator, .. names.AbbreviatedMonthNames, .. names.MonthNames, .. names.AbbreviatedMonthGenitiveNames, .. names.MonthGenitiveNames]);
        return forms.GetOrAdd(key, _ =>
        {
            var spellings = NameRules.From(names, x => CellInput.Normalize(x, CellKind.Date, reading), x => CellInput.Normalize(x, CellKind.Time, reading));
            return (
                new DateRules(FindList(culture, static x => x.Eras), Find(culture, static x => x.EraFirstYear), FindAll(culture, static x => x.DateForms), spellings),
                new TimeRules(FindAll(culture, static x => x.TimeForms), spellings, names.TimeSeparator));
        });
    }

    private IList<T> FindList<T>(CultureInfo culture, Func<SheetCulture, IList<T>> pick) =>
        Find(culture, x => pick(x) is { Count: > 0 } list ? list : null) ?? [];

    private List<string> FindAll(CultureInfo culture, Func<SheetCulture, IList<string>> pick)
    {
        var all = new List<string>();
        for (var current = culture; ; current = current.Parent)
        {
            if (Cultures.TryGetValue(current.Name, out var settings))
            {
                all.AddRange(pick(settings));
            }

            if (current.Name.Length == 0)
            {
                return all;
            }
        }
    }
}
