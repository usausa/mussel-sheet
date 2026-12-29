namespace MusselSheet;

using MusselSheet.Internal;

public sealed class NameAndTimeFormTests
{
    private static readonly DateOnly Today = new(2026, 11, 6);

    private static readonly MusselSheetOptions Options = new();

    [Theory]
    [InlineData("5 Nov 2025", 2025, 11, 5)]
    [InlineData("5 nov 2025", 2025, 11, 5)]
    [InlineData("5 NOV 2025", 2025, 11, 5)]
    [InlineData("5-Nov-2025", 2025, 11, 5)]
    [InlineData("5-Nov-25", 2025, 11, 5)]
    [InlineData("5 Nov 25", 2025, 11, 5)]
    [InlineData("5/Nov/2025", 2025, 11, 5)]
    [InlineData("5Nov2025", 2025, 11, 5)]
    [InlineData("05 Nov 2025", 2025, 11, 5)]
    [InlineData("5 November 2025", 2025, 11, 5)]
    [InlineData("5-November-2025", 2025, 11, 5)]
    [InlineData("5 Novemb 2025", 2025, 11, 5)]
    [InlineData("5 Nove 2025", 2025, 11, 5)]
    [InlineData("5 June 2025", 2025, 6, 5)]
    [InlineData("5 Sept 2025", 2025, 9, 5)]
    [InlineData("5-nov-2025", 2025, 11, 5)]
    [InlineData("Nov 5, 2025", 2025, 11, 5)]
    [InlineData("Nov 05, 2025", 2025, 11, 5)]
    [InlineData("Nov 5, 25", 2025, 11, 5)]
    [InlineData("November 5, 2025", 2025, 11, 5)]
    [InlineData("Sept 5, 2025", 2025, 9, 5)]
    [InlineData("Sep 5, 2025", 2025, 9, 5)]
    [InlineData("5-Nov", 2026, 11, 5)]
    [InlineData("5 Nov", 2026, 11, 5)]
    [InlineData("Nov 5", 2026, 11, 5)]
    [InlineData("Nov-5", 2026, 11, 5)]
    [InlineData("Nov-25", 2026, 11, 25)]
    [InlineData("November 5", 2026, 11, 5)]
    [InlineData("29 Feb 2024", 2024, 2, 29)]
    [InlineData("5 Nov 9999", 9999, 11, 5)]
    [InlineData("５　Ｎｏｖ　２０２５", 2025, 11, 5)]
    public void TheDatesExcelReadsWithMonthNamesAreRead(string text, int year, int month, int day)
    {
        Assert.Equal(new DateOnly(year, month, day), ReadDate("ja-JP", text));
        Assert.Equal(new DateOnly(year, month, day), ReadDate("en-US", text));
    }

    [Theory]
    [InlineData("Nov 5 2025")]
    [InlineData("5 Nov, 2025")]
    [InlineData("2025-Nov-05")]
    [InlineData("2025 Nov 5")]
    [InlineData("2025/Nov/5")]
    [InlineData("Wed, Nov 5, 2025")]
    [InlineData("Wednesday, November 5, 2025")]
    [InlineData("Nov. 5, 2025")]
    [InlineData("5 Nov. 2025")]
    [InlineData("31 Feb 2025")]
    [InlineData("30 Feb 2025")]
    [InlineData("Nov 2025")]
    [InlineData("Nov-45")]
    [InlineData("November 2025")]
    [InlineData("5 No 2025")]
    [InlineData("5 Novembers 2025")]
    [InlineData("11月5")]
    [InlineData("5 11月 2025")]
    [InlineData("11月 5, 2025")]
    [InlineData("5-11月")]
    public void TheDatesExcelDoesNotReadAreNotRead(string text)
    {
        Assert.Null(ReadDate("ja-JP", text));
    }

    [Theory]
    [InlineData("3:30 PM", 15, 30, 0)]
    [InlineData("3:30 pm", 15, 30, 0)]
    [InlineData("3:30 Pm", 15, 30, 0)]
    [InlineData("3:30 P", 15, 30, 0)]
    [InlineData("3:30 p", 15, 30, 0)]
    [InlineData("3 PM", 15, 0, 0)]
    [InlineData("3 p", 15, 0, 0)]
    [InlineData("3:30:15 PM", 15, 30, 15)]
    [InlineData("3:30:5 PM", 15, 30, 5)]
    [InlineData("3:5 PM", 15, 5, 0)]
    [InlineData("03:30 PM", 15, 30, 0)]
    [InlineData("3:30 AM", 3, 30, 0)]
    [InlineData("12:00 AM", 0, 0, 0)]
    [InlineData("12:30 AM", 0, 30, 0)]
    [InlineData("12:00 PM", 12, 0, 0)]
    [InlineData("12 AM", 0, 0, 0)]
    [InlineData("0 AM", 0, 0, 0)]
    [InlineData("0:30 AM", 0, 30, 0)]
    [InlineData("0:30 PM", 12, 30, 0)]
    [InlineData("3:30　PM", 15, 30, 0)]
    [InlineData("３：３０　ＰＭ", 15, 30, 0)]
    [InlineData("12時30分", 12, 30, 0)]
    [InlineData("12時30分15秒", 12, 30, 15)]
    [InlineData("9時5分", 9, 5, 0)]
    [InlineData("9時05分", 9, 5, 0)]
    [InlineData("9時5分5秒", 9, 5, 5)]
    [InlineData("15時30分0秒", 15, 30, 0)]
    [InlineData("0時0分", 0, 0, 0)]
    [InlineData("23時59分", 23, 59, 0)]
    [InlineData("３時３０分", 3, 30, 0)]
    [InlineData("１２時３０分", 12, 30, 0)]
    [InlineData("15:30", 15, 30, 0)]
    public void TheTimesExcelReadsAreRead(string text, int hour, int minute, int second)
    {
        Assert.Equal(new TimeOnly(hour, minute, second), ReadTime("ja-JP", text));
    }

