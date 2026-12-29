namespace MusselSheet;

using System.Text.Json;

using AngleSharp.Dom;

using MusselSheet.Internal;

public sealed class HiddenLineViewTests : BunitContext
{
    public HiddenLineViewTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HidingSeveralLinesIsOneStepAndOneChange(bool rows)
    {
        var axis = rows ? Axis.Row : Axis.Column;
        var sheet = new Sheet(4, 4);
        var lines = Lines(sheet, axis);
        lines[1].Hidden = true;
        var kinds = Record(sheet);
        var cut = RenderSheet(sheet);

        await Hide(cut, axis, 0, 2, true);
        var hidden = lines.Select(static x => x.Hidden).ToArray();
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        var undone = lines.Select(static x => x.Hidden).ToArray();
        var redone = await cut.InvokeAsync(cut.Instance.RedoAsync);

        Assert.Equal([true, true, true, false], hidden);
        Assert.Equal([false, true, false, false], undone);
        Assert.True(redone);
        Assert.Equal(hidden, lines.Select(static x => x.Hidden));
        Assert.Equal([SheetChangeKind.Layout, SheetChangeKind.Layout, SheetChangeKind.Layout], kinds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnhidingBringsBackTheSizesAndCanBeUndone(bool rows)
    {
        var axis = rows ? Axis.Row : Axis.Column;
        var sheet = new Sheet(4, 4);
        var lines = Lines(sheet, axis);
        lines[1].Size = 60;
        (lines[1].Hidden, lines[2].Hidden) = (true, true);
        var cut = RenderSheet(sheet);

        await Hide(cut, axis, 0, 3, false);
        var shown = lines.Select(static x => x.ActualSize).ToArray();
        await cut.InvokeAsync(cut.Instance.UndoAsync);

        var size = lines[0].ActualSize;
        Assert.Equal([size, 60, size, size], shown);
        Assert.Equal([size, 0, 0, size], lines.Select(static x => x.ActualSize));
        Assert.False(cut.Instance.CanUndo);
    }

    [Fact]
    public async Task HidingNeedsItsParameter()
    {
        var sheet = new Sheet(2, 2);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowHideRows, true));

        await Hide(cut, Axis.Column, 0, 0, true);
        await Hide(cut, Axis.Row, 0, 0, true);

        Assert.False(sheet.Columns[0].Hidden);
        Assert.True(sheet.Rows[0].Hidden);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLastVisibleLinesAreNotHidden(bool rows)
    {
        var axis = rows ? Axis.Row : Axis.Column;
        var sheet = new Sheet(3, 3);
        var lines = Lines(sheet, axis);
        lines[2].Hidden = true;
        var cut = RenderSheet(sheet);

        await Hide(cut, axis, 0, 1, true);

        Assert.Equal([false, false, true], lines.Select(static x => x.Hidden));
        Assert.False(cut.Instance.CanUndo);
    }

    [Fact]
    public async Task TheLastVisibleLinesAreNotDeleted()
    {
        var sheet = new Sheet(3, 3);
        (sheet.Rows[2].Hidden, sheet.Columns[0].Hidden) = (true, true);
        var deleting = 0;
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.AllowDeleteColumns, true)
            .Add(x => x.RowsDeleting, _ => deleting++)
            .Add(x => x.ColumnsDeleting, _ => deleting++));

