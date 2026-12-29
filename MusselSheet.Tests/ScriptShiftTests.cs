namespace MusselSheet;

using MusselSheet.Internal;

public sealed class ScriptShiftTests : BunitContext
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public ScriptShiftTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void CellsFollowRowsAndColumnsTheAppInsertsOrDeletesAsInTheScript()
    {
        Assert.Equal(new CellAddress(5, 1), FollowCell(new CellAddress(4, 1), new ScriptShift("row", 2, 1)));
        Assert.Equal(new CellAddress(4, 1), FollowCell(new CellAddress(4, 1), new ScriptShift("row", 5, 2)));
        Assert.Equal(new CellAddress(3, 1), FollowCell(new CellAddress(4, 1), new ScriptShift("row", 3, -1)));
        Assert.Null(FollowCell(new CellAddress(4, 1), new ScriptShift("row", 3, -2)));
        Assert.Equal(new CellAddress(4, 1), FollowCell(new CellAddress(4, 3), new ScriptShift("col", 0, -2)));
    }

    [Fact]
    public void ARangeKeepsOnlyThePartThatIsLeftAsInTheScript()
    {
        var range = new CellRange(4, 1, 6, 2);

        Assert.Equal(new CellRange(5, 1, 7, 2), FollowRange(range, new ScriptShift("row", 1, 1)));
        Assert.Equal(new CellRange(4, 1, 8, 2), FollowRange(range, new ScriptShift("row", 5, 2)));
        Assert.Equal(new CellRange(4, 1, 4, 2), FollowRange(range, new ScriptShift("row", 5, -4)));
        Assert.Equal(new CellRange(2, 1, 3, 2), FollowRange(range, new ScriptShift("row", 2, -3)));
        Assert.Null(FollowRange(range, new ScriptShift("row", 3, -6)));
        Assert.Equal(new CellRange(4, 2, 6, 3), FollowRange(range, new ScriptShift("col", 0, 1)));
    }

    [Fact]
    public void TheActiveCellOfASelectionGoesWhereItsRowWasAndStaysInTheSelection()
    {
        var range = new CellRange(3, 0, 5, 1);

        Assert.Equal((new CellRange(3, 0, 4, 1), new CellAddress(3, 0)), FollowSelection(range, new CellAddress(3, 0), new ScriptShift("row", 3, -1)));
        Assert.Equal((new CellRange(3, 0, 3, 1), new CellAddress(3, 1)), FollowSelection(range, new CellAddress(5, 1), new ScriptShift("row", 4, -2)));
        Assert.Equal((new CellRange(4, 0, 6, 1), new CellAddress(6, 1)), FollowSelection(range, new CellAddress(5, 1), new ScriptShift("row", 0, 1)));
        Assert.Null(FollowSelection(range, new CellAddress(4, 0), new ScriptShift("row", 2, -5)));
    }

    [Fact]
    public void LinesFollowOnlyTheMovesOfTheirAxis()
    {
        Assert.Equal((3, 5, 4), FollowLines("col", (2, 4, 3), new ScriptShift("row", 0, -9), new ScriptShift("col", 1, 1)));
        Assert.Equal((2, 3, 3), FollowLines("row", (2, 4, 4), new ScriptShift("row", 4, -1)));
        Assert.Null(FollowLines("row", (2, 4, 3), new ScriptShift("row", 1, -4)));
    }

    [Fact]
    public void MovesAreFollowedInTheOrderTheAppMadeThem()
    {
        Assert.Equal(new CellAddress(1, 0), FollowCell(new CellAddress(3, 0), new ScriptShift("row", 0, -2), new ScriptShift("row", 2, 1)));
        Assert.Equal(new CellAddress(2, 0), FollowCell(new CellAddress(3, 0), new ScriptShift("row", 2, 1), new ScriptShift("row", 0, -2)));
    }

    [Fact]
    public void CallsFromBeforeTheSheetWasReplacedAreNotFollowed()
    {
        var log = new ScriptShiftLog();
        log.Restart();
        var before = log.Version;
        log.Add(new ScriptShift("row", 0, 1));
        log.Restart();

        Assert.Null(log.Since(before));
        Assert.Empty(log.Since(log.Version)!);
    }

    [Fact]
    public void ACallTakenInTurnForgetsTheMovesBeforeIt()
    {
        var log = new ScriptShiftLog();
        log.Restart();
        var first = log.Version;
        log.Add(new ScriptShift("row", 0, 1));
        var second = log.Version;
        log.Add(new ScriptShift("col", 0, 1));
        log.Arrive();

        Assert.Equal(new ScriptShift("col", 0, 1), Assert.Single(log.Take(second)!));
        Assert.Null(log.Since(first));
    }

    [Fact]
    public void MovesAreKeptWhileACallFromBeforeTheMapCanStillCome()
    {
        var log = new ScriptShiftLog();
        log.Restart();
        var sent = log.Version;
        log.Add(new ScriptShift("row", 0, 1));
        log.Arrive();
        log.Applied(log.Version);

        Assert.Equal(new ScriptShift("row", 0, 1), Assert.Single(log.Take(sent)!));
        log.Applied(log.Version);
        Assert.Null(log.Since(sent));
    }

    [Fact]
    public async Task TheBrowserGetsTheVersionWithTheMapAndOnTheDrawnRows()
    {
        var module = JSInterop.SetupModule("./_content/MusselSheet/MusselSheet.js");
        var controller = module.SetupModule("attach", static _ => true);
        var sheet = new Sheet(2, 1);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));
        var attached = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));

        var map = controller.Invocations["setMap"][^1];
        Assert.Equal(attached, module.Invocations["attach"][0].Arguments[6]);
        Assert.Equal(cut.Instance.SheetGeneration, map.Arguments[2]);
        Assert.Equal(attached + 1, map.Arguments[3]);
        Assert.Equal((attached + 1).ToString(CultureInfo.InvariantCulture), cut.Find(".mussel-sheet-content").GetAttribute("data-version"));
    }

    [Fact]
    public async Task ACommitSentBeforeTheBrowserHeardOfAnInsertFollowsItsRow()
    {
        var release = HoldMaps();
        var sheet = new Sheet(3, 1);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.CellCommitted, e => OnFirst(e, () => sheet.InsertRows(0, 1))));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => Task.WhenAll(
            bridge.CommitAsync(0, 0, "first", true, false, null, null, version),
            bridge.CommitAsync(1, 0, "second", true, false, null, null, version)));
        await cut.InvokeAsync(release);

        object?[][] values = [[null], ["first"], ["second"]];
        Assert.Equal(values, sheet.Range("A1:A3").GetValues());
    }

    [Fact]
    public async Task ACommitSentBeforeTheBrowserHeardItsRowWasDeletedWritesNothing()
    {
        var release = HoldMaps();
        var sheet = new Sheet(3, 1);
        sheet.SetValue(2, 0, "kept");
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.CellCommitted, e => OnFirst(e, () => sheet.DeleteRows(1, 1))));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        var results = await cut.InvokeAsync(() => Task.WhenAll(
            bridge.CommitAsync(0, 0, "first", true, false, null, null, version),
            bridge.CommitAsync(1, 0, "second", false, false, null, null, version)));
        await cut.InvokeAsync(release);

        Assert.False(results[1].GetProperty("stored").GetBoolean());
        object?[][] values = [["first"], ["kept"]];
        Assert.Equal(values, sheet.Range("A1:A2").GetValues());
        Assert.Equal(2, sheet.RowCount);
    }

    [Fact]
    public async Task APasteSentBeforeTheBrowserHeardOfAColumnInsertFollowsItsColumn()
    {
        var release = HoldMaps();
        var sheet = new Sheet(1, 3);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.CellCommitted, e => OnFirst(e, () => sheet.InsertColumns(0, 1))));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => Task.WhenAll(
            bridge.CommitAsync(0, 0, "first", true, false, null, null, version),
            bridge.PasteAsync(0, 1, "pasted", true, null, version)));
        await cut.InvokeAsync(release);

        object?[][] values = [[null, "first", "pasted", null]];
        Assert.Equal(values, sheet.Range("A1:D1").GetValues());
    }

    [Fact]
    public async Task ARangeClearedBeforeTheBrowserHeardSomeOfItsRowsWereDeletedClearsWhatIsLeft()
    {
        var release = HoldMaps();
        var sheet = new Sheet(5, 1);
        sheet.SetValues(0, 0, [["a"], ["b"], ["c"], ["d"], ["e"]]);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.CellCommitted, e => OnFirst(e, () => sheet.DeleteRows(2, 1))));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => Task.WhenAll(
            bridge.CommitAsync(0, 0, "first", true, false, null, null, version),
            bridge.ClearRangeAsync(1, 0, 3, 0, version)));
        await cut.InvokeAsync(release);

        object?[][] values = [["first"], [null], [null], ["e"]];
        Assert.Equal(values, sheet.Range("A1:A4").GetValues());
        Assert.Equal(4, sheet.RowCount);
    }

    [Fact]
    public async Task AMenuItemChosenBeforeTheBrowserHeardOfAnInsertGetsTheSelectionWhereItWent()
    {
        var release = HoldMaps();
        var sheet = new Sheet(4, 2);
        var clicked = new List<SheetMenuItemClickedEventArgs>();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.MenuItemClicked, clicked.Add)
            .Add(x => x.CellCommitted, e => OnFirst(e, () => sheet.InsertRows(0, 1))));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => Task.WhenAll(
            bridge.CommitAsync(0, 0, "first", true, false, null, null, version),
            bridge.OnMenuItemAsync("note", 1, 0, 2, 1, 2, 1, version)));
        await cut.InvokeAsync(release);

        var item = Assert.Single(clicked);
        Assert.Equal(new CellRange(2, 0, 3, 1), item.Selection);
        Assert.Equal(new CellAddress(3, 1), item.ActiveCell);
    }

    [Fact]
    public async Task ACallSentAfterTheViewsOwnInsertIsNotMovedAgain()
    {
        var sheet = new Sheet(2, 1);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowInsertRows, true));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => bridge.ChangeStructureAsync("insertRowsAbove", 0, 0, 0, 0, 0, 0, version));
        await cut.InvokeAsync(() => bridge.CommitAsync(0, 0, "new", true, false, null, null, version));

        Assert.Equal(version, cut.Instance.ShiftLog.Version);
        object?[][] values = [["new"], [null], [null]];
        Assert.Equal(values, sheet.Range("A1:A3").GetValues());
    }

    [Fact]
    public async Task ACommitSentBeforeTheBrowserHeardOfAnUndoByTheAppFollowsItsRow()
    {
        var module = JSInterop.SetupModule("./_content/MusselSheet/MusselSheet.js");
        var controller = module.SetupModule("attach", static _ => true);
        var sheet = new Sheet(3, 1);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowInsertRows, true));
        var bridge = new SheetScriptBridge(cut.Instance);
        await cut.InvokeAsync(() => bridge.ChangeStructureAsync("insertRowsAbove", 0, 0, 0, 0, 0, 0, cut.Instance.ShiftLog.Version));
        var version = cut.Instance.ShiftLog.Version;
        var map = controller.SetupVoid("setMap", static _ => true);
        Task? undo = null;
        Task? commit = null;

        await cut.InvokeAsync(() =>
        {
            undo = cut.Instance.UndoAsync();
            commit = bridge.CommitAsync(2, 0, "x", true, false, null, null, version);
        });
        await cut.InvokeAsync(map.SetVoidResult);
        await Task.WhenAll(undo!, commit!).WaitAsync(Timeout, Xunit.TestContext.Current.CancellationToken);

        object?[][] values = [[null], ["x"], [null]];
        Assert.Equal(values, sheet.Range("A1:A3").GetValues());
        Assert.Equal(3, sheet.RowCount);
    }

    [Fact]
    public async Task TheEditTextAskedForBeforeTheBrowserHeardOfAnInsertComesFromItsRow()
    {
        var release = HoldMaps();
        var sheet = new Sheet(3, 1);
        sheet.SetValues(0, 0, [["a"], ["b"], ["c"]]);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        var text = await cut.InvokeAsync(() => bridge.GetEditTextAsync(1, 0, version));
        await cut.InvokeAsync(() => sheet.DeleteRows(2, 1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cut.InvokeAsync(() => bridge.GetEditTextAsync(1, 0, version)));
        await cut.InvokeAsync(release);

        Assert.Equal("b", text);
    }

    [Fact]
    public async Task TextCopiedBeforeTheBrowserHeardOfAnInsertComesFromItsRows()
    {
        var release = HoldMaps();
        var sheet = new Sheet(3, 1);
        sheet.SetValues(0, 0, [["a"], ["b"], ["c"]]);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        var copied = await cut.InvokeAsync(() => bridge.GetRangeTextAsync(1, 0, 2, 0, version));
        await cut.InvokeAsync(release);

        Assert.Equal(cut.Instance.GetRangeText(2, 0, 3, 0).Text, copied.GetProperty("text").GetString());
    }

    [Fact]
    public async Task ACustomEditorOpenedBeforeTheBrowserHeardOfAnInsertEditsItsRow()
    {
        var release = HoldMaps();
        var sheet = new Sheet(2, 1);
        sheet["A2"].Configure(static c => c.Kind = CellKind.Custom);
        var edits = new List<CellEditContext>();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.CustomEditor, context =>
            {
                edits.Add(context);
                return static _ => { };
            }));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        var opened = await cut.InvokeAsync(() => bridge.OpenCustomEditorAsync(1, 0, version));
        await cut.InvokeAsync(release);

        Assert.True(opened);
        Assert.Equal(new CellAddress(2, 0), edits[^1].Address);
    }

    [Fact]
    public async Task SuggestionsAskedForBeforeTheBrowserHeardOfAnInsertAreForTheCellWhereItWent()
    {
        var release = HoldMaps();
        var sheet = new Sheet(2, 1);
        var asked = new List<CellAddress>();
        sheet["A2"].Configure(c =>
        {
            c.Kind = CellKind.AutoComplete;
            c.SuggestionProvider = context =>
            {
                asked.Add(context.Address);
                return Task.FromResult<IReadOnlyList<string>>(["x"]);
            };
        });
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        var items = await cut.InvokeAsync(() => bridge.GetSuggestionsAsync(1, 0, "x", version));
        await cut.InvokeAsync(release);

        Assert.Equal(new CellAddress(2, 0), Assert.Single(asked));
        Assert.Equal("x", Assert.Single(items!));
    }

    [Fact]
    public async Task AnActiveCellSentBeforeTheBrowserHeardOfAnInsertIsReportedWhereItWent()
    {
        var release = HoldMaps();
        var sheet = new Sheet(3, 2);
        var moved = new List<CellAddress>();
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.ActiveCellChanged, moved.Add));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        await cut.InvokeAsync(() => bridge.OnActiveCellChangedAsync(1, 1, 1, 1, 1, 1, version));
        await cut.InvokeAsync(release);

        Assert.Equal(new CellAddress(2, 1), Assert.Single(moved));
        Assert.Equal(new CellRange(2, 1, 2, 1), cut.Instance.Selection);
    }

    [Fact]
    public async Task ACtrlArrowSentBeforeTheBrowserHeardOfAnInsertStartsFromItsCell()
    {
        var release = HoldMaps();
        var sheet = new Sheet(4, 1);
        sheet.SetValues(0, 0, [["a"], ["b"], ["c"]]);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));
        var bridge = new SheetScriptBridge(cut.Instance);
        var version = cut.Instance.ShiftLog.Version;

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        var target = await cut.InvokeAsync(() => bridge.FindEdgeAsync(1, 0, "up", version));
        var last = await cut.InvokeAsync(() => bridge.FindEdgeAsync(1, 0, "end", version));
        await cut.InvokeAsync(() => sheet.DeleteRows(2, 1));
        var lost = await cut.InvokeAsync(() => bridge.FindEdgeAsync(1, 0, "up", version));
        await cut.InvokeAsync(release);

        int[] expected = [1, 0];
        int[] end = [3, 0];
        Assert.Equal(expected, target);
        Assert.Equal(end, last);
        Assert.Null(lost);
    }

    private static CellAddress? FollowCell(CellAddress cell, params ScriptShift[] shifts)
    {
        var (row, column) = (cell.Row, cell.Column);
        return ScriptShift.Follow(shifts, ref row, ref column) ? new CellAddress(row, column) : null;
    }

    private static CellRange? FollowRange(CellRange range, params ScriptShift[] shifts)
    {
        var (top, left, bottom, right) = (range.Top, range.Left, range.Bottom, range.Right);
        return ScriptShift.Follow(shifts, ref top, ref left, ref bottom, ref right) ? new CellRange(top, left, bottom, right) : null;
    }

    private static (CellRange Selection, CellAddress Active)? FollowSelection(CellRange range, CellAddress active, params ScriptShift[] shifts)
    {
        var (top, left, bottom, right, row, column) = (range.Top, range.Left, range.Bottom, range.Right, active.Row, active.Column);
        return ScriptShift.Follow(shifts, ref top, ref left, ref bottom, ref right, ref row, ref column) ? (new CellRange(top, left, bottom, right), new CellAddress(row, column)) : null;
    }

    private static (int First, int Last, int Index)? FollowLines(string axis, (int First, int Last, int Index) lines, params ScriptShift[] shifts)
    {
        var (first, last, index) = lines;
        return ScriptShift.Follow(shifts, axis, ref first, ref last, ref index) ? (first, last, index) : null;
    }

    private static void OnFirst(CellCommittedEventArgs e, Action change)
    {
        if (Equals(e.Value, "first"))
        {
            change();
        }
    }

    private Action HoldMaps()
    {
        var map = JSInterop.SetupModule("./_content/MusselSheet/MusselSheet.js").SetupModule("attach", static _ => true).SetupVoid("setMap", static _ => true);
        return () => map.SetVoidResult();
    }
}
