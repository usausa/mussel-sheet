namespace MusselSheet;

using MusselSheet.Internal;

public sealed class PasteRowsTests : BunitContext
{
    private static readonly object?[][] Original = [["品名", "数量"], ["りんご", 3m], ["みかん", 4m], ["合計", 7m]];

    public PasteRowsTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task TheRowsAreInsertedAboveTheSelectionAndInheritItsFirstRow()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);

        var result = await Paste(cut, new CellRange(1, 0, 2, 0), "なし\t5\r\nもも\t6\r\nぶどう\t7\r\n", false);

        object?[][] pasted = [Original[0], ["なし", 5m], ["もも", 6m], ["ぶどう", 7m], .. Original[1..]];
        Assert.Equal(new PasteResult(1, 0, 3, 1, null), result);
        Assert.Equal(pasted, Values(sheet));
        Assert.Equal([null, 30, 30, 30, 30, null, null], sheet.Rows.Select(static x => x.Height));
        Assert.Equal(CellKind.Number, sheet.GetSettings(1, 1).Kind);
    }

    [Fact]
    public async Task TheRowsAreInsertedBelowTheSelectionAndInheritItsLastRow()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);

        var result = await Paste(cut, new CellRange(1, 0, 2, 1), "なし\t5\r\n", true);

        object?[][] pasted = [.. Original[..3], ["なし", 5m], Original[3]];
        Assert.Equal(new PasteResult(3, 0, 3, 1, null), result);
        Assert.Equal(pasted, Values(sheet));
        Assert.Equal([null, 30, null, null, null], sheet.Rows.Select(static x => x.Height));
        Assert.Equal(CellKind.Number, sheet.GetSettings(3, 1).Kind);
    }

    [Fact]
    public async Task OneValueFillsAsManyRowsAsSelected()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);

        var result = await Paste(cut, new CellRange(1, 0, 2, 1), "9", true);

        object?[][] pasted = [.. Original[..3], ["9", 9m], ["9", 9m], Original[3]];
        Assert.Equal(new PasteResult(3, 0, 4, 1, null), result);
        Assert.Equal(pasted, Values(sheet));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public async Task OneUndoTakesTheRowsAwayWithTheirValuesAndSelectsWhatWasSelected(bool below, int top)
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);
        var rules = sheet.Rules.ToArray();
        await Paste(cut, new CellRange(1, 0, 2, 0), "なし\t5\r\nもも\t6\r\nぶどう\t7\r\n", below);
        var pasted = Values(sheet);

        int[] selected = [1, 0, 2, 0];
        int[] area = [top, 0, top + 2, 1];
        Assert.Equal(selected, await Undo(cut, false));
        Assert.Equal(Original, Values(sheet));
        Assert.Equal(rules, sheet.Rules);
        Assert.False(cut.Instance.CanUndo);
        Assert.Equal(area, await Undo(cut, true));
        Assert.Equal(pasted, Values(sheet));
        Assert.False(cut.Instance.CanRedo);
    }

    [Fact]
    public async Task ThePasteTheInsertAndTheCellsAreReportedInThatOrder()
    {
        var sheet = FormSheet();
        var log = new List<string>();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.Pasting, x =>
            {
                log.Add($"Pasting {x.Range} {x.InsertedRows} {x.OverflowRows} {x.Values.Count} {sheet.RowCount}");
                x.AddRows = true;
            })
            .Add(x => x.RowsInserting, x => log.Add($"RowsInserting {x.Index} {x.Count} {sheet.RowCount}"))
            .Add(x => x.CellCommitted, x => log.Add($"{x.Reason} {x.Address} {sheet.RowCount}")));

        await Paste(cut, CellRange.Cell(2, 0), "なし\t5\r\nもも\t6\r\n", true);
        await cut.InvokeAsync(() => cut.Instance.PasteTextAsync(CellRange.Cell(1, 0), "a\t1\r\n"));

        string[] expected =
        [
            "Pasting A4:B5 2 0 2 4", "RowsInserting 3 2 4", "Paste A4 6", "Paste B4 6", "Paste A5 6", "Paste B5 6",
            "Pasting A2:B2 0 0 1 6", "Paste A2 6", "Paste B2 6"
        ];
        Assert.Equal(expected, log);
    }

    [Fact]
    public async Task NothingIsInsertedOrPastedWhenTheAppRefuses()
    {
        var notAllowed = await PasteHandledAsync(static _ => { }, static _ => { }, false);
        var byPasting = await PasteHandledAsync(static x => x.Cancel = true, static _ => { });
        var byInserting = await PasteHandledAsync(static _ => { }, static x => x.Cancel = true);

        var unchanged = new PasteResult(1, 0, 2, 0, null);
        Assert.Equal((unchanged, 0, 0, false), (notAllowed.Result, notAllowed.Pasting, notAllowed.Inserting, notAllowed.CanUndo));
        Assert.Equal((unchanged, 1, 0, false), (byPasting.Result, byPasting.Pasting, byPasting.Inserting, byPasting.CanUndo));
        Assert.Equal((unchanged, 1, 1, false), (byInserting.Result, byInserting.Pasting, byInserting.Inserting, byInserting.CanUndo));
        Assert.All([notAllowed, byPasting, byInserting], static x => Assert.Equal(Original, x.Values));
    }

    [Fact]
    public async Task TheRowsGoNextToTheSelectionWhereHandlersMovedIt()
    {
        var sheet = FormSheet();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.Pasting, _ =>
            {
                sheet.InsertRows(0, 1);
                sheet.InsertColumns(0, 1);
            })
            .Add(x => x.RowsInserting, _ => sheet.InsertRows(0, 1)));

        var result = await Paste(cut, CellRange.Cell(1, 0), "なし\t5\r\n", false);

        Assert.Equal(new PasteResult(3, 1, 3, 2, null), result);
        Assert.Equal("なし", sheet.GetValue(3, 1));
        Assert.Equal(5m, sheet.GetValue(3, 2));
        Assert.Equal("りんご", sheet.GetValue(4, 1));
        int[] selected = [3, 1, 3, 1];
        Assert.Equal(selected, await Undo(cut, false));
        Assert.Equal("りんご", sheet.GetValue(3, 1));
    }

    [Fact]
    public async Task NothingIsPastedWhenAHandlerTakesTheSelectedRowsOrThePastedColumnsAway()
    {
        var row = await PasteHandledAsync(static x => x.Sheet.DeleteRows(2, 1), static _ => { });
        var anchor = await PasteHandledAsync(static _ => { }, static x => x.Sheet.DeleteRows(1, 1));
        var column = await PasteHandledAsync(static _ => { }, static x => x.Sheet.DeleteColumns(1, 1));

        object?[][] withoutRow = [Original[0], Original[1], Original[3]];
        object?[][] withoutAnchor = [Original[0], .. Original[2..]];
        object?[][] withoutColumn = [["品名"], ["りんご"], ["みかん"], ["合計"]];
        Assert.Equal(withoutRow, row.Values);
        Assert.Equal(withoutAnchor, anchor.Values);
        Assert.Equal(withoutColumn, column.Values);
        Assert.All([row, anchor, column], static x => Assert.False(x.CanUndo));
    }

    [Fact]
    public async Task AtMostTenThousandRowsAreInsertedAndWhatDoesNotFitIsCut()
    {
        var sheet = new Sheet(1, 1);
        var inserting = new List<SheetRowsInsertingEventArgs>();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.Height, "300px")
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.RowsInserting, inserting.Add));

        var result = await Paste(cut, CellRange.Cell(0, 0), String.Concat(Enumerable.Range(1, 10002).Select(static x => $"{x}\tx\r\n")), false);

        Assert.Equal(new PasteResult(0, 0, 9999, 0, "シートからはみ出した分(2 行・1 列)は貼り付けませんでした"), result);
        Assert.Equal((0, 10000), (inserting[0].Index, inserting[0].Count));
        Assert.Equal(10001, sheet.RowCount);
        Assert.Equal("10000", sheet.GetValue(9999, 0));
    }

    [Fact]
    public async Task RowsThatInheritNoInputCellStayEmptyAndAreOneUndo()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);

        var result = await Paste(cut, CellRange.Cell(3, 0), "なし\t5\r\n", false);

        Assert.Equal(new PasteResult(3, 0, 3, 1, null), result);
        Assert.Equal(5, sheet.RowCount);
        Assert.Null(sheet.GetValue(3, 0));
        await Undo(cut, false);
        Assert.Equal(Original, Values(sheet));
        Assert.False(cut.Instance.CanUndo);
    }

    [Fact]
    public async Task AnEmptyTextInsertsNothing()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);

        await Paste(cut, CellRange.Cell(1, 0), string.Empty, false);

        Assert.Equal(Original, Values(sheet));
        Assert.False(cut.Instance.CanUndo);
    }

    private async Task<(PasteResult Result, object?[][] Values, int Pasting, int Inserting, bool CanUndo)> PasteHandledAsync(Action<SheetPastingEventArgs> pasting, Action<SheetRowsInsertingEventArgs> inserting, bool allow = true)
    {
        var sheet = FormSheet();
        var (pastings, insertings) = (0, 0);
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowInsertRows, allow)
            .Add(x => x.Pasting, x =>
            {
                pastings++;
                pasting(x);
            })
            .Add(x => x.RowsInserting, x =>
            {
                insertings++;
                inserting(x);
            }));

        var result = await Paste(cut, new CellRange(1, 0, 2, 0), "なし\t5\r\n", false).ConfigureAwait(true);
        return (result, Values(sheet), pastings, insertings, cut.Instance.CanUndo);
    }

    private static Sheet FormSheet()
    {
        var sheet = new Sheet(4, 2);
        sheet.Range("1:1").Configure(static c => c.Kind = CellKind.Label);
        sheet.Range("B2:B3").Configure(static c => c.Kind = CellKind.Number);
        sheet.Range("4:4").Configure(static c => c.Kind = CellKind.Label);
        sheet.Rows[1].Height = 30;
        sheet.SetValues(0, 0, Original);
        return sheet;
    }

    private static object?[][] Values(Sheet sheet) =>
        [.. Enumerable.Range(0, sheet.RowCount).Select(r => Enumerable.Range(0, sheet.ColumnCount).Select(c => sheet.GetValue(r, c)).ToArray())];

    private static Task<PasteResult> Paste(IRenderedComponent<MusselSheetView> cut, CellRange selection, string text, bool below) =>
        cut.InvokeAsync(() => cut.Instance.InsertTextAsync(selection, text, below));

    private static Task<int[]?> Undo(IRenderedComponent<MusselSheetView> cut, bool redo) =>
        cut.InvokeAsync(() => cut.Instance.UndoFromScriptAsync(redo));

    private IRenderedComponent<MusselSheetView> RenderSheet(Sheet sheet) =>
        Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowInsertRows, true));
}
