namespace MusselSheet;

using MusselSheet.Internal;

public sealed class CultureCustomizationTests : BunitContext
{
    private static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public CultureCustomizationTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void SettingsAreFoundFromTheCultureToItsParents()
    {
        var options = new MusselSheetOptions { Cultures = { ["ja-JP"] = new SheetCulture { DateFormat = "yyyy年M月d日" } } };

        Assert.Equal("yyyy年M月d日", options.DateFormatFor(Japanese));
        Assert.Same(JapaneseTexts.Default, options.TextsFor(Japanese));
        Assert.Same(SheetTexts.English, options.TextsFor(CultureInfo.GetCultureInfo("fr-FR")));

        Assert.Equal("M/d/yyyy", options.DateFormatFor(English));
        Assert.Equal(DayOfWeek.Monday, options.FirstDayOfWeekFor(CultureInfo.GetCultureInfo("en-GB")));
        options.Cultures["en-GB"] = new SheetCulture { FirstDayOfWeek = DayOfWeek.Sunday };
        Assert.Equal(DayOfWeek.Sunday, options.FirstDayOfWeekFor(CultureInfo.GetCultureInfo("en-GB")));
    }

    [Fact]
    public async Task RegisteredTextsAreUsedForTheUiCulture()
    {
        Services.AddMusselSheet(static o => o.Cultures["ja"].Texts = JapaneseTexts.Default with { Number = "数字だけを入れてください" });
        var sheet = new Sheet(1, 1);
        sheet.Range("A1").Configure(c => c.Kind = CellKind.Number);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        var result = await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 0, "abc", false));

        Assert.Equal("数字だけを入れてください", result.Error);
    }

    [Fact]
    public async Task EnglishTextsAreUsedForAnEnglishUiCulture()
    {
        var sheet = new Sheet(1, 2) { Culture = English };
        sheet.Range("A1").Configure(c => c.Kind = CellKind.Number);
        sheet.Range("B1").Configure(c => c.Kind = CellKind.Date);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = English;
        try
        {
            Assert.Equal("Enter a number.", (await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 0, "abc", false))).Error);
            Assert.Equal("Enter a date in the form M/d/yyyy.", (await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 1, "abc", false))).Error);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData(@"yyyy\/MM\/dd")]
    [InlineData("yyyy\"/\"MM\"/\"dd")]
    [InlineData("yyyy'/'MM'/'dd")]
    [InlineData("yyyy/MM/dd")]
    public void AnEditFormatCanQuoteOrEscapeItsSlash(string format)
    {
        var options = new MusselSheetOptions { Cultures = { ["ja"] = new SheetCulture { EditDateFormat = format } } };
        var sheet = new Sheet(1, 1) { Culture = Japanese, Options = options };
        sheet.Range("A1").Configure(static c => c.Kind = CellKind.Date);
        sheet.SetValue(0, 0, new DateOnly(2025, 11, 5));

        Assert.Equal("2025/11/05", sheet.GetEditText(0, 0));
    }

    [Theory]
    [InlineData("en-US", "d MMM yyyy", "5 Nov 2025")]
    [InlineData("en-US", "MMMM d, yyyy", "November 5, 2025")]
    [InlineData("ru-RU", "d MMMM yyyy", "5 ноября 2025")]
    [InlineData("ru-RU", "d MMM yyyy", "5 нояб. 2025")]
    [InlineData("de-DE", "d/MMM/yyyy", "5/Nov./2025")]
    public void AnEditFormatCanWriteMonthNamesTheLanguageReadsBack(string name, string format, string expected)
    {
        var options = new MusselSheetOptions();
        options.Cultures[string.Empty].EditDateFormat = format;
        var sheet = new Sheet(1, 1) { Culture = CultureInfo.GetCultureInfo(name), Options = options };
        sheet.Range("A1").Configure(static c => c.Kind = CellKind.Date);
        sheet.SetValue(0, 0, new DateOnly(2025, 11, 5));
        var reading = options.ReadingFor(sheet.Culture);
        var context = new InputContext(sheet.Culture, new DateOnly(2026, 11, 8), SheetTexts.English, reading.DateFormat, reading);
        var settings = sheet.GetSettings(0, 0);
        var text = sheet.GetEditText(0, 0);

        Assert.Equal(expected, text);
        Assert.Null(CellInput.Check(CellInput.Normalize(text, settings, reading), settings, context, out var value, out _));
        Assert.Equal(new DateOnly(2025, 11, 5), value);
    }

    [Theory]
    [InlineData("yyyy\"년\" M\"월\" d\"일\"", "2025년 11월 5일")]
    [InlineData(@"yyyy\yM\md\d", "2025y11m5d")]
    public void AFormCanQuoteWithDoubleQuotesOrABackslash(string form, string text)
    {
        var options = new MusselSheetOptions { Cultures = { ["ko"] = new SheetCulture { DateForms = { form } } } };
        var dates = options.DatesFor(CultureInfo.GetCultureInfo("ko-KR"));

        Assert.True(dates.TryRead(text, new DateOnly(2026, 11, 8), out var date));
        Assert.Equal(new DateOnly(2025, 11, 5), date);
    }

    [Fact]
    public void AFormWithADayNameIsLeftOut()
    {
        var withDayName = new MusselSheetOptions { Cultures = { ["en"] = new SheetCulture { DateForms = { "dddd d/M/yyyy", "d MM yyyy", "ddd MMM d" } } } };
        var without = new MusselSheetOptions { Cultures = { ["en"] = new SheetCulture { DateForms = { "d MM yyyy" } } } };

        Assert.Equal(without.DatesFor(English).Patterns, withDayName.DatesFor(English).Patterns);
    }

    [Fact]
    public void TheFormsOfTheCultureAndItsParentsAreAllRead()
    {
        var options = new MusselSheetOptions { Cultures = { ["en"] = new SheetCulture { DateForms = { "yyyy MMM d" }, TimeForms = { "H'h'mm" } }, ["en-US"] = new SheetCulture { DateForms = { "d.M.yyyy'x'" } } } };
        var reading = options.ReadingFor(English);
        var plain = new MusselSheetOptions().ReadingFor(English);

        Assert.Equal(plain.Dates.Patterns, reading.Dates.Patterns.Skip(2));
        Assert.Equal(plain.Times.Patterns, reading.Times.Patterns.Skip(1));
        Assert.True(reading.Dates.TryRead("5.11.2025x", new DateOnly(2026, 11, 8), out var child));
        Assert.True(reading.Dates.TryRead("2025 Nov 5", new DateOnly(2026, 11, 8), out var parent));
        Assert.True(reading.Dates.TryRead("5 Nov 2025", new DateOnly(2026, 11, 8), out var shared));
        Assert.True(reading.Times.TryRead("9h05", out var time));
        Assert.Equal(new DateOnly(2025, 11, 5), child);
        Assert.Equal(child, parent);
        Assert.Equal(child, shared);
        Assert.Equal(new TimeOnly(9, 5), time);
    }

    [Fact]
    public void AnEmptyItemDoesNotCount()
    {
        var options = new MusselSheetOptions { Cultures = { ["ja-JP"] = new SheetCulture { DateFormat = string.Empty, EditDateFormat = string.Empty } } };

        Assert.Equal("yyyy/MM/dd", options.ReadingFor(Japanese).DateFormat);
        Assert.Equal("yyyy'/'MM'/'dd", options.ReadingFor(Japanese).EditDateFormat);
    }

    [Fact]
    public void TheEditTextOfADateBeforeTheFirstEraIsOneEveryCultureReads()
    {
        var bulgarian = CultureInfo.GetCultureInfo("bg-BG");
        var options = new MusselSheetOptions
        {
            Cultures = { ["bg"] = new SheetCulture { Eras = { new SheetEra("N", "N", "N", new DateOnly(1900, 1, 1)) }, EditDateFormat = "ge/M/d", DateForms = { "ge/M/d" } } }
        };
        var sheet = new Sheet(1, 1) { Culture = bulgarian, Options = options };
        sheet.Range("A1").Configure(static c => c.Kind = CellKind.Date);
        sheet.SetValue(0, 0, new DateOnly(1850, 3, 4));
        var reading = options.ReadingFor(sheet.Culture);
        var context = new InputContext(sheet.Culture, new DateOnly(2026, 11, 8), SheetTexts.English, reading.DateFormat, reading);
        var settings = sheet.GetSettings(0, 0);
        var text = sheet.GetEditText(0, 0);

        Assert.Equal("1850/03/04", text);
        Assert.Null(CellInput.Check(CellInput.Normalize(text, settings, reading), settings, context, out var value, out _));
        Assert.Equal(new DateOnly(1850, 3, 4), value);
    }

    [Fact]
    public void DateDisplayAndCalendarFollowTheSheetCulture()
    {
        var sheet = new Sheet(1, 1) { Culture = English };
        sheet.Range("A1").Configure(c => c.Kind = CellKind.Date);
        sheet.SetValue(0, 0, new DateOnly(2025, 11, 5));

        Assert.Equal("11/5/2025", sheet.GetText(0, 0));
        sheet.Culture = Japanese;
        Assert.Equal("2025/11/05", sheet.GetText(0, 0));

        var calendar = CalendarInfo.From(Japanese, DayOfWeek.Sunday);
        Assert.Equal("日", calendar.DayNames[0]);
        Assert.Equal("yyyy年M月", calendar.YearMonth);
        Assert.Equal("November", CalendarInfo.From(English, DayOfWeek.Sunday).MonthNames[10]);
        Assert.Equal(1, CalendarInfo.From(English, DayOfWeek.Monday).FirstDay);
    }
}
