namespace MusselSheet;

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using MusselSheet.Internal;

using Smart.Text.Japanese;

// A language other than Japanese, written with the same public API, needs nothing else
public sealed class AddedLanguageTests : BunitContext
{
    private static readonly DateOnly Today = new(2026, 11, 6);

    private static readonly MusselSheetOptions Options = TestLanguages.Options();

    public AddedLanguageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Theory]
    [InlineData("zh-TW", "民國114年11月5日", 2025, 11, 5)]
    [InlineData("zh-TW", "民國元年1月1日", 1912, 1, 1)]
    [InlineData("zh-TW", "114年11月5日", 2025, 11, 5)]
    [InlineData("zh-TW", "2025年11月5日", 2025, 11, 5)]
    [InlineData("zh-TW", "2025/11/5", 2025, 11, 5)]
    [InlineData("th-TH", "5/11/2568", 2025, 11, 5)]
    [InlineData("th-TH", "๕/๑๑/๒๕๖๘", 2025, 11, 5)]
    [InlineData("th-TH", "5/11/2568 พ.ศ.", 2025, 11, 5)]
    [InlineData("th-TH", "พ.ศ. 2568/11/5", 2025, 11, 5)]
    [InlineData("ko-KR", "2025년 11월 5일", 2025, 11, 5)]
    [InlineData("ko-KR", "2025년11월5일", 2025, 11, 5)]
    [InlineData("ko-KR", "11월 5일", 2026, 11, 5)]
    public void TheLanguageReadsItsOwnDates(string culture, string text, int year, int month, int day)
    {
        Assert.Equal(new DateOnly(year, month, day), ReadDate(culture, text));
    }

    [Theory]
    [InlineData("오후 3:30", 15, 30)]
    [InlineData("오전 12:05", 0, 5)]
    [InlineData("오후3:30", 15, 30)]
    [InlineData("3:30 오후", 15, 30)]
    [InlineData("3:30 PM", 15, 30)]
    [InlineData("15:30", 15, 30)]
    public void TheLanguageReadsItsOwnTimes(string text, int hour, int minute)
    {
        Assert.Equal(new TimeOnly(hour, minute), ReadTime("ko-KR", text));
    }

    [Theory]
    [InlineData("ko-KR", "오후 13:30")]
    [InlineData("ja-JP", "오후 3:30")]
    public void ALanguagesTimeFormIsItsOwn(string culture, string text)
    {
        Assert.Null(ReadTime(culture, text));
    }

    [Theory]
    [InlineData("zh-TW", "令和7年11月5日")]
    [InlineData("zh-TW", "民國0年1月1日")]
    [InlineData("th-TH", "令和7年11月5日")]
    [InlineData("ko-KR", "2025年11月5日")]
    public void ALanguageDoesNotReadAnotherOnes(string culture, string text)
    {
        Assert.Null(ReadDate(culture, text));
    }

    [Theory]
    [InlineData("zh-TW", "ggge年M月d日", 2025, 11, 5, "民國114年11月5日")]
    [InlineData("zh-TW", "ggge年M月d日", 1912, 1, 1, "民國元年1月1日")]
    [InlineData("zh-TW", "ge/M/d", 2025, 11, 5, "114/11/5")]
    [InlineData("th-TH", "d/M/e", 2025, 11, 5, "5/11/2568")]
    [InlineData("th-TH", "ggg e", 2025, 11, 5, "พ.ศ. 2568")]
    [InlineData("en-US", "ggge", 2025, 11, 5, "11/5/2025")]
    public void TheLanguageShowsItsOwnEras(string culture, string format, int year, int month, int day, string expected)
    {
        var info = ReadingRules.Gregorian(TestLanguages.Culture(culture));

        Assert.Equal(expected, CellText.FormatDate(new DateOnly(year, month, day), format, info, Options.DatesFor(info)));
    }

    [Fact]
    public async Task TheSheetShowsEditsAndKeepsItsOwnYears()
    {
        Services.AddMusselSheet(static o => o.Cultures["th"] = TestLanguages.Thai());
        var sheet = new Sheet(1, 1) { Culture = TestLanguages.Culture("th-TH") };
        sheet.Range("A1").Configure(static c => c.Kind = CellKind.Date);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 0, "๕/๑๑/๒๕๖๘", false));

        Assert.Equal(new DateOnly(2025, 11, 5), sheet.GetValue(0, 0));
        Assert.Equal("5/11/2568", cut.Find(".mussel-sheet-row[data-r='0'] .mussel-sheet-cell[data-c='0']").TextContent);

        sheet.SetValue(0, 0, new DateOnly(2030, 1, 2));
        var text = cut.Instance.GetEditText(0, 0);

        Assert.Equal("2/1/2573", text);
        Assert.Equal("2/1/2573", sheet["A1"].Text);
        Assert.Equal("2/1/2573", sheet["A1"].EditText);
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 0, text, false));
        Assert.Equal(new DateOnly(2030, 1, 2), sheet.GetValue(0, 0));
    }

    [Fact]
    public async Task ACharacterSetOfAnotherLanguageWorksInACell()
    {
        var sheet = new Sheet(1, 2);
        sheet.Range("A1").Configure(static c => c.CharacterRestriction = TestLanguages.Hangul);
        sheet.Range("B1").Configure(static c => c.CharacterRestriction = TestLanguages.Cyrillic);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        Assert.Equal("한글로 입력하세요.", (await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 0, "abc", false))).Error);
        Assert.Null((await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 0, "가나다 라", false))).Error);
        Assert.Equal("Enter Cyrillic letters.", (await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 1, "abc", false))).Error);
        Assert.Null((await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 1, "Привет мир", false))).Error);
    }

    // The browser checks only the type of a cell with a Corrector, so a rule that fails after it fails only in C#
    [Fact]
    public async Task AnAppCanConvertInACorrector()
    {
        var sheet = new Sheet(1, 1);
        sheet.Range("A1").Configure(static c =>
        {
            c.Corrector = static x => x.Value is string text ? KanaConverter.Convert(text, KanaOption.HiraganaToKatakana | KanaOption.HankanaToKatakana) : x.Value;
            c.CharacterRestriction = JapaneseCharacters.Katakana;
        });
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        Assert.Null((await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 0, "やまだ ﾀﾛｳ", true))).Error);
        Assert.Equal("ヤマダ タロウ", sheet.GetValue(0, 0));
        Assert.Equal("ヤマダ タロウ", cut.Instance.GetEditText(0, 0));

        await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 0, "山田", true));

        Assert.Equal("山田", sheet.GetValue(0, 0));
        Assert.Equal(JapaneseTexts.Default.CharacterSets["katakana"], sheet.GetError(0, 0));
    }

    [Fact]
    public void TheBrowserGetsOnlyWhatTheSheetUses()
    {
        var plain = SheetMapBuilder.Build(new Sheet(1, 1), 24, 40, SheetValidationMode.Stay);
        Assert.Null(plain.Rules[0].Restriction);

        var sheet = new Sheet(1, 1);
        sheet.Range("A1").Configure(static c => c.CharacterRestriction = TestLanguages.Hangul);
        var map = SheetMapBuilder.Build(sheet, 24, 40, SheetValidationMode.Stay);

        Assert.Equal(TestLanguages.Hangul.Ranges, map.Rules[0].Restriction);
        Assert.Equal("한글로 입력하세요.", map.Rules[0].RestrictionMessage);
    }

    [Fact]
    public void TheDateMessageOfAnEraFormatShowsADate()
    {
        var culture = ReadingRules.Gregorian(TestLanguages.Culture("th-TH"));
        var reading = Options.ReadingFor(culture);
        var context = new InputContext(culture, Today, SheetTexts.English, reading.DateFormat, reading);

        Assert.Equal("Enter a date in the form 6/11/2569.", context.DateMessage);
    }

    [Fact]
    public void TwoSetsWithOneNameKeepTheirOwnCharacters()
    {
        var digits = new SheetCharacterSet("code", "0-9");
        var letters = new SheetCharacterSet("code", "A-Z");
        var sheet = new Sheet(1, 2);
        sheet.Range("A1").Configure(c => c.CharacterRestriction = digits);
        sheet.Range("B1").Configure(c => c.CharacterRestriction = letters);

        var map = SheetMapBuilder.Build(sheet, 24, 40, SheetValidationMode.Stay);
        var pattern = map.Patterns[map.RowPatterns[0]];

        Assert.Equal(digits.Ranges, map.Rules[pattern[0]].Restriction);
        Assert.Equal(letters.Ranges, map.Rules[pattern[1]].Restriction);
    }

    [Fact]
    public void ARegisteredSetComesBeforeABuiltInOneWithItsName()
    {
        var mine = new SheetCharacterSet("digits", "0-9-");
        var functions = new SheetFunctions();
        functions.AddCharacterSet(mine);
        var sheet = new Sheet(1, 1);
        sheet.Range("A1").Configure(c => c.CharacterRestriction = mine);
        var design = sheet.ToDesign(functions);

        Assert.Same(mine, Sheet.FromDesign(design, functions).GetSettings(0, 0).CharacterRestriction);
        Assert.Same(SheetCharacters.Digits, Sheet.FromDesign(design).GetSettings(0, 0).CharacterRestriction);
    }

    [Fact]
    public void AReversedRangeIsAnError()
    {
        Assert.Throws<ArgumentException>(() => new SheetCharacterSet("code", "A-Z0-9_-."));
        Assert.Throws<ArgumentException>(() => new SheetCharacterMap("z-a", "-"));
        Assert.True(new SheetCharacterSet("code", "A-Z0-9_.-").Contains('-'));
    }

    [Fact]
    public void ADesignKeepsAddedSetsByName()
    {
        var functions = new SheetFunctions();
        functions.AddCharacterSet(TestLanguages.Hangul);
        var sheet = new Sheet(1, 1);
        sheet.Range("A1").Configure(static c => c.CharacterRestriction = TestLanguages.Hangul);

        var json = SheetDesignJson.Write(sheet.ToDesign());
        var copy = Sheet.FromDesign(SheetDesignJson.Read(json), functions);

        Assert.Contains("\"hangul\"", json, StringComparison.Ordinal);
        Assert.Same(TestLanguages.Hangul, copy.GetSettings(0, 0).CharacterRestriction);
        Assert.Throws<InvalidOperationException>(() => Sheet.FromDesign(SheetDesignJson.Read(json)));
        Assert.Throws<KeyNotFoundException>(() => Sheet.FromDesign(SheetDesignJson.Read(json), new SheetFunctions()));
    }

    // The browser tests read this file; run the tests with MUSSELSHEET_UPDATE_FIXTURES=1 to write it again
    [Fact]
    public void TheBrowserFixtureIsWhatTheOptionsProduce()
    {
        var sets = new[] { SheetCharacters.Fullwidth, SheetCharacters.Halfwidth, SheetCharacters.Alphanumeric, SheetCharacters.Digits, JapaneseCharacters.Hiragana, JapaneseCharacters.Katakana, JapaneseCharacters.HalfwidthKatakana };
        var root = new JsonObject();
        foreach (var name in new[] { "ja-JP", "zh-TW", "th-TH", "ko-KR", "ar-SA", "en-US", "fr-FR", "ru-RU" })
        {
            var culture = ReadingRules.Gregorian(TestLanguages.Culture(name));
            root[name] = JsonSerializer.SerializeToNode(SheetMapBuilder.Reading(Options.ReadingFor(culture)), SheetScriptJsonContext.Default.ReadingInfo);
        }

        var setNodes = new JsonObject();
        foreach (var set in sets)
        {
            setNodes[set.Name] = new JsonArray([.. set.Ranges.Select(static x => (JsonNode?)JsonValue.Create(x))]);
        }

        root["sets"] = setNodes;

        var dates = new[] { new DateOnly(2025, 1, 5), new DateOnly(2025, 5, 5), new DateOnly(2025, 11, 5) };
        var named = TestLanguages.Options();
        named.Cultures[string.Empty].EditDateFormat = "d MMMM yyyy";
        var editNames = new JsonObject();
        foreach (var name in new[] { "en-US", "fr-FR", "es-ES", "ca-ES", "ru-RU", "pl-PL", "el-GR" })
        {
            var culture = ReadingRules.Gregorian(TestLanguages.Culture(name));
            var months = SheetMapBuilder.Reading(named.ReadingFor(culture)).Months!;
            var texts = new JsonObject();
            foreach (var format in new[] { "d MMMM yyyy", "MMMM yyyy", "d MMM yyyy", "MMM d, yyyy", "MMMM dd, yyyy", "MMMM 'de' yyyy", "dd.MMM" })
            {
                texts[format] = new JsonArray([.. dates.Select(x => (JsonNode?)JsonValue.Create(x.ToString(format, culture)))]);
            }

            editNames[name] = new JsonObject
            {
                ["months"] = new JsonArray([.. months.Select(static x => (JsonNode?)new JsonArray([.. x.Select(static y => (JsonNode?)JsonValue.Create(y))]))]),
                ["texts"] = texts
            };
        }

        root["editDates"] = new JsonArray([.. dates.Select(static x => (JsonNode?)JsonValue.Create(x.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))]);
        root["editNames"] = editNames;

        var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        var path = Path.Combine(TestPaths.Root, "MusselSheet.Tests", "js", "languages.json");
        if (Environment.GetEnvironmentVariable("MUSSELSHEET_UPDATE_FIXTURES") == "1")
        {
            File.WriteAllText(path, json.Replace("\n", "\r\n", StringComparison.Ordinal));
        }

        Assert.Equal(json, File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    private static TimeOnly? ReadTime(string culture, string text)
    {
        var info = ReadingRules.Gregorian(TestLanguages.Culture(culture));
        var reading = Options.ReadingFor(info);
        var context = new InputContext(info, Today, SheetTexts.English, info.DateTimeFormat.ShortDatePattern, reading);
        var settings = new ResolvedCellSettings { Kind = CellKind.Time };
        return CellInput.TryConvert(CellInput.Normalize(text, settings, reading), settings, context, out var value, out _) ? value as TimeOnly? : null;
    }

    private static DateOnly? ReadDate(string culture, string text)
    {
        var info = ReadingRules.Gregorian(TestLanguages.Culture(culture));
        var reading = Options.ReadingFor(info);
        var context = new InputContext(info, Today, SheetTexts.English, info.DateTimeFormat.ShortDatePattern, reading);
        var settings = new ResolvedCellSettings { Kind = CellKind.Date };
        return CellInput.TryConvert(CellInput.Normalize(text, settings, reading), settings, context, out var value, out _) ? value as DateOnly? : null;
    }
}
