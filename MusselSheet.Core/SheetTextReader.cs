namespace MusselSheet;

using System.Globalization;

using MusselSheet.Internal;

public sealed class SheetTextReader
{
    private readonly CultureInfo culture;

    private readonly ReadingRules reading;

    public SheetTextReader(CultureInfo culture, MusselSheetOptions? options = null)
    {
        this.culture = culture;
        reading = (options ?? MusselSheetOptions.Default).ReadingFor(culture);
    }

    public string Normalize(string text) => CellInput.Normalize(text, CellKind.Number, reading);

    public bool TryReadDate(string text, DateOnly today, out DateOnly date, out bool omitsYear) =>
        CellInput.TryParseDate(CellInput.Normalize(text, CellKind.Date, reading), today, reading, out date, out omitsYear);

    public string FormatEditDate(DateOnly date) => CellText.FormatEditDate(date, culture, reading);
}
