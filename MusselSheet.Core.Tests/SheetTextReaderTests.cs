namespace MusselSheet;

public sealed class SheetTextReaderTests
{
    private static readonly DateOnly Today = new(2026, 11, 2);

    private static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    [Theory]
    [InlineData("５ｄ", "5d")]
    [InlineData("\u3000２ＦＳ＋３\u3000", "2FS+3")]
    [InlineData("１－２", "1-2")]
    [InlineData("1\u22122", "1-2")]
    [InlineData("２ー３", "2-3")]
    public void TextIsNormalizedAsInANumberCell(string text, string expected)
    {
        Assert.Equal(expected, new SheetTextReader(Japanese).Normalize(text));
    }

    [Fact]
    public void ReadingsComeFromTheLanguage()
    {
        Assert.Equal("2ー3", new SheetTextReader(English).Normalize("２ー３"));
    }

    [Theory]
    [InlineData("ja-JP", "2025/11/5", 2025, 11, 5, false)]
    [InlineData("ja-JP", "令和7年11月5日", 2025, 11, 5, false)]
    [InlineData("ja-JP", "R7.11.5", 2025, 11, 5, false)]
    [InlineData("ja-JP", "2025・11・5", 2025, 11, 5, false)]
    [InlineData("ja-JP", "11月5日", 2026, 11, 5, true)]
    [InlineData("ja-JP", "１１／５", 2026, 11, 5, true)]
    [InlineData("ja-JP", "1105", 2026, 11, 5, true)]
    [InlineData("en-US", "11/5/2025", 2025, 11, 5, false)]
    [InlineData("en-US", "11/5", 2026, 11, 5, true)]
    public void DatesAreReadAsInADateCell(string culture, string text, int year, int month, int day, bool omitsYear)
    {
        var reader = new SheetTextReader(CultureInfo.GetCultureInfo(culture));

        Assert.True(reader.TryReadDate(text, Today, out var date, out var omitted));
        Assert.Equal(new DateOnly(year, month, day), date);
        Assert.Equal(omitsYear, omitted);
    }

    [Theory]
    [InlineData("")]
    [InlineData("5")]
    [InlineData("2025/2/30")]
    public void TextThatIsNotADateIsNotRead(string text)
    {
        Assert.False(new SheetTextReader(Japanese).TryReadDate(text, Today, out _, out _));
    }

    [Theory]
    [InlineData("ja-JP", "2025/11/05")]
    [InlineData("en-US", "11/5/2025")]
    public void EditDatesAreReadBack(string culture, string expected)
    {
        var reader = new SheetTextReader(CultureInfo.GetCultureInfo(culture));
        var date = new DateOnly(2025, 11, 5);

        var text = reader.FormatEditDate(date);

        Assert.Equal(expected, text);
        Assert.True(reader.TryReadDate(text, Today, out var read, out var omitsYear));
        Assert.Equal(date, read);
        Assert.False(omitsYear);
    }

    [Fact]
    public void OptionsChangeTheReading()
    {
        var options = new MusselSheetOptions { Cultures = { ["en"] = new SheetCulture { DateForms = { "yyyy年M月d日" } } } };

        Assert.True(new SheetTextReader(English, options).TryReadDate("2025年11月5日", Today, out var date, out _));
        Assert.Equal(new DateOnly(2025, 11, 5), date);
        Assert.False(new SheetTextReader(English).TryReadDate("2025年11月5日", Today, out _, out _));
    }
}
