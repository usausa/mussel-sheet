namespace MusselSheet;

using System.Text.Json;

using MusselSheet.Internal;

public sealed class ScriptJsonTests
{
    [Fact]
    public void MapUsesTheNamesTheScriptReads()
    {
        var sheet = new Sheet(2, 2);
        sheet.Range("A1").Configure(static c =>
        {
            c.Kind = CellKind.List;
            c.Items = [new CellListItem("S", "Sales")];
            c.Style.Bold = true;
        });
        sheet.Range("A1:B1").Merge();

        var map = SheetScriptJson.ToElement(SheetMapBuilder.Build(sheet, 24, 40, SheetValidationMode.Stay));

        string[] names = ["rows", "columns", "headerHeight", "rowHeaderWidth", "columnWidths", "defaultRowHeight", "customRowHeights", "hiddenRows", "hiddenColumns", "rules", "patterns", "rowPatterns", "merges"];
        Assert.Equal(names, map.EnumerateObject().Select(static x => x.Name));

        var rule = map.GetProperty("rules").EnumerateArray().First(static x => x.GetProperty("kind").GetString() == "list");
        Assert.Equal("Sales", rule.GetProperty("items")[0].GetProperty("text").GetString());
        Assert.True(rule.GetProperty("font").GetProperty("bold").GetBoolean());
        Assert.False(rule.TryGetProperty("restrictionMessage", out _));
    }

    [Fact]
    public void LanguageUsesTheNamesTheScriptReads()
    {
        var culture = CultureInfo.GetCultureInfo("ja-JP");
        var reading = new MusselSheetOptions().ReadingFor(culture);
        var context = new InputContext(culture, new DateOnly(2026, 11, 8), SheetTexts.English, reading.DateFormat, reading);

        var language = SheetScriptJson.ToElement(SheetMapBuilder.Language(context, CalendarInfo.From(culture, DayOfWeek.Sunday)));

        Assert.Equal(["messages", "calendar", "reading"], language.EnumerateObject().Select(static x => x.Name));
        Assert.Equal(JsonValueKind.String, language.GetProperty("messages").GetProperty("required").ValueKind);

        string[] readingNames = ["decimal", "group", "time", "order", "editDate", "forms", "timeForms", "readings", "dateReadings", "eras", "eraFirstYear", "eraFirstYearUnit"];
        Assert.Equal(readingNames, language.GetProperty("reading").EnumerateObject().Select(static x => x.Name));

        string[] calendar = ["dayNames", "firstDay", "yearMonth", "monthNames", "abbreviatedMonthNames", "era"];
        Assert.Equal(calendar, language.GetProperty("calendar").EnumerateObject().Select(static x => x.Name));
    }

    [Fact]
    public void MonthNamesReachTheScriptOnlyWhenTheEditFormatWritesThem()
    {
        var culture = CultureInfo.GetCultureInfo("ru-RU");
        var options = new MusselSheetOptions();
        options.Cultures[string.Empty].EditDateFormat = "d MMMM yyyy";

        var months = SheetScriptJson.ToElement(SheetMapBuilder.Language(Context(options, culture), CalendarInfo.From(culture, DayOfWeek.Monday))).GetProperty("reading").GetProperty("months");
        var plain = SheetScriptJson.ToElement(SheetMapBuilder.Language(Context(new MusselSheetOptions(), culture), CalendarInfo.From(culture, DayOfWeek.Monday))).GetProperty("reading");

        Assert.Equal(4, months.GetArrayLength());
        Assert.Equal(culture.DateTimeFormat.AbbreviatedMonthNames[10], months[0][10].GetString());
        Assert.Equal(culture.DateTimeFormat.MonthNames[10], months[1][10].GetString());
        Assert.Equal(culture.DateTimeFormat.AbbreviatedMonthGenitiveNames[10], months[2][10].GetString());
        Assert.Equal(culture.DateTimeFormat.MonthGenitiveNames[10], months[3][10].GetString());
        Assert.Equal(12, months[3].GetArrayLength());
        Assert.False(plain.TryGetProperty("months", out _));
    }

    private static InputContext Context(MusselSheetOptions options, CultureInfo culture)
    {
        var reading = options.ReadingFor(culture);
        return new InputContext(culture, new DateOnly(2026, 11, 8), SheetTexts.English, reading.DateFormat, reading);
    }