        var rows = await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 0, 0, 1, 2, 0, 1));
        var columns = await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteColumns", 0, 1, 2, 2, 0, 1));
        var row = await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 0, 0, 0, 2, 0, 1));

        Assert.Null(rows);
        Assert.Null(columns);
        Assert.NotNull(row);
        Assert.Equal((2, 3), (sheet.RowCount, sheet.ColumnCount));
        Assert.Equal(1, deleting);
    }

    [Fact]
    public async Task RowsHiddenWhileDeletingKeepTheLastVisibleRow()
    {
        var sheet = new Sheet(3, 1);
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.RowsDeleting, _ => sheet.Rows[2].Hidden = true));

        var result = await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 0, 0, 1, 0, 0, 0));

        Assert.Null(result);
        Assert.Equal(3, sheet.RowCount);
    }

    [Fact]
    public async Task ColumnsHiddenWhileDeletingKeepTheLastVisibleColumn()
    {
        var sheet = new Sheet(1, 3);
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowDeleteColumns, true)
            .Add(x => x.ColumnsDeleting, _ => sheet.Columns[2].Hidden = true));

        var result = await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteColumns", 0, 0, 0, 1, 0, 0));

        Assert.Null(result);
        Assert.Equal(3, sheet.ColumnCount);
    }

    [Fact]
    public async Task TheBrowserHasTheNewMapWhenTheCallReturns()
    {
        var sheet = new Sheet(6, 4);
        var cut = RenderSheet(sheet);
        var bridge = new SheetScriptBridge(cut.Instance);

        await cut.InvokeAsync(() => bridge.HideAsync("row", 1, 2, true, cut.Instance.ShiftLog.Version));
        await cut.InvokeAsync(() => bridge.HideAsync("row", 4, 4, true, cut.Instance.ShiftLog.Version));
        await cut.InvokeAsync(() => bridge.HideAsync("col", 3, 3, true, cut.Instance.ShiftLog.Version));

        var map = (JsonElement)JSInterop.Invocations["setMap"][^1].Arguments[0]!;
        Assert.Equal([1, 2, 4, 4], map.GetProperty("hiddenRows").EnumerateArray().Select(static x => x.GetInt32()));
        Assert.Equal([3, 3], map.GetProperty("hiddenColumns").EnumerateArray().Select(static x => x.GetInt32()));
        Assert.Equal([1, 0, 2, 0, 4, 0], map.GetProperty("customRowHeights").EnumerateArray().Select(static x => x.GetInt32()));
        Assert.Equal([100, 100, 100, 0], map.GetProperty("columnWidths").EnumerateArray().Select(static x => x.GetInt32()));
    }

    [Fact]
    public async Task ACallFromBeforeTheAppChangedTheSheetHidesTheSameLines()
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
            var calls = Task.WhenAll(bridge.HideAsync("col", 1, 1, true, version), bridge.HideAsync("row", 2, 2, true, version), bridge.HideAsync("row", 0, 0, true, version));
            map.SetVoidResult();
            return calls;
        });

        Assert.True(column.Hidden);
        Assert.True(row.Hidden);
        Assert.Equal((1, 1), (sheet.Columns.Count(static x => x.Hidden), sheet.Rows.Count(static x => x.Hidden)));
    }

    [Fact]
    public async Task ResizingAndFittingLeaveHiddenLinesAsTheyAre()
    {
        var sheet = new Sheet(1, 4);
        sheet.Columns[1].Width = 60;
        sheet.Columns[1].Hidden = true;
        sheet.SetValues(0, 0, [["a", "b", "c", "d"]]);
        var module = JSInterop.SetupModule("./_content/MusselSheet/MusselSheet.js");
        var controller = module.SetupModule("attach", static _ => true);
        controller.Mode = JSRuntimeMode.Loose;
        controller.Setup<int[]>("measure", static _ => true).SetResult([80, 90, 95, 99]);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowResizeColumns, true));

        await cut.InvokeAsync(() => cut.Instance.ResizeAsync(Axis.Column, 0, 2, 0, 150));
        var resized = sheet.Columns.Select(static x => x.Width).ToArray();
        await cut.InvokeAsync(() => cut.Instance.FitAsync(Axis.Column, 0, 2));

        Assert.Equal([150, 60, 150, null], resized);
        Assert.Equal(60, sheet.Columns[1].Width);
        Assert.NotEqual(150, sheet.Columns[0].Width);
        Assert.NotEqual(150, sheet.Columns[2].Width);
        Assert.True(sheet.Columns[1].Hidden);
    }

    [Theory]
    [InlineData(0, 0, "down", 6, 0)]
    [InlineData(6, 0, "down", 9, 0)]
    [InlineData(9, 0, "down", 9, 0)]
    [InlineData(9, 0, "up", 6, 0)]
    [InlineData(6, 0, "up", 0, 0)]
    [InlineData(0, 0, "right", 0, 2)]
    [InlineData(0, 2, "left", 0, 0)]
    [InlineData(0, 0, "end", 9, 2)]
    public void CtrlArrowStopsOnlyOnVisibleRowsAndColumns(int row, int column, string direction, int expectedRow, int expectedColumn)
    {
        var sheet = new Sheet(11, 4);
        foreach (var r in new[] { 0, 3, 5, 6, 9, 10 })
        {
            sheet.SetValue(r, 0, "x");
        }

        sheet.SetValues(0, 1, [["a", "b", "c"]]);
        foreach (var r in new[] { 2, 4, 5, 7, 10 })
        {
            sheet.Rows[r].Hidden = true;
        }

        sheet.Rows[1].Height = 0;
        (sheet.Columns[1].Hidden, sheet.Columns[3].Hidden) = (true, true);
        var cut = RenderSheet(sheet);

        int[] expected = [expectedRow, expectedColumn];
        Assert.Equal(expected, cut.Instance.FindEdge(row, column, direction));
    }

    [Fact]
    public void CtrlArrowFromAnEmptyCellStopsOnTheFirstFilledCellThatShows()
    {
        var sheet = new Sheet(6, 1);
        for (var r = 2; r < 6; r++)
        {
            sheet.SetValue(r, 0, "x");
        }

        sheet.Rows[1].Hidden = true;
        sheet.Rows[2].Hidden = true;
        var cut = RenderSheet(sheet);

        int[] expected = [3, 0];
        Assert.Equal(expected, cut.Instance.FindEdge(0, 0, "down"));
    }

    [Fact]
    public void CtrlArrowFromAMergeFollowsItsFirstVisibleColumnAndRow()
    {
        var sheet = new Sheet(6, 6);
        sheet.Range("B2:C3").Merge();
        sheet["B2"].Value = "merged";
        sheet["C4"].Value = "x";
        sheet["C5"].Value = "x";
        sheet["D3"].Value = "x";
        sheet["E3"].Value = "x";
        (sheet.Rows[1].Hidden, sheet.Columns[1].Hidden) = (true, true);
        var cut = RenderSheet(sheet);

        int[] down = [3, 2];
        int[] right = [2, 3];
        Assert.Equal(down, cut.Instance.FindEdge(1, 1, "down"));
        Assert.Equal(right, cut.Instance.FindEdge(1, 1, "right"));
    }

    [Theory]
    [InlineData(2, 1, "right", 2, 6)]
    [InlineData(2, 2, "right", 2, 6)]
    [InlineData(2, 2, "left", 2, 1)]
    [InlineData(1, 2, "down", 7, 2)]
    [InlineData(2, 2, "down", 7, 2)]
    [InlineData(2, 2, "up", 0, 2)]
    public void CtrlArrowFromInsideAMergeKeepsToTheRowOrColumnItIsOn(int row, int column, string direction, int expectedRow, int expectedColumn)
    {
        var sheet = new Sheet(8, 7);
        sheet.Range("B2:C3").Merge();
        foreach (var address in new[] { "D2", "E2", "A3", "G3", "B6", "C8" })
        {
            sheet[address].Value = "x";
        }

        sheet.Columns[0].Hidden = direction == "left";
        var cut = RenderSheet(sheet);

        int[] expected = [expectedRow, expectedColumn];
        Assert.Equal(expected, cut.Instance.FindEdge(row, column, direction));
    }

    [Theory]
    [InlineData(0, 0, "right", 0, 2)]
    [InlineData(0, 5, "left", 0, 2)]
    [InlineData(0, 1, "right", 0, 5)]
    [InlineData(0, 0, "down", 3, 0)]
    [InlineData(7, 0, "up", 3, 0)]
    public void CtrlArrowStopsOnAMergeWhoseFirstRowOrColumnIsHidden(int row, int column, string direction, int expectedRow, int expectedColumn)
    {
        var sheet = new Sheet(8, 6);
        foreach (var address in new[] { "A1", "B1", "F1", "A3", "A8" })
        {
            sheet[address].Value = "x";
        }

        sheet.Range("B1:D1").Merge();
        sheet.Range("A3:A5").Merge();
        (sheet.Rows[2].Hidden, sheet.Columns[1].Hidden) = (true, true);
        var cut = RenderSheet(sheet);

        int[] expected = [expectedRow, expectedColumn];
        Assert.Equal(expected, cut.Instance.FindEdge(row, column, direction));
    }

    [Fact]
    public void CtrlEndStopsOnAMergeWhoseFirstRowAndColumnAreHidden()
    {
        var sheet = new Sheet(6, 6);
        (sheet["A1"].Value, sheet["B2"].Value) = ("x", "merged");
        sheet.Range("B2:D4").Merge();
        (sheet.Rows[1].Hidden, sheet.Columns[1].Hidden) = (true, true);
        var cut = RenderSheet(sheet);

        int[] expected = [2, 2];
        Assert.Equal(expected, cut.Instance.FindEdge(0, 0, "end"));
    }

    [Fact]
    public void CtrlArrowPassesAnEmptyMergeWhoseFirstColumnIsHidden()
    {
        var sheet = new Sheet(1, 6);
        (sheet["A1"].Value, sheet["F1"].Value) = ("x", "x");
        sheet.Range("B1:D1").Merge();
        sheet.Columns[1].Hidden = true;
        var cut = RenderSheet(sheet);

        int[] expected = [0, 5];
        Assert.Equal(expected, cut.Instance.FindEdge(0, 0, "right"));
    }

    [Fact]
    public void CtrlEndCountsAValueTheAppPutInACoveredCellWhereItIs()
    {
        var sheet = new Sheet(6, 6);
        sheet.Range("B2:D4").Merge();
        sheet.SetValue(3, 2, "covered");
        var cut = RenderSheet(sheet);

        int[] expected = [3, 2];
        Assert.Equal(expected, cut.Instance.FindEdge(0, 0, "end"));
    }

    [Fact]
    public async Task UndoShowsARowAgainWhenTheAppHidTheOthers()
    {
        var sheet = new Sheet(2, 1);
        var cut = RenderSheet(sheet);
        await Hide(cut, Axis.Row, 0, 0, true);
        sheet.Rows[1].Hidden = true;

        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.Equal([false, true], sheet.Rows.Select(static x => x.Hidden));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RedoDoesNotHideTheLastVisibleLines(bool rows)
    {
        var axis = rows ? Axis.Row : Axis.Column;
        var sheet = new Sheet(2, 2);
        var lines = Lines(sheet, axis);
        var cut = RenderSheet(sheet);
        await Hide(cut, axis, 0, 0, true);
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        lines[1].Hidden = true;

        var redone = await cut.InvokeAsync(cut.Instance.RedoAsync);

        Assert.False(redone);
        Assert.Equal([false, true], lines.Select(static x => x.Hidden));
    }

    [Fact]
    public async Task UndoDoesNotHideTheLastVisibleRowAgain()
    {
        var sheet = new Sheet(2, 1);
        sheet.Rows[0].Hidden = true;
        var cut = RenderSheet(sheet);
        await Hide(cut, Axis.Row, 0, 1, false);
        sheet.Rows[1].Hidden = true;

        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.Equal([false, true], sheet.Rows.Select(static x => x.Hidden));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoAndRedoDoNotDeleteTheLastVisibleLines(bool rows)
    {
        var axis = rows ? Axis.Row : Axis.Column;
        var (delete, insert) = rows ? ("deleteRows", "insertRowsAbove") : ("deleteColumns", "insertColumnsLeft");
        var sheet = new Sheet(2, 2);
        var lines = Lines(sheet, axis);
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.AllowDeleteColumns, true)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.AllowInsertColumns, true));

        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync(delete, 0, 0, rows ? 0 : 1, rows ? 1 : 0, 0, 0));
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        lines[1].Hidden = true;
        await cut.InvokeAsync(cut.Instance.RedoAsync);
        var redone = lines.Select(static x => x.Hidden).ToArray();
        lines[1].Hidden = false;
        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync(insert, 0, 0, rows ? 0 : 1, rows ? 1 : 0, 0, 0));
        (lines[1].Hidden, lines[2].Hidden) = (true, true);
        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.Equal([false, true], redone);
        Assert.Equal([false, true, true], lines.Select(static x => x.Hidden));
    }

    [Fact]
    public void HeadersNextToHiddenLinesAreMarkedOnlyWhereTheyCanBeUnhidden()
    {
        var sheet = new Sheet(6, 6);
        foreach (var line in new[] { 0, 2, 3, 5 })
        {
            (sheet.Rows[line].Hidden, sheet.Columns[line].Hidden) = (true, true);
        }

        var cut = RenderSheet(sheet);
        var plain = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        foreach (var headers in new[] { cut.FindAll(".mussel-sheet-colhead-cell"), cut.FindAll(".mussel-sheet-rowhead") })
        {
            Assert.Equal([1, 4], Marked(headers, "mussel-sheet-hidden-after"));
            Assert.Equal([1], Marked(headers, "mussel-sheet-hidden-before"));
            Assert.Equal([0, 2, 3, 5], Marked(headers, "mussel-sheet-hidden"));
        }

        Assert.Empty(plain.FindAll(".mussel-sheet-hidden-after, .mussel-sheet-hidden-before"));
        Assert.Equal(8, plain.FindAll(".mussel-sheet-colhead-cell.mussel-sheet-hidden, .mussel-sheet-rowhead.mussel-sheet-hidden").Count);
    }

    [Fact]
    public void LinesOfSizeZeroAreNotMarked()
    {
        var sheet = new Sheet(3, 3);
        (sheet.Rows[1].Height, sheet.Columns[1].Width) = (0, 0);

        var cut = RenderSheet(sheet);

        Assert.Empty(cut.FindAll(".mussel-sheet-hidden-after, .mussel-sheet-hidden-before"));
        Assert.Contains("mussel-sheet-hidden", Cell(cut, 1, 0).ClassList);
        Assert.Contains("mussel-sheet-hidden", Cell(cut, 0, 1).ClassList);
        Assert.DoesNotContain("mussel-sheet-hidden", Cell(cut, 0, 0).ClassList);
    }

    [Fact]
    public void AFirstLineOfSizeZeroIsNotMarked()
    {
        var sheet = new Sheet(3, 3);
        (sheet.Rows[0].Height, sheet.Columns[0].Width) = (0, 0);

        Assert.Empty(RenderSheet(sheet).FindAll(".mussel-sheet-hidden-after, .mussel-sheet-hidden-before"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheCellsOfAHiddenLineAreHidden(bool rows)
    {
        var sheet = new Sheet(3, 3);
        sheet.Range("B2:C3").Merge();
        ISizedLine line = rows ? sheet.Rows[1] : sheet.Columns[1];
        line.Hidden = true;

        var cut = RenderSheet(sheet);

        Assert.Equal(rows, Cell(cut, 1, 0).ClassList.Contains("mussel-sheet-hidden"));
        Assert.Equal(!rows, Cell(cut, 0, 1).ClassList.Contains("mussel-sheet-hidden"));
        Assert.Equal(rows, Cell(cut, 1, 2).ClassList.Contains("mussel-sheet-hidden"));
        Assert.Equal(!rows, Cell(cut, 2, 1).ClassList.Contains("mussel-sheet-hidden"));
        Assert.DoesNotContain("mussel-sheet-hidden", Cell(cut, 0, 0).ClassList);
    }

    [Fact]
    public async Task ChangingWhatTheUserCanUnhideChangesTheMarks()
    {
        var sheet = new Sheet(3, 3);
        (sheet.Rows[1].Hidden, sheet.Columns[1].Hidden) = (true, true);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        await cut.InvokeAsync(() => cut.Render(p => p.Add(x => x.AllowHideRows, true)));

        Assert.Single(cut.FindAll(".mussel-sheet-rowhead.mussel-sheet-hidden-after"));
        Assert.Empty(cut.FindAll(".mussel-sheet-colhead-cell.mussel-sheet-hidden-after"));
    }

    [Fact]
    public void AMergeIsDrawnWhileOneOfItsRowsAndColumnsShows()
    {
        var sheet = new Sheet(6, 4);
        sheet.Range("A1:B2").Merge();
        sheet.Range("C3:D4").Merge();
        sheet["A1"].Value = "merged";
        (sheet.Rows[0].Hidden, sheet.Columns[0].Hidden) = (true, true);
        (sheet.Rows[2].Hidden, sheet.Rows[3].Hidden) = (true, true);

        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.Height, "400px"));

        Assert.Equal("merged", Cell(cut, 0, 0).TextContent);
        Assert.DoesNotContain("mussel-sheet-hidden", Cell(cut, 0, 0).ClassList);
        Assert.Contains("--mussel-sheet-merge-w:100px;--mussel-sheet-merge-h:24px", cut.Find("style").TextContent, StringComparison.Ordinal);
        Assert.Contains("mussel-sheet-hidden", Cell(cut, 0, 1).ClassList);
        Assert.DoesNotContain("mussel-sheet-hidden", Cell(cut, 1, 1).ClassList);
        Assert.Equal(["0", "1", "4", "5"], RowsOf(cut));
    }

    [Fact]
    public async Task AMergeIsNotDrawnOnceAllItsRowsAreHidden()
    {
        var sheet = new Sheet(4, 2);
        sheet.Range("A2:B3").Merge();
        sheet.Rows[1].Hidden = true;
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.Height, "400px"));
        Assert.Equal(["0", "1", "2", "3"], RowsOf(cut));

        await cut.InvokeAsync(() => sheet.Rows[2].Hidden = true);

        Assert.Equal(["0", "3"], RowsOf(cut));
    }

    [Fact]
    public async Task HiddenRowsAreNotDrawnInASheetThatScrolls()
    {
        var sheet = new Sheet(1000, 2);
        using (sheet.BeginUpdate())
        {
            foreach (var row in sheet.Rows.Skip(3).Take(900))
            {
                row.Hidden = true;
            }
        }

        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.Height, "144px").Add(x => x.OverscanCount, 2));

        Assert.Equal(["0", "1", "2", "903", "904", "905", "906"], RowsOf(cut));
        await cut.InvokeAsync(() => cut.Instance.OnViewportChanged(24 * 5, 144, 0, 1000));
        Assert.Equal(["903", "904", "905", "906", "907", "908", "909", "910", "911"], RowsOf(cut));
    }

    [Fact]
    public void HiddenRowsAreDrawnInASheetThatShowsAllRowsSoTheyCanBeCopied()
    {
        var sheet = new Sheet(3, 1);
        sheet.Rows[1].Hidden = true;
        sheet["A2"].Value = "kept";

        var cut = RenderSheet(sheet);

        Assert.Equal(["0", "1", "2"], RowsOf(cut));
        Assert.Equal("kept", Cell(cut, 1, 0).TextContent);
    }

    [Fact]
    public void LinesOnTheFarSideOfHiddenLinesAreDrawnByTheirVisibleNeighbor()
    {
        var sheet = new Sheet(5, 5);
        sheet.Range("B2:D4").Configure(static c =>
        {
            var line = new CellBorder(BorderLineStyle.Medium);
            (c.Style.Borders.Top, c.Style.Borders.Right, c.Style.Borders.Bottom, c.Style.Borders.Left) = (line, line, line, line);
        });
        sheet.Range("A1:A5").Configure(static c => c.Style.Borders.Left = new CellBorder(BorderLineStyle.Thin));
        sheet.Range("A1:E1").Configure(static c => c.Style.Borders.Top = new CellBorder(BorderLineStyle.Thin));
        (sheet.Rows[3].Hidden, sheet.Rows[4].Hidden, sheet.Columns[3].Hidden, sheet.Columns[4].Hidden) = (true, true, true, true);

        var tail = RenderSheet(sheet);
        (sheet.Rows[4].Hidden, sheet.Columns[4].Hidden) = (false, false);
        (sheet.Rows[0].Hidden, sheet.Rows[1].Hidden, sheet.Columns[0].Hidden, sheet.Columns[1].Hidden) = (true, true, true, true);
        var head = RenderSheet(sheet);

        Assert.Contains("mussel-sheet-bb-medium", Cell(tail, 2, 2).ClassList);
        Assert.Contains("mussel-sheet-br-medium", Cell(tail, 2, 2).ClassList);
        Assert.Contains("mussel-sheet-bl-medium", Cell(head, 2, 2).ClassList);
        Assert.Contains("mussel-sheet-bt-medium", Cell(head, 2, 2).ClassList);
    }

    [Fact]
    public void ACellNextToHiddenLinesKeepsItsOwnLines()
    {
        var sheet = new Sheet(3, 3);
        sheet.Range("A1").Configure(static c =>
        {
            c.Style.Borders.Right = new CellBorder(BorderLineStyle.Medium);
            c.Style.Borders.Bottom = new CellBorder(BorderLineStyle.Medium);
        });
        (sheet.Rows[1].Hidden, sheet.Columns[1].Hidden) = (true, true);

        var cut = RenderSheet(sheet);

        Assert.Contains("mussel-sheet-br-medium", Cell(cut, 0, 0).ClassList);
        Assert.Contains("mussel-sheet-bb-medium", Cell(cut, 0, 0).ClassList);
    }

    [Fact]
    public void TheWiderOfTheTwoLinesIsDrawnWhereLinesAreHidden()
    {
        var sheet = new Sheet(4, 4);
        sheet.Range("A1:D4").Configure(static c => c.Style.Borders = CellBorders.All(CellBorder.Thin));
        sheet.Range("A1:D1").Configure(static c => c.Style.Borders.Top = CellBorder.Thick);
        sheet.Range("A4:D4").Configure(static c => c.Style.Borders.Bottom = CellBorder.Medium);
        sheet.Range("A1:A4").Configure(static c => c.Style.Borders.Left = CellBorder.DoubleLine);
        sheet.Range("D1:D4").Configure(static c => c.Style.Borders.Right = CellBorder.Thick);
        (sheet.Rows[0].Hidden, sheet.Rows[3].Hidden, sheet.Columns[0].Hidden, sheet.Columns[3].Hidden) = (true, true, true, true);

        var cut = RenderSheet(sheet);

        Assert.Equal("mussel-sheet-cell mussel-sheet-br-thin mussel-sheet-bb-thin mussel-sheet-bl-double mussel-sheet-bt-thick", Cell(cut, 1, 1).ClassName);
        Assert.Equal("mussel-sheet-cell mussel-sheet-br-thick mussel-sheet-bb-medium", Cell(cut, 2, 2).ClassName);
    }

    [Fact]
    public void ALineTheCellErasedGivesWayToTheFarSideAndOneOfTheSameWidthStays()
    {
        var sheet = new Sheet(1, 5);
        sheet["A1"].Configure(static c => c.Style.Borders.Right = CellBorder.None);
        sheet["B1"].Configure(static c => c.Style.Borders.Right = CellBorder.Dashed);
        sheet["C1"].Configure(static c => c.Style.Borders.Right = CellBorder.Dotted);
        sheet["D1"].Configure(static c => c.Style.Borders.Right = CellBorder.Thin);
        (sheet.Columns[1].Hidden, sheet.Columns[3].Hidden) = (true, true);

        var cut = RenderSheet(sheet);

        Assert.Equal("mussel-sheet-cell mussel-sheet-br-dashed", Cell(cut, 0, 0).ClassName);
        Assert.Equal("mussel-sheet-cell mussel-sheet-br-dotted", Cell(cut, 0, 2).ClassName);
    }

    [Fact]
    public void AHiddenCellDoesNotTakeTheLinesOfTheFarSide()
    {
        var sheet = new Sheet(3, 3);
        sheet.Range("C1:C3").Configure(static c => c.Style.Borders.Right = CellBorder.Thick);
        sheet.Range("A3:C3").Configure(static c => c.Style.Borders.Bottom = CellBorder.Thick);
        (sheet.Rows[1].Hidden, sheet.Rows[2].Hidden, sheet.Columns[1].Hidden, sheet.Columns[2].Hidden) = (true, true, true, true);

        var cut = RenderSheet(sheet);

        Assert.Equal("mussel-sheet-cell mussel-sheet-hidden", Cell(cut, 1, 1).ClassName);
    }

    [Fact]
    public void TheOuterLinesOfAHiddenFirstRowAndColumnAreKept()
    {
        var sheet = new Sheet(2, 2);
        sheet.Range("A1:B1").Configure(static c => c.Style.Borders.Top = new CellBorder(BorderLineStyle.Thick));
        sheet.Range("A1:A2").Configure(static c => c.Style.Borders.Left = new CellBorder(BorderLineStyle.Thick));
        (sheet.Rows[0].Hidden, sheet.Columns[0].Hidden) = (true, true);

        var cut = RenderSheet(sheet);

        Assert.Contains("mussel-sheet-bt-thick", Cell(cut, 1, 1).ClassList);
        Assert.Contains("mussel-sheet-bl-thick", Cell(cut, 1, 1).ClassList);
    }

    [Fact]
    public void ALineInsideAMergeIsNotDrawnByTheCellBeforeIt()
    {
        var sheet = new Sheet(3, 4);
        sheet.Range("A2:A3").Merge();
        sheet.Range("C1:D1").Merge();
        sheet.Range("A2").Configure(static c => c.Style.Borders.Bottom = new CellBorder(BorderLineStyle.Thick));
        sheet.Range("C1").Configure(static c => c.Style.Borders.Right = new CellBorder(BorderLineStyle.Thick));
        (sheet.Rows[1].Hidden, sheet.Columns[2].Hidden) = (true, true);

        var cut = RenderSheet(sheet);

        Assert.DoesNotContain("mussel-sheet-bb-thick", Cell(cut, 0, 0).ClassList);
        Assert.DoesNotContain("mussel-sheet-br-thick", Cell(cut, 0, 1).ClassList);
    }

    [Fact]
    public void TheFrozenLineIsDrawnByTheLastVisibleFrozenColumn()
    {
        var sheet = new Sheet(1, 4) { FrozenColumns = 3 };
        sheet.Columns[2].Hidden = true;

        var cut = RenderSheet(sheet);

        var css = cut.Find("style").TextContent;
        Assert.Contains("[data-c=\"1\"]{box-shadow:1px 0 0 var(--mussel-sheet-freeze-color)}", css, StringComparison.Ordinal);
        Assert.DoesNotContain("[data-c=\"2\"]{box-shadow", css, StringComparison.Ordinal);
    }

    private static int[] Marked(IEnumerable<IElement> headers, string name) =>
        [.. headers.Select(static (x, i) => (Classes: x.ClassList, Index: i)).Where(x => x.Classes.Contains(name)).Select(static x => x.Index)];

    private static string?[] RowsOf(IRenderedComponent<MusselSheetView> cut) => [.. cut.FindAll(".mussel-sheet-row").Select(static x => x.GetAttribute("data-r"))];

    private static IElement Cell(IRenderedComponent<MusselSheetView> cut, int row, int column) => cut.Find($".mussel-sheet-row[data-r='{row}'] .mussel-sheet-cell[data-c='{column}']");

    private static List<SheetChangeKind> Record(Sheet sheet)
    {
        var kinds = new List<SheetChangeKind>();
        sheet.Changed += (_, e) => kinds.Add(e.Kind);
        return kinds;
    }

    private static IReadOnlyList<ISizedLine> Lines(Sheet sheet, Axis axis) => axis == Axis.Row ? sheet.Rows : sheet.Columns;

    private static Task Hide(IRenderedComponent<MusselSheetView> cut, Axis axis, int first, int last, bool hidden) =>
        cut.InvokeAsync(() => cut.Instance.HideAsync(axis, first, last, hidden));

    private IRenderedComponent<MusselSheetView> RenderSheet(Sheet sheet) =>
        Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowHideColumns, true).Add(x => x.AllowHideRows, true));
}
