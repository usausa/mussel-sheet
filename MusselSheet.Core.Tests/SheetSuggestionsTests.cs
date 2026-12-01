namespace MusselSheet;

public sealed class SheetSuggestionsTests
{
    [Fact]
    public async Task TheOtherValuesOfTheColumnAreSuggestedOnceInTheOrderOfTheCulture()
    {
        var sheet = Column("Osaka", "tokyo", null, "Kyoto", "TOKYO", "aomori", " ", "Nagoya");
        sheet.SetValue(0, 1, "Sapporo");

        Assert.Equal(["aomori", "Kyoto", "Osaka", "tokyo"], await SuggestAsync(sheet, 7, String.Empty));
    }

    [Fact]
    public async Task ValuesThatStartWithTheTextComeBeforeTheOthersWhateverTheCaseWidthAndSpaces()
    {
        var sheet = Column("Train fare", "Taxi", "Bus to train", "ＴＡＸＩ", "Airport train", "hotel", null);

        Assert.Equal(["Train fare", "Airport train", "Bus to train"], await SuggestAsync(sheet, 6, " ＴＲａ "));
        Assert.Equal(["Taxi"], await SuggestAsync(sheet, 6, "ta"));
    }

    [Fact]
    public async Task OnlyTheCellsThatUseTheSameFunctionAreRead()
    {
        var column = (Func<CellSuggestionContext, Task<IReadOnlyList<string>>>)Delegate.CreateDelegate(typeof(Func<CellSuggestionContext, Task<IReadOnlyList<string>>>), typeof(SheetSuggestions).GetMethod(nameof(SheetSuggestions.Column))!);
        var sheet = new Sheet(7, 1) { Culture = CultureInfo.GetCultureInfo("en-US") };
        sheet[0, 0].Configure(static c => c.Kind = CellKind.Label);
        sheet.Range("A3:A4").Configure(static c =>
        {
            c.Kind = CellKind.AutoComplete;
            c.SuggestionProvider = SheetSuggestions.Column;
        });
        sheet.Range("A5:A6").Configure(c =>
        {
            c.Kind = CellKind.AutoComplete;
            c.SuggestionProvider = column;
            c.MaxLength = 30;
        });
        sheet[6, 0].Configure(static c =>
        {
            c.Kind = CellKind.AutoComplete;
            c.SuggestionProvider = static _ => Task.FromResult<IReadOnlyList<string>>([]);
        });
        sheet.SetValues(0, 0, [["Description"], ["John"], ["Taxi"], [null], [null], [null], ["Hotel"]]);
        sheet.SetInput(4, 0, null, "Ferry", "Error");

        Assert.Equal(["Ferry", "Taxi"], await SuggestAsync(sheet, 5, String.Empty));
    }

    private static Sheet Column(params string?[] values)
    {
        var sheet = new Sheet(values.Length, 2) { Culture = CultureInfo.GetCultureInfo("en-US") };
        sheet.Range("A:A").Configure(static c =>
        {
            c.Kind = CellKind.AutoComplete;
            c.SuggestionProvider = SheetSuggestions.Column;
        });
        for (var row = 0; row < values.Length; row++)
        {
            sheet.SetValue(row, 0, values[row]);
        }

        return sheet;
    }

    private static Task<IReadOnlyList<string>> SuggestAsync(Sheet sheet, int row, string text) =>
        sheet.GetSettings(row, 0).SuggestionProvider!(new CellSuggestionContext(sheet, new CellAddress(row, 0), text, CancellationToken.None));
}