    [Theory]
    [InlineData("13:30 PM")]
    [InlineData("3:30 A.M.")]
    [InlineData("3:30 a.m.")]
    [InlineData("3:30 P.M.")]
    [InlineData("3.30 PM")]
    [InlineData("PM 3:30")]
    [InlineData("12時")]
    [InlineData("24時")]
    [InlineData("24時0分")]
    [InlineData("12時60分")]
    [InlineData("12 時 30 分")]
    [InlineData("12時 30分")]
    [InlineData("午後3時30分")]
    [InlineData("午前9時30分")]
    [InlineData("午後3:30")]
    [InlineData("午後 3:30")]
    [InlineData("3時半")]
    public void TheTimesExcelDoesNotReadAreNotRead(string text)
    {
        Assert.Null(ReadTime("ja-JP", text));
    }

    [Theory]
    [InlineData("5.Nov.2025", 2025, 11, 5)]
    [InlineData("Nov 5,2025", 2025, 11, 5)]
    [InlineData("5 Nov 1899", 1899, 11, 5)]
    public void SomeDatesExcelDoesNotReadAreRead(string text, int year, int month, int day)
    {
        Assert.Equal(new DateOnly(year, month, day), ReadDate("ja-JP", text));
    }

    [Theory]
    [InlineData("3:30PM", 15, 30)]
    [InlineData("3PM", 15, 0)]
    [InlineData("3:30p", 15, 30)]
    [InlineData("3:30 午後", 15, 30)]
    public void SomeTimesExcelDoesNotReadAreRead(string text, int hour, int minute)
    {
        Assert.Equal(new TimeOnly(hour, minute), ReadTime("ja-JP", text));
    }

    [Theory]
    [InlineData("3:5", 3, 5, 0)]
    [InlineData("13:5", 13, 5, 0)]
    [InlineData("3:5:7", 3, 5, 7)]
    [InlineData("3:05:7", 3, 5, 7)]
    [InlineData("３：５", 3, 5, 0)]
    [InlineData("3:5 PM", 15, 5, 0)]
    public void OneDigitMinutesAndSecondsAreRead(string text, int hour, int minute, int second)
    {
        Assert.Equal(new TimeOnly(hour, minute, second), ReadTime("ja-JP", text));
    }

    [Theory]
    [InlineData("3:")]
    [InlineData("3:60")]
    [InlineData("3:5:")]
    [InlineData("3:005")]
    public void TimesWithoutMinutesOrPastTheirRangeAreNotRead(string text)
    {
        Assert.Null(ReadTime("ja-JP", text));
    }

    [Theory]
    [InlineData("fr-FR", "5 nov. 2025", 11)]
    [InlineData("fr-FR", "5 nov 2025", 11)]
    [InlineData("fr-FR", "5 novembre 2025", 11)]
    [InlineData("fr-FR", "5 novem 2025", 11)]
    [InlineData("fr-FR", "5 juil. 2025", 7)]
    [InlineData("fr-FR", "5 févr 2025", 2)]
    [InlineData("fr-FR", "5 June 2025", 6)]
    [InlineData("de-DE", "5 März 2025", 3)]
    [InlineData("de-DE", "5 Mär 2025", 3)]
    [InlineData("de-DE", "5 Nov. 2025", 11)]
    [InlineData("ru-RU", "5 ноября 2025", 11)]
    [InlineData("ru-RU", "5 ноябрь 2025", 11)]
    [InlineData("ru-RU", "5 нояб. 2025", 11)]
    [InlineData("ru-RU", "5 НОЯБРЯ 2025", 11)]
    [InlineData("ru-RU", "5 мая 2025", 5)]
    [InlineData("ru-RU", "5 май 2025", 5)]
    [InlineData("el-GR", "5 Νοεμβρίου 2025", 11)]
    [InlineData("el-GR", "5 Νοέ 2025", 11)]
    [InlineData("el-GR", "5 Νοε 2025", 11)]
    [InlineData("ca-ES", "5 de nov. 2025", 11)]
    [InlineData("ca-ES", "5 de novembre 2025", 11)]
    [InlineData("st-ZA", "5 Jan 2025", 6)]
    [InlineData("st-ZA", "5 January 2025", 1)]
    [InlineData("bas-CM", "5 may 2025", 11)]
    public void TheCulturesOwnNamesAreReadAndWinOverEnglish(string culture, string text, int month)
    {
        Assert.Equal(new DateOnly(2025, month, 5), ReadDate(culture, text));
    }