    [Theory]
    [InlineData("fullwidth")]
    [InlineData("halfwidth")]
    [InlineData("hiragana")]
    [InlineData("katakana")]
    [InlineData("halfwidthKatakana")]
    [InlineData("alphanumeric")]
    [InlineData("digits")]
    public void RestrictionsReachTheScriptAsData(string name)
    {
        var sheet = new Sheet(1, 1);
        sheet["A1"].Configure(c => c.CharacterRestriction = TestLanguages.Set(name));

        var map = SheetScriptJson.ToElement(SheetMapBuilder.Build(sheet, 24, 40, SheetValidationMode.Stay));

        Assert.Contains(map.GetProperty("rules").EnumerateArray(), x => (x.GetProperty("restriction").ValueKind == JsonValueKind.Array) && (x.GetProperty("restriction").GetArrayLength() >= 2));
    }

    [Fact]
    public void MessagesKeepTheirKeys()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var reading = ReadingRules.From(culture);
        var context = new InputContext(culture, new DateOnly(2026, 11, 8), SheetTexts.English, reading.DateFormat, reading);

        var language = SheetScriptJson.ToElement(SheetMapBuilder.Language(context, CalendarInfo.From(culture, DayOfWeek.Sunday)));

        Assert.Equal(JsonValueKind.String, language.GetProperty("messages").GetProperty("calendarToday").ValueKind);
    }

    [Fact]
    public void OptionsUseTheNamesTheScriptReads()
    {
        var options = new ScriptOptionsData(
            "down",
            "move",
            true,
            "next",
            "enterTab",
            "next",
            "stop",
            "optimistic",
            true,
            false,
            true,
            false,
            false,
            false,
            false,
            true,
            false,
            true,
            false,
            24,
            16,
            true,
            "vertical",
            false,
            1,
            2,
            new Dictionary<string, string?> { ["F4"] = "edit" },
            new Dictionary<string, string?>(),
            ["cut"],
            [new ScriptItem("log", "Log")]);

        var json = SheetScriptJson.ToElement(options);

        string[] names = ["enterDirection", "readyEnter", "tabReturn", "rowEnd", "skipReadOnly", "groupEnd", "lastRowEnter", "commitMode", "autosize", "customEditor", "dayMarks", "allowInsertRows", "allowDeleteRows", "allowInsertColumns", "allowDeleteColumns", "allowResizeColumns", "allowResizeRows", "allowHideColumns", "allowHideRows", "minColumnWidth", "minRowHeight", "allowFill", "fillDirection", "autoComplete", "frozenRows", "frozenColumns", "readyKeys", "editingKeys", "hiddenMenuItems", "menuItems"];
        Assert.Equal(names, json.EnumerateObject().Select(static x => x.Name));
        Assert.Equal("edit", json.GetProperty("readyKeys").GetProperty("F4").GetString());
        Assert.Equal("cut", json.GetProperty("hiddenMenuItems")[0].GetString());
        Assert.Equal("log", json.GetProperty("menuItems")[0].GetProperty("value").GetString());
        Assert.Equal("Log", json.GetProperty("menuItems")[0].GetProperty("text").GetString());
    }

    [Fact]
    public void MeasuresUseTheNamesTheScriptReads()
    {
        var measure = new ScriptMeasure([new MeasureStyle("a", "b", "c"), new MeasureStyle("d")], [new MeasureBlock(0, 100, ["x", "y"]), new MeasureBlock(1, null, ["z"])]);

        Assert.Equal(
            """{"styles":[{"class":"a","css":"b","check":"c"},{"class":"d"}],"blocks":[{"style":0,"width":100,"texts":["x","y"]},{"style":1,"texts":["z"]}]}""",
            SheetScriptJson.ToElement(measure).GetRawText());
    }

    [Fact]
    public void ResultsUseTheNamesTheScriptReads()
    {
        Assert.False(SheetScriptJson.ToElement(new CommitResult(false, "e", true)).GetProperty("ok").GetBoolean());
        Assert.Equal("e", SheetScriptJson.ToElement(new CommitResult(false, "e", true)).GetProperty("error").GetString());
        Assert.True(SheetScriptJson.ToElement(new CommitResult(false, "e", true)).GetProperty("stored").GetBoolean());
        Assert.True(SheetScriptJson.ToElement(new CustomEditorResult(true, null)).GetProperty("closed").GetBoolean());
        Assert.Equal(4, SheetScriptJson.ToElement(new PasteResult(1, 2, 3, 4, "m")).GetProperty("right").GetInt32());
        Assert.Equal("m", SheetScriptJson.ToElement(new PasteResult(1, 2, 3, 4, "m")).GetProperty("message").GetString());
        Assert.Equal("h", SheetScriptJson.ToElement(new ClipboardText("t", "h")).GetProperty("html").GetString());
        Assert.Equal("""[null,{"label":"l","off":true,"color":"c"},{}]""", SheetScriptJson.ToElement([null, new ScriptDayMark("l", true, "c"), new ScriptDayMark(null, null, null)]).GetRawText());
    }
}
