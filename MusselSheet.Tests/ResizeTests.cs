namespace MusselSheet;

using System.Text.Json;

using MusselSheet.Internal;

public sealed class ResizeTests : BunitContext
{
    public ResizeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task ResizingAColumnWritesItsWidth()
    {
        var sheet = new Sheet(2, 3);
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);

        await Resize(cut, Axis.Column, 1, 1, 1, 150);

        Assert.Equal([null, 150, null], sheet.Columns.Select(static x => x.Width));
        Assert.Equal([SheetChangeKind.Layout], kinds);
        Assert.Contains("grid-template-columns: 100px 150px 100px}", cut.Find("style").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResizingARowWritesItsHeight()
    {
        var sheet = new Sheet(3, 2);
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);

        await Resize(cut, Axis.Row, 1, 1, 1, 40);

        Assert.Equal([null, 40, null], sheet.Rows.Select(static x => x.Height));
        Assert.Equal([SheetChangeKind.Layout], kinds);
        Assert.Contains("height:40px", cut.Find(".mussel-sheet-row[data-r=\"1\"]").GetAttribute("style"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeveralLinesTakeOneSizeInOneStep(bool rows)
    {
        var axis = rows ? Axis.Row : Axis.Column;
        var sheet = new Sheet(4, 4);
        var lines = Lines(sheet, axis);
        lines[1].Size = 60;
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);

        await Resize(cut, axis, 0, 2, 1, 80);
        var resized = lines.Select(static x => x.Size).ToArray();
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        var undone = lines.Select(static x => x.Size).ToArray();
        await cut.InvokeAsync(cut.Instance.RedoAsync);

        Assert.Equal([80, 80, 80, null], resized);
        Assert.Equal([null, 60, null, null], undone);
        Assert.Equal(resized, lines.Select(static x => x.Size));
        Assert.Equal([SheetChangeKind.Layout, SheetChangeKind.Layout, SheetChangeKind.Layout], kinds);
        Assert.False(cut.Instance.CanRedo);
    }

    [Fact]
    public async Task AColumnThatHasTheWidthAlreadyKeepsFollowingTheDefault()
    {
        var sheet = new Sheet(1, 2);
        sheet.Columns[1].Width = 60;
        var cut = RenderSheet(sheet);

        await Resize(cut, Axis.Column, 0, 1, 1, 100);

        Assert.Equal([null, 100], sheet.Columns.Select(static x => x.Width));
    }

    [Fact]
    public async Task TheSameSizeIsNotRecorded()
    {
        var sheet = new Sheet(1, 1);
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);

        await Resize(cut, Axis.Column, 0, 0, 0, 100);

        Assert.Empty(kinds);
        Assert.False(cut.Instance.CanUndo);
    }

    [Theory]
    [InlineData(false, 100, 5, 24)]
    [InlineData(false, 10, 5, 10)]
    [InlineData(false, 10, 12, 12)]
    [InlineData(false, 100, 5000, 5000)]
    [InlineData(true, 24, 1, 16)]
    [InlineData(true, 8, 1, 8)]
    public async Task TheMinimumIsTheSmallerOfTheFixedOneAndTheSizeBefore(bool rows, int before, int size, int expected)
    {
        var axis = rows ? Axis.Row : Axis.Column;
        var sheet = new Sheet(1, 1);
        var line = Lines(sheet, axis)[0];
        line.Size = before;
        var cut = RenderSheet(sheet);

        await Resize(cut, axis, 0, 0, 0, size);

        Assert.Equal(expected, line.ActualSize);
    }

    [Fact]
    public async Task SeveralColumnsTakeTheWidthTheMinimumLeavesForTheDraggedOne()
    {
        var sheet = new Sheet(1, 3);
        sheet.Columns[0].Width = 10;
        var cut = RenderSheet(sheet);

        await Resize(cut, Axis.Column, 0, 2, 1, 5);

        Assert.Equal([24, 24, 24], sheet.Columns.Select(static x => x.Width));
    }

    [Fact]
    public async Task ResizingNeedsItsParameter()
    {
        var sheet = new Sheet(2, 2);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowResizeRows, true));

        await Resize(cut, Axis.Column, 0, 0, 0, 150);
        await Resize(cut, Axis.Row, 0, 0, 0, 40);