    [Theory]
    [InlineData("ko-KR", "5 11월 2025")]
    [InlineData("vi-VN", "5 Thg 11 2025")]
    [InlineData("vi-VN", "Thg 115")]
    [InlineData("dz-BT", "5 ༡༡ 2025")]
    public void ANameWithADigitIsNotRead(string culture, string text)
    {
        Assert.Null(ReadDate(culture, text));
        Assert.Equal(new DateOnly(2025, 11, 5), ReadDate(culture, "5 Nov 2025"));
    }

    [Theory]
    [InlineData("ko-KR", "3:30 오후", 15, 30)]
    [InlineData("ko-KR", "3:30 PM", 15, 30)]
    [InlineData("es-ES", "3:30 p. m.", 15, 30)]
    [InlineData("es-ES", "3:30 p.m.", 15, 30)]
    [InlineData("es-ES", "3:30 p", 15, 30)]
    [InlineData("es-ES", "12:05 a. m.", 0, 5)]
    [InlineData("el-GR", "3:30 μ.μ.", 15, 30)]
    [InlineData("el-GR", "3:30 μ", 15, 30)]
    [InlineData("el-GR", "3:30 π.μ.", 3, 30)]
    [InlineData("ja-JP", "3:30 午後", 15, 30)]
    [InlineData("ja-JP", "12:05 午前", 0, 5)]
    [InlineData("vi-VN", "3:30 CH", 15, 30)]
    public void TheDesignatorsOfTheCultureAndEnglishAreRead(string culture, string text, int hour, int minute)
    {
        Assert.Equal(new TimeOnly(hour, minute), ReadTime(culture, text));
    }

    [Theory]
    [InlineData("ja-JP", "3:30 午")]
    [InlineData("sq-AL", "3:30 e")]
    public void TheInitialOfDesignatorsThatStartAlikeIsNotRead(string culture, string text)
    {
        Assert.Null(ReadTime(culture, text));
    }

    [Theory]
    [InlineData("HH:mm tt")]
    [InlineData("h:mm")]
    [InlineData("tt")]
    [InlineData("h:mm:ss")]
    [InlineData("H:ss")]
    [InlineData("HHH:mm")]
    [InlineData("H:mm:m")]
    [InlineData("h:mm ttt")]
    public void ATimeFormThatCannotBeReadIsLeftOut(string form)
    {
        var options = new MusselSheetOptions { Cultures = { ["en"] = new SheetCulture { TimeForms = { form, "H'h'mm" } } } };

        Assert.Equal(Options.ReadingFor(English).Times.Patterns.Count + 1, options.ReadingFor(English).Times.Patterns.Count);
    }

    [Fact]
    public void ASpellingTwoMonthsShareAtTheSameStepIsNotRead()
    {
        var culture = (CultureInfo)English.Clone();
        culture.DateTimeFormat.AbbreviatedMonthNames = ["Ab", "Abc.", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec", string.Empty];
        culture.DateTimeFormat.MonthNames = ["Abcde", "Abcxy", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December", string.Empty];

        Assert.Null(ReadDate(culture, "5 Abc 2025"));
        Assert.Equal(new DateOnly(2025, 1, 5), ReadDate(culture, "5 Abcd 2025"));
        Assert.Equal(new DateOnly(2025, 2, 5), ReadDate(culture, "5 Abcx 2025"));
        Assert.Equal(new DateOnly(2025, 2, 5), ReadDate(culture, "5 Abc. 2025"));
    }

    private static CultureInfo English => CultureInfo.GetCultureInfo("en-US");

    private static DateOnly? ReadDate(string name, string text) => ReadDate(CultureInfo.GetCultureInfo(name), text);

    private static DateOnly? ReadDate(CultureInfo culture, string text) => Read(culture, CellKind.Date, text) as DateOnly?;

    private static TimeOnly? ReadTime(string name, string text) => Read(CultureInfo.GetCultureInfo(name), CellKind.Time, text) as TimeOnly?;

    private static object? Read(CultureInfo source, CellKind kind, string text)
    {
        var culture = ReadingRules.Gregorian(source);
        var reading = Options.ReadingFor(culture);
        var context = new InputContext(culture, Today, SheetTexts.English, reading.DateFormat, reading);
        var settings = new ResolvedCellSettings { Kind = kind };
        return CellInput.TryConvert(CellInput.Normalize(text, settings, reading), settings, context, out var value, out _) ? value : null;
    }
}
