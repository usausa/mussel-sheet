namespace MusselSheet;

using MusselSheet.Internal;

public sealed class ListItemTests : BunitContext
{
    public ListItemTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Theory]
    [InlineData(CellKind.List)]
    [InlineData(CellKind.AutoComplete)]
    public async Task AnUnchangedTextKeepsTheValueOfTheCell(CellKind kind)
    {
        var (sheet, cut) = NameSheet(kind);
        sheet.SetValue(0, 0, "102");
        sheet.SetValue(1, 0, "10");
        sheet.SetValue(2, 0, 103);

        for (var r = 0; r < 3; r++)
        {
            var (row, text) = (r, sheet.GetEditText(r, 0));
            Assert.True((await cut.InvokeAsync(() => cut.Instance.CommitAsync(row, 0, text, false))).Ok);
        }

        Assert.Equal([["102"], ["10"], [103]], sheet.Range("A1:A3").GetValues());
        Assert.False(cut.Instance.CanUndo);
    }

    [Theory]
    [InlineData(CellKind.List)]
    [InlineData(CellKind.AutoComplete)]
    public async Task ATypedTextTakesTheFirstItemThatShowsItAndAPickedItemItsOwnValue(CellKind kind)
    {
        var (sheet, cut) = NameSheet(kind);
        var bridge = new SheetScriptBridge(cut.Instance);

        await Commit(0, "田中", null);
        await Commit(1, "田中", "102");
        await Commit(2, "10", null);
        await Commit(3, "102", null);
        await cut.InvokeAsync(() => cut.Instance.PasteTextAsync(new CellRange(4, 0, 4, 0), "田中"));

        Assert.Equal([["101"], ["102"], ["8"], ["102"], ["101"]], sheet.Range("A1:A5").GetValues());
        Assert.Equal("102", await cut.InvokeAsync(() => bridge.GetItemAsync(1, 0, cut.Instance.ShiftLog.Version)));
        Assert.Null(await cut.InvokeAsync(() => bridge.GetItemAsync(5, 0, cut.Instance.ShiftLog.Version)));

        await Commit(3, "田中", null);
        Assert.Equal("101", sheet.GetValue(3, 0));
        await Commit(0, "田中", "102");
        Assert.Equal("102", sheet.GetValue(0, 0));
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        Assert.Equal("101", sheet.GetValue(0, 0));

        Task Commit(int row, string text, string? item) => cut.InvokeAsync(() => bridge.CommitAsync(row, 0, text, false, false, item, null, cut.Instance.ShiftLog.Version));
    }

    [Theory]
    [InlineData(CellKind.List)]
    [InlineData(CellKind.AutoComplete)]
    public async Task FillsCopyTheItemOfTheirSource(CellKind kind)
    {
        var (sheet, cut) = NameSheet(kind);
        sheet.SetValues(0, 0, [["102"], ["101"]]);

        await cut.InvokeAsync(() => cut.Instance.FillDownAsync(0, 0, 2, 0));
        var down = sheet.Range("A1:A3").GetValues();
        await cut.InvokeAsync(() => cut.Instance.FillRightAsync(0, 0, 0, 1));
        await cut.InvokeAsync(() => cut.Instance.AutoFillAsync(2, 0, 2, 0, 2, 0, 5, 0, false));

        Assert.Equal([["102"], ["102"], ["102"]], down);
        Assert.Equal("102", sheet.GetValue(0, 1));
        Assert.Equal([["102"], ["102"], ["102"]], sheet.Range("A4:A6").GetValues());
    }

    [Fact]
    public async Task AFillOfTheSelectionTakesThePickedItemOrTheItemOfTheActiveCell()
    {
        var (sheet, cut) = NameSheet(CellKind.List);
        var bridge = new SheetScriptBridge(cut.Instance);
        sheet.SetValue(1, 0, "102");

        await Fill(0, 2, "田中", 1, null);
        var active = sheet.Range("A1:A3").GetValues();
        await Fill(0, 2, "田中", 1, "101");
        var picked = sheet.Range("A1:A3").GetValues();
        await Fill(3, 5, "田中", 3, null);

        Assert.Equal([["102"], ["102"], ["102"]], active);
        Assert.Equal([["101"], ["101"], ["101"]], picked);
        Assert.Equal([["101"], ["101"], ["101"]], sheet.Range("A4:A6").GetValues());

        Task Fill(int top, int bottom, string text, int row, string? item) => cut.InvokeAsync(() => bridge.FillAsync(top, 0, bottom, 0, text, row, 0, item, null, cut.Instance.ShiftLog.Version));
    }

    [Fact]
    public async Task ValuesGivenByTheAppAreTakenAsItems()
    {
        var (sheet, _) = NameSheet(CellKind.List);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.Filling, static e => e.Values = [["102"], [10], ["103"]]));
        sheet.SetValue(0, 0, "101");

        await cut.InvokeAsync(() => cut.Instance.AutoFillAsync(0, 0, 0, 0, 0, 0, 3, 0, false));

        Assert.Equal([["102"], ["10"], ["103"]], sheet.Range("A2:A4").GetValues());
    }

    [Fact]
    public async Task AnItemOfTheSourceThatTheTargetDoesNotShowIsMatchedByItsText()
    {
        var (sheet, cut) = NameSheet(CellKind.List);
        sheet.Range("B1").Configure(static c => c.Items = [new CellListItem("102", "佐藤"), new CellListItem("7", "田中")]);
        sheet.SetValue(0, 0, "102");

        await cut.InvokeAsync(() => cut.Instance.FillRightAsync(0, 0, 0, 1));

        Assert.Equal("7", sheet.GetValue(0, 1));
    }

    private (Sheet Sheet, IRenderedComponent<MusselSheetView> Cut) NameSheet(CellKind kind)
    {
        var sheet = new Sheet(6, 2);
        sheet.Range("A:B").Configure(c =>
        {
            c.Kind = kind;
            c.Items = [new CellListItem("101", "田中"), new CellListItem("102", "田中"), new CellListItem("103", "鈴木"), new CellListItem("8", "10"), new CellListItem("10", "8")];
        });
        return (sheet, Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet)));
    }
}
