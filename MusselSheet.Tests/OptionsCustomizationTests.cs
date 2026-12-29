namespace MusselSheet;

using MusselSheet.Internal;

public sealed class OptionsCustomizationTests : BunitContext
{
    public OptionsCustomizationTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void RegisteredDefaultsApplyUnlessTheSheetSetsTheParameter()
    {
        Services.AddMusselSheet(o =>
        {
            o.Defaults.MoveAfterReturnDirection = SheetMoveDirection.Right;
            o.Defaults.ShowGridLines = false;
            o.Defaults.UndoLimit = 10;
            o.Defaults.AutoCompleteEnabled = false;
            o.Defaults.FillDirection = SheetFillDirection.Vertical;
            o.Defaults.AllowResizeColumns = true;
            o.Defaults.AllowResizeRows = true;
            o.Defaults.AllowHideColumns = true;
            o.Defaults.AllowHideRows = true;
        });

        var plain = Render<MusselSheetView>(p => p.Add(x => x.Sheet, new Sheet(2, 2)));
        Assert.Equal(SheetMoveDirection.Right, plain.Instance.MoveAfterReturnDirection);
        Assert.False(plain.Instance.ShowGridLines);
        Assert.Equal(10, plain.Instance.UndoLimit);
        Assert.False(plain.Instance.AutoCompleteEnabled);
        Assert.Equal(SheetFillDirection.Vertical, plain.Instance.FillDirection);
        Assert.True(plain.Instance.AllowResizeColumns);
        Assert.True(plain.Instance.AllowResizeRows);
        Assert.True(plain.Instance.AllowHideColumns);
        Assert.True(plain.Instance.AllowHideRows);
        Assert.Equal(SheetValidationMode.Stay, plain.Instance.ValidationMode);

        var own = Render<MusselSheetView>(p => p.Add(x => x.Sheet, new Sheet(2, 2)).Add(x => x.MoveAfterReturnDirection, SheetMoveDirection.Down).Add(x => x.AllowResizeRows, false));
        Assert.Equal(SheetMoveDirection.Down, own.Instance.MoveAfterReturnDirection);
        Assert.True(own.Instance.AllowResizeColumns);
        Assert.False(own.Instance.AllowResizeRows);
        Assert.False(own.Instance.ShowGridLines);
    }

    [Theory]
    [InlineData("ctrl+d", "Ctrl+D")]
    [InlineData("shift+ctrl+enter", "Ctrl+Shift+ENTER")]
    [InlineData("f4", "F4")]
    [InlineData("Alt+arrowdown", "Alt+ARROWDOWN")]
    [InlineData("space", "SPACE")]
    [InlineData("Ctrl+Pause", "Ctrl+PAUSE")]
    [InlineData("ctrl+pause", "Ctrl+PAUSE")]
    [InlineData("f13", "F13")]
    [InlineData("Ctrl+;", "Ctrl+;")]
    [InlineData("Control+D", "Ctrl+D")]
    [InlineData("Meta+Shift+z", "Ctrl+Shift+Z")]
    [InlineData("cmd+d", "Ctrl+D")]
    [InlineData("Hyper+D", "Hyper+D")]
    [InlineData("Ctrl++", "Ctrl++")]
    [InlineData("ctrl+shift++", "Ctrl+Shift++")]
    [InlineData("+", "+")]
    [InlineData("Ctrl+", "Ctrl++")]
    [InlineData("ctrl+ß", "Ctrl+ß")]
    public void KeysAreWrittenTheSameWayAsTheScript(string combo, string expected)
    {
        Assert.Equal(expected, KeyCombo.Normalize(combo));
    }

    [Fact]
    public void TheSameKeyWrittenTwiceKeepsTheLastCommand()
    {
        var keys = KeyCombo.NormalizeAll(new Dictionary<string, string?> { ["Ctrl+Shift+K"] = "FillDown", ["shift+ctrl+k"] = "FillRight" });

        Assert.Equal("FillRight", Assert.Single(keys, static x => x.Key == "Ctrl+Shift+K").Value);
    }

    [Fact]
    public async Task MenuItemClickReachesTheApp()
    {
        Services.AddMusselSheet(o => o.Menu.Items.Add(new SheetMenuItem { Name = "note", Text = "Note", Texts = { ["ja"] = "メモ" } }));
        SheetMenuItemClickedEventArgs? clicked = null;
        var sheet = new Sheet(3, 3);
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.MenuItemClicked, e => clicked = e));

        await cut.InvokeAsync(() => cut.Instance.OnMenuItemAsync("note", 0, 0, 1, 2, 1, 1));

        Assert.NotNull(clicked);
        Assert.Equal("note", clicked.Name);
        Assert.Equal(new CellRange(0, 0, 1, 2), clicked.Selection);
        Assert.Equal(new CellAddress(1, 1), clicked.ActiveCell);
        Assert.Same(sheet, clicked.Sheet);

        Assert.Equal("メモ", new SheetMenuItem { Name = "x", Text = "X", Texts = { ["ja"] = "メモ" } }.TextFor(CultureInfo.GetCultureInfo("ja-JP")));
        Assert.Equal("X", new SheetMenuItem { Name = "x", Text = "X" }.TextFor(CultureInfo.GetCultureInfo("ja-JP")));
    }
}