        Assert.Null(sheet.Columns[0].Width);
        Assert.Equal(40, sheet.Rows[0].Height);
    }

    [Fact]
    public async Task UndoingASizeKeepsTheSelection()
    {
        var sheet = new Sheet(2, 2);
        var cut = RenderSheet(sheet);
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 0, "x", true));
        await Resize(cut, Axis.Column, 1, 1, 1, 150);
        await Resize(cut, Axis.Row, 1, 1, 1, 40);

        var row = await cut.InvokeAsync(cut.Instance.UndoAsync);
        var column = await cut.InvokeAsync(() => cut.Instance.UndoFromScriptAsync(false));
        var selections = JSInterop.Invocations["setSelection"].Count;
        var cell = await cut.InvokeAsync(() => cut.Instance.UndoFromScriptAsync(false));

        int[] expected = [0, 0, 0, 0];
        Assert.True(row);
        Assert.Null(sheet.Rows[1].Height);
        Assert.Null(column);
        Assert.Null(sheet.Columns[1].Width);
        Assert.Equal(0, selections);
        Assert.Equal(expected, cell);
        Assert.Null(sheet.GetValue(0, 0));
    }

    [Fact]
    public async Task UndoingASizeFollowsTheColumnsAndSkipsOnesThatAreGone()
    {
        var sheet = new Sheet(1, 3);
        var (first, second) = (sheet.Columns[0], sheet.Columns[1]);
        var cut = RenderSheet(sheet);
        await Resize(cut, Axis.Column, 0, 1, 0, 150);
        await Resize(cut, Axis.Column, 0, 0, 0, 200);
        await cut.InvokeAsync(() => sheet.InsertColumns(1, 1));
        await cut.InvokeAsync(() => sheet.DeleteColumns(0, 1));

        var gone = await cut.InvokeAsync(cut.Instance.UndoAsync);
        var left = await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.False(gone);
        Assert.True(left);
        Assert.Equal(200, first.Width);
        Assert.Same(second, sheet.Columns[1]);
        Assert.Null(second.Width);
    }

    [Fact]
    public async Task EveryViewOfTheSheetShowsTheNewWidth()
    {
        var sheet = new Sheet(1, 2);
        var cut = RenderSheet(sheet);
        var other = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        await Resize(cut, Axis.Column, 0, 0, 0, 150);

        await other.WaitForAssertionAsync(() => Assert.Contains("grid-template-columns: 150px 100px}", other.Find("style").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheBrowserHasTheNewMapWhenTheCallReturns()
    {
        var sheet = new Sheet(1, 2);
        var cut = RenderSheet(sheet);
        var bridge = new SheetScriptBridge(cut.Instance);

        await cut.InvokeAsync(() => bridge.ResizeAsync("col", 1, 1, 1, 150, cut.Instance.ShiftLog.Version));

        var map = (JsonElement)JSInterop.Invocations["setMap"][^1].Arguments[0]!;
        Assert.Equal([100, 150], map.GetProperty("columnWidths").EnumerateArray().Select(static x => x.GetInt32()));
    }

    [Fact]
    public async Task ACallFromBeforeTheAppChangedTheSheetResizesTheSameLines()
    {
        var map = JSInterop.SetupModule("./_content/MusselSheet/MusselSheet.js").SetupModule("attach", static _ => true).SetupVoid("setMap", static _ => true);
        var sheet = new Sheet(3, 3);
        var (column, row) = (sheet.Columns[1], sheet.Rows[2]);
        var cut = RenderSheet(sheet);
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() =>
        {
            sheet.InsertColumns(0, 1);
            sheet.DeleteRows(0, 1);
            var calls = Task.WhenAll(bridge.ResizeAsync("col", 1, 1, 1, 150, version), bridge.ResizeAsync("row", 2, 2, 2, 40, version), bridge.ResizeAsync("row", 0, 0, 0, 60, version));
            map.SetVoidResult();
            return calls;
        });

        Assert.Equal(150, column.Width);
        Assert.Equal(40, row.Height);
        Assert.Equal([null, null, 150, null], sheet.Columns.Select(static x => x.Width));
        Assert.Equal([null, 40], sheet.Rows.Select(static x => x.Height));
    }

    [Fact]
    public async Task ALineThatIsNotInTheSheetIsLeftAlone()
    {
        var sheet = new Sheet(2, 2);
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);

        await Resize(cut, Axis.Column, 2, 2, 2, 150);
        await Resize(cut, Axis.Row, 1, 5, 1, 40);

        Assert.Equal([null, 40], sheet.Rows.Select(static x => x.Height));
        Assert.Equal([SheetChangeKind.Layout], kinds);
    }

    private static List<SheetChangeKind> Record(Sheet sheet)
    {
        var kinds = new List<SheetChangeKind>();
        sheet.Changed += (_, e) => kinds.Add(e.Kind);
        return kinds;
    }

    private static IReadOnlyList<ISizedLine> Lines(Sheet sheet, Axis axis) => axis == Axis.Row ? sheet.Rows : sheet.Columns;

    private static Task Resize(IRenderedComponent<MusselSheetView> cut, Axis axis, int first, int last, int index, int size) =>
        cut.InvokeAsync(() => cut.Instance.ResizeAsync(axis, first, last, index, size));

    private IRenderedComponent<MusselSheetView> RenderSheet(Sheet sheet) =>
        Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowResizeColumns, true).Add(x => x.AllowResizeRows, true));
}
