namespace MusselSheet;

using System.Text.Json;

using MusselSheet.Internal;

public sealed class FitTests : BunitContext
{
    private readonly BunitJSModuleInterop script;

    private readonly Measuring measuring = new();

    public FitTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        script = JSInterop.SetupModule("./_content/MusselSheet/MusselSheet.js").SetupModule("attach", static _ => true);
        script.AddInvocationHandler(measuring);
    }

    [Fact]
    public async Task AColumnTakesTheWidthOfItsWidestTextOrItsHeader()
    {
        var sheet = new Sheet(3, 2);
        sheet.Columns[0].Header = "Item";
        sheet["A1"].Configure(static c => c.Style.Bold = true);
        Write(sheet, "A1", "bold");
        Write(sheet, "A2", "plain");
        Write(sheet, "A3", "other");
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);
        Answer(61, 75, 40);

        await Fit(cut, Axis.Column, 0, 0);

        Assert.Equal(["mussel-sheet-cell mussel-sheet-b: bold", "mussel-sheet-cell: plain, other", "mussel-sheet-colhead-cell: Item"], Asked());
        Assert.Equal([75, null], sheet.Columns.Select(static x => x.Width));
        Assert.Equal([SheetChangeKind.Layout], kinds);
    }

    [Fact]
    public async Task ARowTakesTheHeightOfItsTallestCell()
    {
        var sheet = new Sheet(2, 5);
        sheet["B1"].Configure(static c => c.WrapText = true);
        sheet["C1"].Configure(static c => c.Style.FontSize = 20);
        sheet.Columns[1].Width = 60;
        Write(sheet, "A1", "one line");
        Write(sheet, "B1", "several lines");
        Write(sheet, "C1", "large");
        Write(sheet, "D1", "one more line");
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);
        Answer(20, 58, 29);

        await Fit(cut, Axis.Row, 0, 0);

        Assert.Equal(["mussel-sheet-cell: 0", "mussel-sheet-cell mussel-sheet-ml 60px: several lines", "mussel-sheet-cell fs20: 0"], Asked());
        Assert.Equal([58, null], sheet.Rows.Select(static x => x.Height));
        Assert.Equal([SheetChangeKind.Layout], kinds);
    }

    [Fact]
    public async Task ARowOfOneLineGoesBackToTheDefaultHeight()
    {
        var sheet = new Sheet(3, 1);
        (sheet.Rows[0].Height, sheet.Rows[1].Height) = (60, 16);
        Write(sheet, "A1", "a");
        Write(sheet, "A2", "b");
        Write(sheet, "A3", "c");
        var cut = RenderSheet(sheet);
        Answer(20);

        await Fit(cut, Axis.Row, 0, 2);

        Assert.Equal(["mussel-sheet-cell: 0"], Asked());
        Assert.Equal([24, 24, null], sheet.Rows.Select(static x => x.Height));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeveralLinesFitTheirOwnContentsInOneStep(bool rows)
    {
        var axis = rows ? Axis.Row : Axis.Column;
        var sheet = new Sheet(3, 3);
        sheet.Range(new CellRange(0, 0, 2, 2)).Configure(static c => c.WrapText = true);
        Write(sheet, "A1", "a");
        Write(sheet, "B2", "b");
        Write(sheet, "C3", "c");
        var lines = Lines(sheet, axis);
        lines[1].Size = 60;
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);
        measuring.Size = static text => 40 + (10 * (text[0] - 'a'));

        await Fit(cut, axis, 0, 2);
        var fitted = lines.Select(static x => x.Size).ToArray();
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        var undone = lines.Select(static x => x.Size).ToArray();
        await cut.InvokeAsync(cut.Instance.RedoAsync);

        Assert.Equal([40, 50, 60], fitted);
        Assert.Equal([null, 60, null], undone);
        Assert.Equal(fitted, lines.Select(static x => x.Size));
        Assert.Equal([SheetChangeKind.Layout, SheetChangeKind.Layout, SheetChangeKind.Layout], kinds);
        Assert.False(cut.Instance.CanRedo);
    }

    [Fact]
    public async Task ALineWithNothingToMeasureKeepsItsSize()
    {
        var sheet = new Sheet(2, 2);
        (sheet.Rows[0].Height, sheet.Columns[0].Width) = (60, 200);
        var cut = RenderSheet(sheet);

        await Fit(cut, Axis.Column, 0, 1);
        await Fit(cut, Axis.Row, 0, 1);

        Assert.Empty(script.Invocations["measure"]);
        Assert.Equal((60, 200), (sheet.Rows[0].Height, sheet.Columns[0].Width));
        Assert.False(cut.Instance.CanUndo);
    }

    [Fact]
    public async Task TheHeaderTheAppSetsIsMeasuredInAnEmptyColumn()
    {
        var sheet = new Sheet(2, 1);
        sheet.Columns[0].Header = "Quantity";
        var cut = RenderSheet(sheet);
        Answer(58);

        await Fit(cut, Axis.Column, 0, 0);

        Assert.Equal(["mussel-sheet-colhead-cell: Quantity"], Asked());
        Assert.Equal(58, sheet.Columns[0].Width);
    }

    [Fact]
    public async Task CellsWithoutTextOfTheirOwnAreNotMeasured()
    {
        var sheet = new Sheet(4, 4);
        sheet["A2"].Configure(static c => c.Kind = CellKind.Custom);
        sheet.Range("A3:B3").Merge();
        sheet.Range("C1:C2").Merge();
        (sheet.Rows[3].Height, sheet.Columns[3].Width) = (0, 0);
        Write(sheet, "A1", "shown");
        Write(sheet, "A2", "custom");
        Write(sheet, "A3", "merged");
        Write(sheet, "A4", "row without a height");
        Write(sheet, "C1", "merged");
        Write(sheet, "D1", "column without a width");
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowResizeColumns, true)
            .Add(x => x.AllowResizeRows, true)
            .Add(x => x.CustomDisplay, static _ => static builder => builder.AddContent(0, "custom")));

        await Fit(cut, Axis.Column, 0, 0);
        await Fit(cut, Axis.Row, 0, 2);

        Assert.Equal(["mussel-sheet-cell: shown", "mussel-sheet-colhead-cell: A"], Asked());
        Assert.Equal(["mussel-sheet-cell: 0"], Asked(1));
        Assert.Equal([50, null, null, 0], sheet.Rows.Select(static x => x.Height));
    }

    [Fact]
    public async Task ACellAndAHeaderNextToAHiddenColumnAreMeasuredWithTheLinesTheyDraw()
    {
        var sheet = new Sheet(1, 3);
        sheet["B1"].Configure(static c => c.Style.Borders.Right = CellBorder.Thick);
        sheet.Columns[1].Hidden = true;
        Write(sheet, "A1", "text");
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowResizeColumns, true).Add(x => x.AllowHideColumns, true));

        await Fit(cut, Axis.Column, 0, 0);

        Assert.Equal(["mussel-sheet-cell mussel-sheet-br-thick: text", "mussel-sheet-colhead-cell mussel-sheet-hidden-after: A"], Asked());
    }

    [Fact]
    public async Task FittingWhileAnUndoHoldsTheDrawingDoesNotUseTheOldLayout()
    {
        var sheet = new Sheet(2, 2);
        sheet.Columns[1].Hidden = true;
        Write(sheet, "A1", "text");
        var cut = RenderSheet(sheet);
        await cut.InvokeAsync(() => cut.Instance.ClearAsync(0, 0));
        cut.Render(p => p.Add(x => x.CellCommitted, async _ =>
        {
            sheet.InsertColumns(2, 2);
            sheet.SetValue(0, 3, "added");
            await cut.Instance.FitAsync(Axis.Column, 3, 3).ConfigureAwait(true);
        }));

        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.Equal(["mussel-sheet-cell: added", "mussel-sheet-colhead-cell: D"], Asked());
    }

    [Fact]
    public async Task ACheckBoxIsMeasuredAsItsBoxOrItsText()
    {
        var sheet = new Sheet(2, 2);
        sheet.Range("A:B").Configure(static c => c.Kind = CellKind.Checkbox);
        sheet.Range("B:B").Configure(static c =>
        {
            c.CheckedText = "Yes";
            c.UncheckedText = "Not yet";
        });
        sheet.SetValue(0, 0, true);
        sheet.SetValue(0, 1, true);
        var cut = RenderSheet(sheet);

        await Fit(cut, Axis.Column, 0, 1);

        Assert.Equal(
            [
                "mussel-sheet-cell mussel-sheet-ha-c [mussel-sheet-cb]: \u2611, \u2610",
                "mussel-sheet-colhead-cell: A",
                "mussel-sheet-cell mussel-sheet-ha-c [mussel-sheet-ct]: Yes, Not yet",
                "mussel-sheet-colhead-cell: B"
            ],
            Asked());
    }

    [Fact]
    public async Task AStyleByValueIsMeasuredWithItsFontOnly()
    {
        var sheet = new Sheet(4, 1);
        sheet.Range("A:A").Configure(static c => c.StyleProvider = static x => x.Value switch
        {
            "color" => new CellStyle { FontColor = "red", FillColor = "blue", Underline = true },
            "large" => new CellStyle { FontSize = 20, FontColor = "red" },
            "class" => new CellStyle { CssClass = " wide " },
            _ => null
        });
        Write(sheet, "A1", "plain");
        Write(sheet, "A2", "color");
        Write(sheet, "A3", "large");
        Write(sheet, "A4", "class");
        var cut = RenderSheet(sheet);

        await Fit(cut, Axis.Column, 0, 0);

        Assert.Equal(["mussel-sheet-cell: plain, color", "mussel-sheet-cell {font-size:20px;}: large", "mussel-sheet-cell wide: class", "mussel-sheet-colhead-cell: A"], Asked());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACellIsMeasuredWithItsBorders(bool rows)
    {
        var sheet = new Sheet(2, 2);
        sheet.Range("A1:B2").Configure(static c =>
        {
            c.WrapText = true;
            c.Style.Borders = CellBorders.All(new CellBorder(BorderLineStyle.Thick));
        });
        Write(sheet, "A1", "x");
        Write(sheet, "B2", "x");
        var cut = RenderSheet(sheet);

        await Fit(cut, rows ? Axis.Row : Axis.Column, 0, 1);

        Assert.Equal(cut.FindAll(".mussel-sheet-cell").Where(static x => x.TextContent == "x").Select(x => $"{x.ClassName}{(rows ? " 100px" : string.Empty)}: x"), Asked().Where(static x => x[^1] == 'x'));
    }

    [Fact]
    public async Task FittingIsBoundByTheMinimumAndTheSizeBefore()
    {
        var sheet = new Sheet(1, 2);
        sheet.Columns[1].Width = 10;
        Write(sheet, "A1", "i");
        Write(sheet, "B1", "i");
        var cut = RenderSheet(sheet);
        measuring.Size = static _ => 12;

        await Fit(cut, Axis.Column, 0, 1);

        Assert.Equal([24, 12], sheet.Columns.Select(static x => x.Width));
    }

    [Fact]
    public async Task TheSameSizeIsNotRecorded()
    {
        var sheet = new Sheet(1, 1);
        Write(sheet, "A1", "a");
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);
        measuring.Size = static _ => 100;

        await Fit(cut, Axis.Column, 0, 0);

        Assert.Null(sheet.Columns[0].Width);
        Assert.Empty(kinds);
        Assert.False(cut.Instance.CanUndo);
    }

    [Fact]
    public async Task ASheetThatIsNotShownKeepsItsSizes()
    {
        var sheet = new Sheet(1, 1);
        Write(sheet, "A1", "a");
        var cut = RenderSheet(sheet);
        measuring.Size = static _ => 0;

        await Fit(cut, Axis.Column, 0, 0);

        Assert.Null(sheet.Columns[0].Width);
    }

    [Fact]
    public async Task FittingNeedsItsParameter()
    {
        var sheet = new Sheet(1, 1);
        Write(sheet, "A1", "a");
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowResizeColumns, true));

        await Fit(cut, Axis.Row, 0, 0);
        await Fit(cut, Axis.Column, 0, 0);

        Assert.Null(sheet.Rows[0].Height);
        Assert.Equal(50, sheet.Columns[0].Width);
    }

    [Fact]
    public async Task AColumnDeletedWhileTheBrowserMeasuresIsLeftAlone()
    {
        var sheet = new Sheet(1, 3);
        var (first, second) = (sheet.Columns[0], sheet.Columns[1]);
        Write(sheet, "A1", "a");
        Write(sheet, "B1", "b");
        var cut = RenderSheet(sheet);
        var measure = script.Setup<int[]>("measure", static _ => true);

        var fit = Fit(cut, Axis.Column, 0, 1);
        await cut.InvokeAsync(() => sheet.DeleteColumns(0, 1));
        measure.SetResult([50, 20, 70, 20]);
        await fit.ConfigureAwait(true);

        Assert.Null(first.Width);
        Assert.Equal(70, second.Width);
        Assert.Equal([70, null], sheet.Columns.Select(static x => x.Width));
    }

    [Fact]
    public async Task NothingChangesAfterTheViewIsGone()
    {
        var sheet = new Sheet(1, 1);
        Write(sheet, "A1", "a");
        var cut = RenderSheet(sheet);
        var measure = script.Setup<int[]>("measure", static _ => true);

        var fit = Fit(cut, Axis.Column, 0, 0);
        await cut.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());
        measure.SetResult([50, 20]);
        await fit.ConfigureAwait(true);

        Assert.Null(sheet.Columns[0].Width);
    }

    [Fact]
    public async Task ManyTextsAreMeasuredInParts()
    {
        var sheet = new Sheet(2001, 1);
        sheet.Range("A:A").Configure(static c => c.WrapText = true);
        for (var row = 0; row < sheet.RowCount; row++)
        {
            sheet.SetValue(row, 0, row.ToString(CultureInfo.InvariantCulture));
        }

        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowResizeRows, true).Add(x => x.Height, "200px"));
        measuring.Size = static text => 30 + Int32.Parse(text, CultureInfo.InvariantCulture);

        await Fit(cut, Axis.Row, 0, 2000);

        Assert.Equal([2000, 1], script.Invocations["measure"].Select(static x => ((JsonElement)x.Arguments[1]!).GetProperty("blocks").GetArrayLength()));
        Assert.Equal(Enumerable.Range(30, 2001), sheet.Rows.Select(static x => x.ActualHeight));
    }

    [Fact]
    public async Task ACallFromBeforeTheAppChangedTheSheetFitsTheSameLines()
    {
        var map = script.SetupVoid("setMap", static _ => true);
        var sheet = new Sheet(3, 3);
        var (column, row) = (sheet.Columns[1], sheet.Rows[2]);
        Write(sheet, "B3", "a");
        var cut = RenderSheet(sheet);
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() =>
        {
            sheet.InsertColumns(0, 1);
            sheet.DeleteRows(0, 1);
            var calls = Task.WhenAll(bridge.FitAsync("col", 1, 1, version), bridge.FitAsync("row", 2, 2, version), bridge.FitAsync("row", 0, 0, version));
            map.SetVoidResult();
            return calls;
        });

        Assert.Equal((50, 50), (column.Width, row.Height));
        Assert.Equal([null, null, 50, null], sheet.Columns.Select(static x => x.Width));
        Assert.Equal([null, 50], sheet.Rows.Select(static x => x.Height));
    }

    [Fact]
    public void TheTwentyLongestTextsAreKept()
    {
        var texts = new LongestTexts();
        for (var i = 1; i <= 30; i++)
        {
            texts.Add(Cell(new string('a', i)));
            texts.Add(Cell(new string('a', i)));
        }

        texts.Add(Cell(new string('\u6F22', 16)));
        texts.Add(Cell(new string('\u6F22', 6)));

        Assert.Equal([.. Enumerable.Range(12, 19).Select(static x => new string('a', x)), new string('\u6F22', 16)], texts.Cells.Select(static x => x.Text).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AWrappedTextIsAsLongAsItsLongestLine()
    {
        var texts = new LongestTexts();
        for (var i = 0; i < 20; i++)
        {
            texts.Add(Cell($"{i:D5}"));
        }

        texts.Add(Cell("aaaa\nbbbb\ncccc", true));
        texts.Add(Cell("aaaa\nbbbbbb\ncccc", true));

        Assert.Equal(["aaaa\nbbbbbb\ncccc"], texts.Cells.Select(static x => x.Text).Where(static x => x.Contains('\n', StringComparison.Ordinal)));
    }

    private static MeasureCell Cell(string text, bool wraps = false)
    {
        var sheet = new Sheet(1, 1);
        sheet["A1"].Configure(c => c.WrapText = wraps);
        return new MeasureCell(0, 0, sheet.GetSettings(0, 0), text, null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            measuring.Dispose();
        }

        base.Dispose(disposing);
    }

    private static void Write(Sheet sheet, string address, string value)
    {
        var cell = CellAddress.Parse(address);
        sheet.SetValue(cell.Row, cell.Column, value);
    }

    private static List<SheetChangeKind> Record(Sheet sheet)
    {
        var kinds = new List<SheetChangeKind>();
        sheet.Changed += (_, e) => kinds.Add(e.Kind);
        return kinds;
    }

    private static IReadOnlyList<ISizedLine> Lines(Sheet sheet, Axis axis) => axis == Axis.Row ? sheet.Rows : sheet.Columns;

    private static Task Fit(IRenderedComponent<MusselSheetView> cut, Axis axis, int first, int last) =>
        cut.InvokeAsync(() => cut.Instance.FitAsync(axis, first, last));

    private static string Describe(JsonElement asked, JsonElement block)
    {
        var style = asked.GetProperty("styles")[block.GetProperty("style").GetInt32()];
        var css = style.TryGetProperty("css", out var inline) ? $" {{{inline.GetString()}}}" : string.Empty;
        var check = style.TryGetProperty("check", out var box) ? $" [{box.GetString()}]" : string.Empty;
        var width = block.TryGetProperty("width", out var fixedWidth) ? $" {fixedWidth.GetInt32()}px" : string.Empty;
        return $"{style.GetProperty("class").GetString()}{css}{check}{width}: {String.Join(", ", block.GetProperty("texts").EnumerateArray().Select(static x => x.GetString()))}";
    }

    private void Answer(params int[] sizes) => script.Setup<int[]>("measure", static _ => true).SetResult(sizes);

    private IEnumerable<string> Asked(int call = 0)
    {
        var asked = (JsonElement)script.Invocations["measure"][call].Arguments[1]!;
        return asked.GetProperty("blocks").EnumerateArray().Select(x => Describe(asked, x));
    }

    private IRenderedComponent<MusselSheetView> RenderSheet(Sheet sheet) =>
        Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowResizeColumns, true).Add(x => x.AllowResizeRows, true));

    private sealed class Measuring() : JSRuntimeInvocationHandlerBase<int[]>(static x => x.Identifier == "measure", false)
    {
        public Func<string, int> Size { get; set; } = static _ => 50;

        protected override Task<int[]> HandleAsync(JSRuntimeInvocation invocation)
        {
            var blocks = ((JsonElement)invocation.Arguments[1]!).GetProperty("blocks").EnumerateArray();
            SetResultBase([.. blocks.Select(x => x.GetProperty("texts").EnumerateArray().Max(y => Size(y.GetString()!)))]);
            return base.HandleAsync(invocation);
        }
    }
}
