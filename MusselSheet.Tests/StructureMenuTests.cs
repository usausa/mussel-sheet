namespace MusselSheet;

using System.Collections.ObjectModel;

using MusselSheet.Internal;

public sealed class StructureMenuTests : BunitContext
{
    public StructureMenuTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task InsertRowsAboveInheritsTheSelectedRow()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);

        var result = await Change(cut, "insertRowsAbove", new CellRange(1, 1, 1, 1), 1, 1);

        int[] expected = [1, 1, 1, 1, 1, 1];
        Assert.Equal(expected, result);
        Assert.Equal(5, sheet.RowCount);
        Assert.Equal(CellKind.Number, sheet.GetSettings(1, 1).Kind);
        Assert.Equal(CellKind.Label, sheet.GetSettings(0, 1).Kind);
        Assert.Equal(30, sheet.Rows[1].Height);
        Assert.Null(sheet.GetValue(1, 1));
        Assert.Equal(3m, sheet.GetValue(2, 1));
    }

    [Fact]
    public async Task InsertRowsBelowAddsAsManyRowsAsSelectedAndSelectsThem()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);

        var result = await Change(cut, "insertRowsBelow", new CellRange(1, 0, 2, 1), 1, 0);

        int[] expected = [3, 0, 4, 1, 3, 0];
        Assert.Equal(expected, result);
        Assert.Equal(6, sheet.RowCount);
        Assert.Equal(CellKind.Number, sheet.GetSettings(3, 1).Kind);
        Assert.Equal(CellKind.Number, sheet.GetSettings(4, 1).Kind);
        Assert.Null(sheet.Rows[3].Height);
        Assert.Equal("合計", sheet.GetValue(5, 0));
        Assert.Equal(CellKind.Label, sheet.GetSettings(5, 1).Kind);
    }

    [Fact]
    public async Task InsertedRowsCanBeUndoneAndRedone()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);
        var original = sheet.Rules.ToArray();
        await Change(cut, "insertRowsBelow", new CellRange(1, 0, 1, 1), 1, 1);
        var inserted = sheet.Rows[2];

        int[] before = [1, 0, 1, 1];
        int[] after = [2, 0, 2, 1];
        Assert.Equal(before, await Undo(cut, false));
        Assert.Equal(4, sheet.RowCount);
        Assert.Equal(original, sheet.Rules);
        Assert.Equal(after, await Undo(cut, true));
        Assert.Same(inserted, sheet.Rows[2]);
        Assert.Equal(CellKind.Number, sheet.GetSettings(2, 1).Kind);
    }

    [Theory]
    [InlineData("insertRowsAbove", 2)]
    [InlineData("insertRowsBelow", 3)]
    public async Task UndoingAnInsertSelectsTheRowsWhereAHandlerMovedThem(string action, int index)
    {
        var sheet = FormSheet();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.RowsInserting, static e => InsertBefore(e.Sheet)));

        var result = await Change(cut, action, new CellRange(1, 0, 1, 1), 1, 1);

        int[] inserted = [index, 1, index, 2, index, 2];
        int[] selected = [2, 1, 2, 2];
        Assert.Equal(inserted, result);
        Assert.Equal(selected, await Undo(cut, false));
        Assert.Equal("りんご", sheet.GetValue(2, 1));
    }

    [Theory]
    [InlineData("insertColumnsLeft", 2)]
    [InlineData("insertColumnsRight", 3)]
    public async Task UndoingAnInsertSelectsTheColumnsWhereAHandlerMovedThem(string action, int index)
    {
        var sheet = FormSheet();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowInsertColumns, true)
            .Add(x => x.ColumnsInserting, static e => InsertBefore(e.Sheet)));

        var result = await Change(cut, action, new CellRange(1, 1, 2, 1), 2, 1);

        int[] inserted = [2, index, 3, index, 3, index];
        int[] selected = [2, 2, 3, 2];
        Assert.Equal(inserted, result);
        Assert.Equal(selected, await Undo(cut, false));
        Assert.Equal(3m, sheet.GetValue(2, 2));
    }

    [Theory]
    [InlineData("deleteRows", 0, new[] { 1, 1, 2, 2, 2, 2 }, new[] { 1, 1, 2, 2 })]
    [InlineData("deleteColumns", 1, new[] { 1, 1, 2, 1, 2, 1 }, new[] { 1, 2, 2, 2 })]
    public async Task UndoingADeleteSelectsTheCellsWhereAHandlerMovedThem(string action, int left, int[] deleted, int[] selected)
    {
        var sheet = FormSheet();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.AllowDeleteColumns, true)
            .Add(x => x.RowsDeleting, static e => InsertBefore(e.Sheet))
            .Add(x => x.ColumnsDeleting, static e => InsertBefore(e.Sheet)));

        var result = await Change(cut, action, new CellRange(0, left, 1, 1), 1, 1);

        Assert.Equal(deleted, result);
        Assert.Equal(selected, await Undo(cut, false));
        Assert.Equal(3m, sheet.GetValue(2, 2));
    }

    [Theory]
    [InlineData("deleteRows", 5, 4)]
    [InlineData("deleteColumns", 4, 5)]
    public async Task NothingIsDeletedWhenAHandlerInsertsInsideTheRowsOrColumns(string action, int rows, int columns)
    {
        var sheet = new Sheet(4, 4);
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.AllowDeleteColumns, true)
            .Add(x => x.RowsDeleting, static e => e.Sheet.InsertRows(1, 1))
            .Add(x => x.ColumnsDeleting, static e => e.Sheet.InsertColumns(1, 1)));

        var result = await Change(cut, action, new CellRange(0, 0, 1, 1), 0, 0);

        Assert.Null(result);
        Assert.Equal((rows, columns), (sheet.RowCount, sheet.ColumnCount));
        Assert.False(cut.Instance.CanUndo);
    }

    [Theory]
    [InlineData("insertRowsAbove", 1, 1, 1, 5, 3)]
    [InlineData("deleteRows", 1, 1, 1, 3, 3)]
    [InlineData("insertColumnsLeft", 0, 3, 0, 5, 3)]
    [InlineData("deleteColumns", 0, 3, 0, 5, 1)]
    public async Task ACommandOnWholeRowsOrColumnsRunsWhenAHandlerInsertsAcrossThem(string action, int top, int bottom, int right, int rows, int columns)
    {
        var sheet = FormSheet();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.AllowInsertColumns, true)
            .Add(x => x.AllowDeleteColumns, true)
            .Add(x => x.RowsInserting, static e => e.Sheet.InsertColumns(1, 1))
            .Add(x => x.RowsDeleting, static e => e.Sheet.InsertColumns(1, 1))
            .Add(x => x.ColumnsInserting, static e => e.Sheet.InsertRows(1, 1))
            .Add(x => x.ColumnsDeleting, static e => e.Sheet.InsertRows(1, 1)));

        var result = await Change(cut, action, new CellRange(top, 0, bottom, right), top, 0);

        Assert.NotNull(result);
        Assert.Equal((rows, columns), (sheet.RowCount, sheet.ColumnCount));
        Assert.True(cut.Instance.CanUndo);
    }

    [Fact]
    public async Task DeletedRowsComeBackWithTheirValuesErrorsHeightsAndSettings()
    {
        var sheet = FormSheet();
        sheet.Range("A2").Configure(c => c.MaxLength = 5);
        sheet.SetError(1, 0, "印");
        var row = sheet.Rows[1];
        var original = sheet.Rules.ToArray();
        var cut = RenderSheet(sheet);

        var result = await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 1);

        int[] expected = [1, 0, 1, 1, 1, 1];
        Assert.Equal(expected, result);
        Assert.Equal(3, sheet.RowCount);
        Assert.Equal("みかん", sheet.GetValue(1, 0));
        Assert.Null(sheet.GetSettings(1, 0).MaxLength);

        int[] restored = [1, 0, 1, 1];
        Assert.Equal(restored, await Undo(cut, false));
        Assert.Same(row, sheet.Rows[1]);
        Assert.Equal(3m, sheet.GetValue(1, 1));
        Assert.Equal("印", sheet.GetError(1, 0));
        Assert.Equal(30, sheet.Rows[1].Height);
        Assert.Equal(original, sheet.Rules);

        Assert.Equal(restored, await Undo(cut, true));
        Assert.Equal("みかん", sheet.GetValue(1, 0));
        await Undo(cut, false);
        Assert.Same(row, sheet.Rows[1]);
        Assert.Equal(original, sheet.Rules);
    }

    [Fact]
    public async Task UndoingADeleteKeepsRulesTheAppAddedAfterIt()
    {
        var sheet = FormSheet();
        sheet.Range("A2").Configure(c => c.MaxLength = 5);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 0);

        await cut.InvokeAsync(() => sheet.Range("3:3").Configure(c => c.ReadOnly = true));

        await Undo(cut, false);

        Assert.Equal(5, sheet.GetSettings(1, 0).MaxLength);
        Assert.False(sheet.GetSettings(1, 0).ReadOnly);
        Assert.True(sheet.GetSettings(3, 0).ReadOnly);
    }

    [Fact]
    public async Task UndoingADeleteAfterTheAppInsertsAColumnBringsBackTheSettingsOfTheRow()
    {
        var sheet = FormSheet();
        sheet.Range("A2").Configure(c => c.MaxLength = 5);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 0);

        await cut.InvokeAsync(() => sheet.InsertColumns(0, 1));
        await Undo(cut, false);

        Assert.Equal(5, sheet.GetSettings(1, 1).MaxLength);
        Assert.Equal(CellKind.Number, sheet.GetSettings(1, 2).Kind);
    }

    [Fact]
    public async Task UndoingADeleteAfterTheAppInsertsColumnsWithoutSettingsBringsBackTheSettingsOfTheColumn()
    {
        var sheet = new Sheet(2, 4);
        sheet.Range("B:B").Configure(c => c.Kind = CellKind.Number);
        sheet.Range("D:D").Configure(c => c.Kind = CellKind.Date);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteColumns", new CellRange(0, 1, 1, 1), 0, 1);

        await cut.InvokeAsync(() => sheet.InsertColumns(0, 1, inheritSettings: false));
        await Undo(cut, false);

        Assert.Equal(CellKind.Number, sheet.GetSettings(0, 2).Kind);
        Assert.Equal(CellKind.Date, sheet.GetSettings(0, 4).Kind);
    }

    [Fact]
    public async Task UndoingAnInsertKeepsTheSettingsARowTheAppAddedTookFromIt()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(2, 0, 2, 1), 2, 0);

        await cut.InvokeAsync(() => sheet.InsertRows(4, 1));
        await Undo(cut, false);

        Assert.Equal(CellKind.Number, sheet.GetSettings(3, 1).Kind);
        Assert.Equal(CellKind.Label, sheet.GetSettings(4, 1).Kind);
    }

    [Fact]
    public async Task UndoBringsBackTheSettingsOfRowsWhoseRowAboveWasDeletedNext()
    {
        var sheet = new Sheet(6, 2);
        sheet.Range("B4:B5").Configure(c => c.Kind = CellKind.Number);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(3, 0, 4, 1), 3, 0);
        await Change(cut, "deleteRows", new CellRange(2, 0, 2, 1), 2, 0);

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        await Undo(cut, false);
        await Undo(cut, false);

        CellKind[] expected = [CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Number, CellKind.Number, CellKind.Text];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetSettings(x.Index, 1).Kind));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoingADeleteAfterTheAppInsertsARowPutsItsMergeBackWhereTheRowGoes(bool behindAnotherDelete)
    {
        var sheet = new Sheet(6, 3);
        sheet.Range("A3:B3").Merge();
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(2, 0, 2, 2), 2, 0);
        if (behindAnotherDelete)
        {
            await Change(cut, "deleteRows", new CellRange(4, 0, 4, 2), 4, 0);
        }

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        await Undo(cut, false);
        if (behindAnotherDelete)
        {
            await Undo(cut, false);
        }

        CellRange[] expected = [new(3, 0, 3, 1)];
        Assert.Equal(expected, sheet.MergeAreas);
    }

    [Fact]
    public async Task UndoPutsBackTheMergeOfARowWhoseRowAboveWasDeletedNext()
    {
        var sheet = new Sheet(6, 3);
        sheet.Range("A4:B4").Merge();
        sheet.SetValue(2, 1, "x");
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(3, 0, 3, 2), 3, 0);
        await Change(cut, "deleteRows", new CellRange(2, 0, 2, 2), 2, 0);

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        await Undo(cut, false);
        await Undo(cut, false);

        CellRange[] expected = [new(4, 0, 4, 1)];
        Assert.Equal(expected, sheet.MergeAreas);
        Assert.Equal("x", sheet.GetValue(3, 1));
    }

    [Theory]
    [InlineData(false, 0, 2)]
    [InlineData(false, 1, 1)]
    [InlineData(false, 0, 4)]
    [InlineData(true, 0, 2)]
    [InlineData(true, 1, 1)]
    [InlineData(true, 0, 4)]
    public async Task ADeletedLineComesBackWhenTheAppDeletesTheLinesAroundIt(bool columns, int index, int count)
    {
        var sheet = new Sheet(6, 6);
        for (var i = 0; i < 6; i++)
        {
            sheet.SetValue(columns ? 0 : i, columns ? i : 0, i);
        }

        var cut = RenderSheet(sheet);
        await Change(cut, columns ? "deleteColumns" : "deleteRows", columns ? new CellRange(0, 2, 5, 2) : new CellRange(2, 0, 2, 5), 0, 0);
        await cut.InvokeAsync(() =>
        {
            if (columns)
            {
                sheet.DeleteColumns(index, count);
            }
            else
            {
                sheet.DeleteRows(index, count);
            }
        });
        var expected = Enumerable.Range(0, 6).Where(x => (x == 2) || (x - (x > 2 ? 1 : 0) < index) || (x - (x > 2 ? 1 : 0) >= index + count)).ToArray();

        await Undo(cut, false);
        Assert.Equal(expected, Values());
        await Undo(cut, true);
        Assert.Equal(expected.Where(static x => x != 2), Values());
        await Undo(cut, false);
        Assert.Equal(expected, Values());

        IEnumerable<int> Values() => Enumerable.Range(0, columns ? sheet.ColumnCount : sheet.RowCount).Select(i => sheet.GetValue<int>(columns ? 0 : i, columns ? i : 0));
    }

    [Fact]
    public async Task TheLastStepsFollowTheRowsAHandlerInsertsWhileAnotherIsUndone()
    {
        var sheet = new Sheet(6, 1);
        sheet.Range("A6").Configure(static c => c.Kind = CellKind.Number);
        for (var row = 0; row < 6; row++)
        {
            sheet.SetValue(row, 0, row);
        }

        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(5, 0, 5, 0), 5, 0);
        await Change(cut, "deleteRows", new CellRange(4, 0, 4, 0), 4, 0);
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);
        sheet.Changed += InsertOnce;
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.DeleteRows(4, 1));
        await Undo(cut, false);
        await Undo(cut, false);

        object?[] expected = [null, 0, 1, 2, 4, 5];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));
        Assert.Equal(CellKind.Number, sheet.GetSettings(5, 0).Kind);

        void InsertOnce(object? sender, SheetChangedEventArgs e)
        {
            sheet.Changed -= InsertOnce;
            sheet.InsertRows(0, 1, inheritSettings: false);
        }
    }

    [Fact]
    public async Task UndoFollowsTheRowsAHandlerInsertsWhileTheUserDeletesARow()
    {
        var sheet = NumberedRows(6);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(4, 0, 4, 0), 4, 0);
        sheet.Changed += InsertOnce;
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);
        await Undo(cut, false);
        await Undo(cut, false);

        object?[] expected = [null, 0, 1, 2, 3, 4, 5];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));

        void InsertOnce(object? sender, SheetChangedEventArgs e)
        {
            sheet.Changed -= InsertOnce;
            sheet.InsertRows(0, 1);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoTakesAwayTheInsertedLinesAroundTheOneTheAppPutBetweenThem(bool columns)
    {
        var sheet = NumberedLines(5, columns);
        var cut = RenderSheet(sheet);
        await Change(cut, columns ? "insertColumnsRight" : "insertRowsBelow", LinesFrom(0, 2, columns), 0, 0);
        await cut.InvokeAsync(() => SetValues(3, "a", "b", "c"));
        await cut.InvokeAsync(() => AppInsert(4));
        await cut.InvokeAsync(() => SetValues(4, "x"));
        await cut.InvokeAsync(() => AppInsert(0));

        var undone = await Undo(cut, false);

        object?[] without = [null, 0, 1, 2, "x", 3, 4];
        Assert.Equal(without, ValuesOf(sheet, columns));
        Assert.Equal(Expected(1, 3), undone);
        Assert.False(cut.Instance.CanUndo);

        var redone = await Undo(cut, true);

        object?[] with = [null, 0, 1, 2, "a", "x", "b", "c", 3, 4];
        Assert.Equal(with, ValuesOf(sheet, columns));
        Assert.Equal(Expected(4, 7), redone);
        Assert.False(cut.Instance.CanRedo);

        await cut.InvokeAsync(() => AppInsert(7));

        Assert.Equal(Expected(1, 3), await Undo(cut, false));
        object?[] withoutBoth = [null, 0, 1, 2, "x", null, 3, 4];
        Assert.Equal(withoutBoth, ValuesOf(sheet, columns));
        Assert.False(cut.Instance.CanUndo);

        await Undo(cut, true);

        object?[] withBoth = [null, 0, 1, 2, "a", "x", "b", null, "c", 3, 4];
        Assert.Equal(withBoth, ValuesOf(sheet, columns));
        Assert.False(cut.Instance.CanRedo);

        void AppInsert(int index)
        {
            if (columns)
            {
                sheet.InsertColumns(index, 1);
            }
            else
            {
                sheet.InsertRows(index, 1);
            }
        }

        void SetValues(int first, params string[] values)
        {
            for (var i = 0; i < values.Length; i++)
            {
                sheet.SetValue(columns ? 0 : first + i, columns ? first + i : 0, values[i]);
            }
        }

        int[] Expected(int first, int last) => columns ? [0, first, 0, last] : [first, 0, last, 0];
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AStepSelectsTheSameCellsAfterTheAppInsertsAcrossItsLines(bool columns, bool deletes)
    {
        var sheet = new Sheet(6, 6);
        var cut = RenderSheet(sheet);
        var action = (columns, deletes) switch
        {
            (false, false) => "insertRowsAbove",
            (false, true) => "deleteRows",
            (true, false) => "insertColumnsLeft",
            (true, true) => "deleteColumns"
        };
        await Change(cut, action, new CellRange(1, 1, 2, 2), 1, 1);
        await cut.InvokeAsync(() => AppInsert(0));

        Assert.Equal(Expected(2, 3), await Undo(cut, false));

        await cut.InvokeAsync(() => AppInsert(3));

        Assert.Equal(Expected(2, 4), await Undo(cut, true));
        Assert.Equal(Expected(2, 4), await Undo(cut, false));

        void AppInsert(int index)
        {
            if (columns)
            {
                sheet.InsertRows(index, 1);
            }
            else
            {
                sheet.InsertColumns(index, 1);
            }
        }

        int[] Expected(int first, int last) => columns ? [first, 1, last, 2] : [1, first, 2, last];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepSelectsTheSamePlaceWhenTheAppDeletedAnEndOfItsCellsAcrossItsLines(bool columns)
    {
        var sheet = new Sheet(6, 6);
        var cut = RenderSheet(sheet);
        await Change(cut, columns ? "insertColumnsLeft" : "insertRowsAbove", new CellRange(2, 2, 5, 5), 2, 2);
        await cut.InvokeAsync(() =>
        {
            if (columns)
            {
                sheet.InsertRows(0, 1);
                sheet.DeleteRows(6, 1);
            }
            else
            {
                sheet.InsertColumns(0, 1);
                sheet.DeleteColumns(6, 1);
            }
        });

        int[] expected = [2, 2, 5, 5];
        Assert.Equal(expected, await Undo(cut, false));
    }

    [Fact]
    public async Task TheLinesOfASplitStepSelectTheSameCellsAcrossThem()
    {
        var sheet = NumberedRows(5, 4);
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(0, 1, 1, 2), 0, 1);
        await cut.InvokeAsync(() => sheet.InsertRows(3, 1));
        await cut.InvokeAsync(() => sheet.InsertColumns(1, 1));

        int[] before = [0, 2, 1, 3];
        int[] after = [2, 2, 4, 3];
        Assert.Equal(before, await Undo(cut, false));
        Assert.Equal(after, await Undo(cut, true));
    }

    [Fact]
    public async Task RedoingADeleteThatTheAppSplitSelectsThePlaceOfItsRows()
    {
        var sheet = NumberedRows(6);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(1, 0, 3, 0), 1, 0);
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.InsertRows(2, 1));
        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));

        int[] expected = [2, 0, 4, 0];
        Assert.Equal(expected, await Undo(cut, true));
    }

    [Fact]
    public async Task RedoOfASplitInsertSelectsItsPlaceWhenOnlySomeOfItsRowsComeBack()
    {
        var sheet = NumberedRows(5, 2);
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(0, 0, 2, 0), 0, 0);
        await cut.InvokeAsync(() => sheet.InsertRows(4, 1));
        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.Range("B4:B5").Merge());

        int[] expected = [3, 0, 6, 0];
        Assert.Equal(expected, await Undo(cut, true));
        Assert.Equal(9, sheet.RowCount);
    }

    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 7)]
    public async Task ASplitInsertGoesByItsRunsOfRowsAfterItWasUndoneOnce(bool undoes, int rows)
    {
        var sheet = NumberedRows(5, 2);
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(0, 0, 2, 0), 0, 0);
        var (first, second) = (sheet.Rows[3], sheet.Rows[4]);
        await cut.InvokeAsync(() => sheet.InsertRows(4, 1));
        if (undoes)
        {
            await Undo(cut, false);
            await Undo(cut, true);
        }

        await cut.InvokeAsync(() => sheet.DeleteRows(6, 1));
        await Undo(cut, false);

        Assert.Equal(rows, sheet.RowCount);
        Assert.Equal(!undoes, sheet.Contains(first));
        Assert.True(sheet.Contains(second));
        await Undo(cut, true);
        Assert.Equal(8, sheet.RowCount);
        Assert.True(sheet.Contains(first));
    }

    [Fact]
    public async Task UndoingAnInsertSelectsTheRowsOfTheSelectionAfterTheAppInsertsBetweenThem()
    {
        var sheet = NumberedRows(5, 2);
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(1, 0, 2, 1), 1, 0);
        await cut.InvokeAsync(() => sheet.InsertRows(2, 1));

        int[] before = [1, 0, 3, 1];
        int[] after = [4, 0, 5, 1];
        Assert.Equal(before, await Undo(cut, false));
        Assert.Equal(after, await Undo(cut, true));
    }

    [Theory]
    [InlineData("insertRowsAbove", 0, null)]
    [InlineData("insertColumnsLeft", 0, null)]
    [InlineData("insertRowsAbove", 1, new[] { 1, 0, 1, 0 })]
    [InlineData("insertColumnsLeft", 1, new[] { 0, 1, 0, 1 })]
    public async Task AnInsertRunsWhenAHandlerDeletesTheLinesOfTheSelectionAcrossIt(string action, int left, int[]? selected)
    {
        var sheet = new Sheet(3, 3);
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.AllowInsertColumns, true)
            .Add(x => x.RowsInserting, e => e.Sheet.DeleteColumns(left, 3 - left))
            .Add(x => x.ColumnsInserting, e => e.Sheet.DeleteRows(left, 3 - left)));

        await Change(cut, action, new CellRange(1, 1, 1, 1), 1, 1);
        Assert.Equal(4, Math.Max(sheet.RowCount, sheet.ColumnCount));

        Assert.Equal(selected, await Undo(cut, false));
        Assert.Equal(3, Math.Max(sheet.RowCount, sheet.ColumnCount));
    }

    [Fact]
    public async Task UndoOfRowsTheAppSplitKeepsTheSettingsInPlaceAfterAStepWithoutEffect()
    {
        var sheet = NumberedRows(6);
        sheet.Range("A4").Configure(static c => c.MaxLength = 5);
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(2, 0, 3, 0), 2, 0);
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);
        await cut.InvokeAsync(() => sheet.InsertRows(4, 1, inheritSettings: false));
        await cut.InvokeAsync(() => sheet.Range("A1:A2").Merge());
        await Undo(cut, false);
        var seen = new List<string>();
        sheet.Changed += (_, _) => seen.Add(Limits());

        await Undo(cut, false);
        await Undo(cut, true);

        string[] expected = ["--55---", "--5---", "--55---", "--55-5--"];
        Assert.Equal(expected, seen);

        string Limits() => String.Concat(sheet.Rows.Select(x => sheet.GetSettings(x.Index, 0).MaxLength is { } limit ? $"{limit}" : "-"));
    }

    [Fact]
    public async Task RowsTheAppSplitComeBackAsNeighborsOfTheRowsBelowThem()
    {
        var sheet = NumberedRows(4);
        sheet.Range("A3").Configure(static c => c.MaxLength = 5);
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsAbove", new CellRange(2, 0, 3, 0), 2, 0);
        await cut.InvokeAsync(() => sheet.InsertRows(3, 1));
        await Undo(cut, false);
        var sources = new List<int?>();
        sheet.Changed += (_, e) => sources.Add(e.InheritedFrom);

        await Undo(cut, true);

        int?[] below = [3, 5];
        int?[] expected = [null, null, 5, 5, 5, 5, null];
        Assert.Equal(below, sources);
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetSettings(x.Index, 0).MaxLength));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RedoTakesAwayTheDeletedLinesAroundTheOneTheAppPutBetweenThem(bool columns)
    {
        var sheet = NumberedLines(5, columns);
        var cut = RenderSheet(sheet);
        await Change(cut, columns ? "deleteColumns" : "deleteRows", LinesFrom(1, 3, columns), 0, 0);
        await Undo(cut, false);
        await cut.InvokeAsync(() =>
        {
            if (columns)
            {
                sheet.InsertColumns(3, 1);
                sheet.InsertColumns(2, 1);
            }
            else
            {
                sheet.InsertRows(3, 1);
                sheet.InsertRows(2, 1);
            }
        });

        var redone = await Undo(cut, true);

        object?[] without = [0, null, null, 4];
        int[] taken = columns ? [0, 1, 0, 3] : [1, 0, 3, 0];
        Assert.Equal(without, ValuesOf(sheet, columns));
        Assert.Equal(taken, redone);
        Assert.False(cut.Instance.CanRedo);

        var undone = await Undo(cut, false);

        object?[] with = [0, 1, null, 2, null, 3, 4];
        int[] put = columns ? [0, 1, 0, 5] : [1, 0, 5, 0];
        Assert.Equal(with, ValuesOf(sheet, columns));
        Assert.Equal(put, undone);
        Assert.False(cut.Instance.CanUndo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoLeavesTheInsertedLinesAroundTheOneTheAppPutBetweenThemWhenNoOtherLineShows(bool columns)
    {
        var sheet = NumberedLines(4, columns);
        var cut = RenderSheet(sheet);
        await Change(cut, columns ? "insertColumnsRight" : "insertRowsBelow", LinesFrom(0, 1, columns), 0, 0);
        await cut.InvokeAsync(() =>
        {
            if (columns)
            {
                sheet.InsertColumns(3, 1);
            }
            else
            {
                sheet.InsertRows(3, 1);
            }

            foreach (var index in (int[])[0, 1, 3, 5, 6])
            {
                ISizedLine line = columns ? sheet.Columns[index] : sheet.Rows[index];
                line.Hidden = true;
            }
        });

        Assert.Null(await Undo(cut, false));
        Assert.Equal(7, columns ? sheet.ColumnCount : sheet.RowCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoLeavesTheInsertedLinesWhenTheAppRemovedOneOfThem(bool columns)
    {
        var sheet = NumberedLines(4, columns);
        var cut = RenderSheet(sheet);
        await Change(cut, columns ? "insertColumnsRight" : "insertRowsBelow", LinesFrom(0, 2, columns), 0, 0);
        await cut.InvokeAsync(() =>
        {
            if (columns)
            {
                sheet.DeleteColumns(4, 1);
            }
            else
            {
                sheet.DeleteRows(4, 1);
            }
        });

        Assert.Null(await Undo(cut, false));
        Assert.Equal(6, columns ? sheet.ColumnCount : sheet.RowCount);
    }

    [Fact]
    public async Task RedoFollowsTheSheetAfterTheAppPutARowBetweenTheInsertedRowsAndTookItOut()
    {
        var sheet = NumberedRows(4);
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(0, 0, 1, 0), 0, 0);
        await cut.InvokeAsync(() => sheet.SetValue(2, 0, "a"));
        await Change(cut, "insertRowsBelow", new CellRange(4, 0, 4, 0), 4, 0);
        await cut.InvokeAsync(() => sheet.SetValue(5, 0, "b"));
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.InsertRows(3, 1));
        await cut.InvokeAsync(() => sheet.DeleteRows(3, 1));
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.InsertRows(3, 1));
        await Undo(cut, true);
        await Undo(cut, true);

        object?[] expected = [0, 1, "a", null, 2, "b", null, 3];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));
    }

    [Fact]
    public async Task RedoPutsRowsBelowTheOnesTheAppInsertedAboveTheRowTheyReplaced()
    {
        var sheet = NumberedRows(4);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(2, 0, 2, 0), 2, 0);
        await Change(cut, "insertRowsBelow", new CellRange(1, 0, 1, 0), 1, 0);
        await cut.InvokeAsync(() => sheet.SetValue(2, 0, "a"));
        await Undo(cut, false);
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.InsertRows(2, 1));
        await Undo(cut, true);
        await Undo(cut, true);

        object?[] expected = [0, 1, null, "a", 3];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));
    }

    [Fact]
    public async Task RedoPutsARowAboveTheOneTheAppInsertedInItsPlaceBelowADeletedRow()
    {
        var sheet = NumberedRows(5);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);
        await Change(cut, "insertRowsBelow", new CellRange(1, 0, 1, 0), 1, 0);
        await cut.InvokeAsync(() => sheet.SetValue(2, 0, "a"));
        await Undo(cut, false);
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.InsertRows(3, 1));
        await Undo(cut, true);
        await Undo(cut, true);

        object?[] expected = [0, 2, "a", null, 3, 4];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));
    }

    [Fact]
    public async Task ARowComesBackBelowTheRowAnotherViewTookOutAndPutBackAboveIt()
    {
        var sheet = NumberedRows(5);
        var (cut, other) = (RenderSheet(sheet), RenderSheet(sheet));
        await Change(cut, "deleteRows", new CellRange(2, 0, 2, 0), 2, 0);
        await Change(other, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);
        await Undo(other, false);
        await Undo(cut, false);
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);
        await Change(other, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);
        await Undo(other, false);
        await Undo(cut, false);

        object?[] expected = [0, 1, 2, 3, 4];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));
    }

    [Fact]
    public async Task AColumnComesBackRightOfTheColumnAnotherViewTookOutAndPutBackLeftOfIt()
    {
        var sheet = new Sheet(1, 5);
        for (var column = 0; column < 5; column++)
        {
            sheet.SetValue(0, column, column);
        }

        var (cut, other) = (RenderSheet(sheet), RenderSheet(sheet));
        await Change(cut, "deleteColumns", new CellRange(0, 2, 0, 2), 0, 2);
        await Change(other, "deleteColumns", new CellRange(0, 1, 0, 1), 0, 1);
        await Undo(other, false);
        await Undo(cut, false);
        await Change(cut, "deleteColumns", new CellRange(0, 1, 0, 1), 0, 1);
        await Change(other, "deleteColumns", new CellRange(0, 1, 0, 1), 0, 1);
        await Undo(other, false);
        await Undo(cut, false);

        object?[] expected = [0, 1, 2, 3, 4];
        Assert.Equal(expected, sheet.Columns.Select(x => sheet.GetValue(0, x.Index)));
    }

    [Fact]
    public async Task ARowComesBackBetweenTheRowsAnotherViewTookOutAndPutBackAroundIt()
    {
        var sheet = NumberedRows(6);
        var (cut, other) = (RenderSheet(sheet), RenderSheet(sheet));
        await Change(cut, "deleteRows", new CellRange(3, 0, 3, 0), 3, 0);
        await Change(other, "deleteRows", new CellRange(2, 0, 4, 0), 2, 0);
        await Undo(other, false);
        await Undo(cut, false);

        object?[] expected = [0, 1, 2, 3, 4, 5];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));
    }

    [Fact]
    public async Task AnInsertedRowAnotherViewTookOutAndPutBackDoesNotMoveTheStepsBeforeIt()
    {
        var sheet = NumberedRows(5);
        var (cut, other) = (RenderSheet(sheet), RenderSheet(sheet));
        await Change(cut, "deleteRows", new CellRange(3, 0, 3, 0), 3, 0);
        await Change(cut, "insertRowsBelow", new CellRange(0, 0, 0, 0), 0, 0);
        await Change(other, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);
        await Undo(other, false);
        await Undo(cut, false);
        await Undo(cut, false);

        object?[] expected = [0, 1, 2, 3, 4];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));
    }

    [Fact]
    public async Task RedoBringsBackTheSettingsAfterTheAppTookOutTheRowThatStoppedTheStepBeforeIt()
    {
        var sheet = NumberedRows(6);
        sheet.Range("A4").Configure(static c => c.MaxLength = 5);
        sheet.Range("A1").Configure(static c => c.MaxLength = 3);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(1, 0, 2, 0), 1, 0);
        await Change(cut, "insertRowsBelow", new CellRange(3, 0, 3, 0), 3, 0);
        await cut.InvokeAsync(() => sheet.Range("A5").Configure(static c => c.MaxLength = 7));
        await Undo(cut, false);
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.InsertRows(2, 1, inheritSettings: false));
        await Undo(cut, true);
        await Undo(cut, true);
        await Undo(cut, false);
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.DeleteRows(2, 1));
        await Undo(cut, true);
        await Undo(cut, true);

        object?[] values = [0, 3, 4, 5, null];
        int?[] lengths = [3, 5, null, null, 7];
        Assert.Equal(values, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));
        Assert.Equal(lengths, sheet.Rows.Select(x => sheet.GetSettings(x.Index, 0).MaxLength));
    }

    [Fact]
    public async Task ALaterStepKeepsItsPlaceWhenTheStepsBeforeItHadNoEffectAndWereUndone()
    {
        var sheet = NumberedRows(5, 2);
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(0, 0, 0, 0), 0, 0);
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);
        await Change(cut, "insertRowsBelow", new CellRange(3, 0, 3, 0), 3, 0);
        await Replay(false);
        await cut.InvokeAsync(() => sheet.Range("B1:B2").Merge());
        await Replay(true);
        await Replay(false);
        await cut.InvokeAsync(() => sheet.Range("B1:B2").Unmerge());
        await Replay(true);

        object?[] expected = [0, 1, 2, 3, null, 4];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));

        async Task Replay(bool redo)
        {
            for (var i = 0; i < 3; i++)
            {
                await Undo(cut, redo).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task ALaterStepFollowsTheAppWhileTheStepBeforeItCannotBeUndone()
    {
        var sheet = NumberedRows(5);
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(0, 0, 1, 0), 0, 0);
        await Change(cut, "insertRowsBelow", new CellRange(5, 0, 5, 0), 5, 0);
        await cut.InvokeAsync(() => sheet.SetValue(6, 0, "a"));
        await Undo(cut, false);
        await cut.InvokeAsync(() => sheet.InsertRows(3, 1));
        await cut.InvokeAsync(() => HideOthers(true));
        await Undo(cut, false);
        Assert.Equal(8, sheet.RowCount);
        await cut.InvokeAsync(() => HideOthers(false));
        await cut.InvokeAsync(() => sheet.InsertRows(sheet.RowCount, 1));
        await cut.InvokeAsync(() => sheet.DeleteRows(3, 1));
        await Undo(cut, true);
        await Undo(cut, true);

        object?[] expected = [0, 1, null, null, 2, 3, "a", 4, null];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetValue(x.Index, 0)));

        void HideOthers(bool hidden)
        {
            foreach (var row in sheet.Rows.Where(static x => x.Index is not (2 or 4)))
            {
                row.Hidden = hidden;
            }
        }
    }

    [Fact]
    public async Task UndoingADeleteDoesNotGiveItsSettingsToTheRowTheAppAddedInItsPlace()
    {
        var sheet = new Sheet(4, 1);
        sheet.Range("A2:A4").Configure(static c => c.MaxLength = 5);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(1, 0, 2, 0), 1, 0);
        await cut.InvokeAsync(() => sheet.InsertRows(1, 1));
        await Undo(cut, false);

        int?[] expected = [null, 5, 5, null, 5];
        Assert.Equal(expected, sheet.Rows.Select(x => sheet.GetSettings(x.Index, 0).MaxLength));
    }

    [Fact]
    public async Task AStepWithoutEffectLeavesTheSettingsOfTheStepBeforeItWhenItGoesBack()
    {
        var sheet = new Sheet(6, 1);
        sheet.Range("A5").Configure(static c => c.Kind = CellKind.Number);
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(4, 0, 4, 0), 4, 0);
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 0), 1, 0);

        await cut.InvokeAsync(() => sheet.Range("A1:A2").Merge());
        await Undo(cut, false);
        await Undo(cut, true);
        await cut.InvokeAsync(() => sheet.Range("A1:A2").Unmerge());
        await Undo(cut, false);
        await Undo(cut, false);

        Assert.Equal(6, sheet.RowCount);
        Assert.Equal(CellKind.Number, sheet.GetSettings(4, 0).Kind);
    }

    [Fact]
    public async Task TheMergeOfARowComesBackAfterTheRowsOfALaterStepLeaveAroundARowOfTheApp()
    {
        var sheet = new Sheet(6, 2);
        sheet.Range("A5:B5").Merge();
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(4, 0, 4, 1), 4, 0);
        await Change(cut, "insertRowsAbove", new CellRange(1, 0, 2, 1), 1, 0);

        await cut.InvokeAsync(() => sheet.InsertRows(2, 1));
        await Undo(cut, false);
        Assert.Equal(6, sheet.RowCount);
        await Undo(cut, false);

        CellRange[] expected = [new(5, 0, 5, 1)];
        Assert.Equal(7, sheet.RowCount);
        Assert.Equal(expected, sheet.MergeAreas);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoingADeleteAfterTheAppMergesCellsElsewherePutsBackBothMerges(bool insertedAfter)
    {
        var sheet = new Sheet(6, 3);
        sheet.Range("A3:B3").Merge();
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(2, 0, 2, 2), 2, 0);

        await cut.InvokeAsync(() => sheet.Range("A4:B4").Merge());
        if (insertedAfter)
        {
            await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        }

        await Undo(cut, false);

        CellRange[] expected = insertedAfter ? [new(3, 0, 3, 1), new(5, 0, 5, 1)] : [new(2, 0, 2, 1), new(4, 0, 4, 1)];
        Assert.Equal(expected, sheet.MergeAreas.OrderBy(static x => x.Top));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepDoesNothingWhenTheAppMergedCellsAcrossWhereItsLinesGoBack(bool columns)
    {
        var sheet = new Sheet(5, 5);
        sheet.SetValue(2, 2, "c");
        var cut = RenderSheet(sheet);
        if (columns)
        {
            await Change(cut, "deleteColumns", new CellRange(0, 2, 4, 2), 0, 2);
            await cut.InvokeAsync(() => sheet.Range("B3:C3").Merge());
        }
        else
        {
            await Change(cut, "deleteRows", new CellRange(2, 0, 2, 4), 2, 0);
            await cut.InvokeAsync(() => sheet.Range("C2:C3").Merge());
        }

        var merges = sheet.MergeAreas.ToArray();
        await Undo(cut, false);
        Assert.Equal(4, columns ? sheet.ColumnCount : sheet.RowCount);
        Assert.Equal(merges, sheet.MergeAreas);

        await Undo(cut, true);
        Assert.Equal(4, columns ? sheet.ColumnCount : sheet.RowCount);
        Assert.Equal(merges, sheet.MergeAreas);
    }

    [Fact]
    public async Task AMergeThatSpannedTheDeletedRowsComesBackWholeAfterTheAppMergesElsewhere()
    {
        var sheet = new Sheet(6, 3);
        sheet.Range("A1:A5").Merge();
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(2, 1, 2, 2), 2, 1);

        await cut.InvokeAsync(() => sheet.Range("C1:C2").Merge());
        await Undo(cut, false);

        CellRange[] expected = [new(0, 0, 4, 0), new(0, 2, 1, 2)];
        Assert.Equal(6, sheet.RowCount);
        Assert.Equal(expected, sheet.MergeAreas.OrderBy(static x => x.Left));
    }

    [Fact]
    public async Task AMergeTheAppRemovedAfterAStepDoesNotComeBack()
    {
        var sheet = new Sheet(6, 3);
        sheet.Range("A3:B4").Merge();
        sheet.Range("A6:B6").Merge();
        var cut = RenderSheet(sheet);
        await Change(cut, "deleteRows", new CellRange(3, 0, 3, 2), 3, 0);

        await cut.InvokeAsync(() => sheet.Range("A3:B3").Unmerge());
        await Undo(cut, false);

        CellRange[] expected = [new(5, 0, 5, 1)];
        Assert.Equal(expected, sheet.MergeAreas);
    }

    [Fact]
    public async Task RedoingAnInsertAfterTheAppInsertsRowsBringsBackTheSettingsOfTheRow()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(1, 0, 1, 1), 1, 0);
        await cut.InvokeAsync(() => sheet.Range("A3").Configure(c => c.MaxLength = 3));
        await Undo(cut, false);

        await cut.InvokeAsync(() => sheet.InsertRows(0, 1));
        await Undo(cut, true);

        Assert.Equal(3, sheet.GetSettings(3, 0).MaxLength);
    }

    [Fact]
    public async Task RedoingAnInsertAfterTheAppAddsARowKeepsTheSettingsTheRowTook()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);
        await Change(cut, "insertRowsBelow", new CellRange(1, 0, 1, 1), 1, 0);
        await Undo(cut, false);

        await cut.InvokeAsync(() => sheet.AddRows(1));
        await Undo(cut, true);

        Assert.Equal(CellKind.Number, sheet.GetSettings(2, 1).Kind);
        Assert.Equal(CellKind.Label, sheet.GetSettings(5, 1).Kind);
    }

    [Fact]
    public async Task EditsBeforeADeleteCanStillBeUndone()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(1, 1, "9", true));
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 1);

        await Undo(cut, false);
        int[] cell = [1, 1, 1, 1];
        Assert.Equal(cell, await Undo(cut, false));
        Assert.Equal(3m, sheet.GetValue(1, 1));
    }

    [Fact]
    public async Task ColumnsCanBeInsertedAndDeletedAndUndone()
    {
        var sheet = new Sheet(2, 3);
        sheet.Range("A:A").Configure(c => c.Kind = CellKind.Label);
        sheet.Range("B:B").Configure(c => c.Kind = CellKind.Number);
        sheet.Columns[1].Width = 120;
        sheet.SetValues(0, 0, [["名前", 1m, "x"], ["値", 2m, "y"]]);
        var cut = RenderSheet(sheet);

        var inserted = await Change(cut, "insertColumnsLeft", new CellRange(0, 1, 1, 1), 0, 1);

        int[] expected = [0, 1, 1, 1, 0, 1];
        Assert.Equal(expected, inserted);
        Assert.Equal(4, sheet.ColumnCount);
        Assert.Equal(CellKind.Number, sheet.GetSettings(0, 1).Kind);
        Assert.Equal(120, sheet.Columns[1].Width);
        Assert.Equal(1m, sheet.GetValue(0, 2));

        var column = sheet.Columns[2];
        await Change(cut, "deleteColumns", new CellRange(0, 2, 1, 2), 0, 2);
        Assert.Equal("x", sheet.GetValue(0, 2));
        await Undo(cut, false);
        Assert.Same(column, sheet.Columns[2]);
        Assert.Equal(2m, sheet.GetValue(1, 2));
        Assert.Equal(CellKind.Number, sheet.GetSettings(1, 2).Kind);

        await Undo(cut, false);
        Assert.Equal(3, sheet.ColumnCount);
        Assert.Equal(1m, sheet.GetValue(0, 1));
    }

    [Fact]
    public async Task OperationsNeedTheirSettingAndTheAppCanCancelThem()
    {
        var sheet = FormSheet();
        var seen = new List<SheetStructureChangingEventArgs>();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.RowsInserting, e =>
            {
                seen.Add(e);
                e.Cancel = true;
            })
            .Add(x => x.RowsDeleting, e =>
            {
                seen.Add(e);
                e.Cancel = true;
            }));

        Assert.Null(await Change(cut, "insertRowsAbove", new CellRange(1, 0, 2, 1), 1, 0));
        Assert.Null(await Change(cut, "deleteRows", new CellRange(2, 0, 2, 1), 2, 0));

        Assert.Null(await Change(cut, "insertColumnsLeft", new CellRange(1, 0, 1, 0), 1, 0));

        Assert.Equal(2, seen.Count);
        Assert.IsType<SheetRowsInsertingEventArgs>(seen[0]);
        Assert.Equal(1, seen[0].Index);
        Assert.Equal(2, seen[0].Count);
        Assert.IsType<SheetRowsDeletingEventArgs>(seen[1]);
        Assert.Equal(2, seen[1].Index);
        Assert.Equal(1, seen[1].Count);
        Assert.Equal(4, sheet.RowCount);
        Assert.Equal(2, sheet.ColumnCount);
        Assert.False(cut.Instance.CanUndo);
    }

    [Fact]
    public async Task EveryRowOrColumnCannotBeDeleted()
    {
        var sheet = FormSheet();
        var cut = RenderSheet(sheet);

        Assert.Null(await Change(cut, "deleteRows", new CellRange(0, 0, 3, 1), 0, 0));
        Assert.Null(await Change(cut, "deleteColumns", new CellRange(0, 0, 3, 1), 0, 0));

        Assert.Equal(4, sheet.RowCount);
        Assert.Equal(2, sheet.ColumnCount);
    }

    [Fact]
    public async Task RestoredCellsShowTheCurrentValueOfTheirBinding()
    {
        var sheet = FormSheet();
        var target = new ObjectBindingEdgeTests.Line { Name = "りんご" };
        using var binding = sheet.Bind(target).Cell("A2", static x => x.Name);
        var cut = RenderSheet(sheet);

        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 1);
        target.Name = "ぶどう";
        await Undo(cut, false);
        var restoredRow = sheet.GetValue(1, 0);
        await Change(cut, "deleteColumns", new CellRange(0, 0, 3, 0), 0, 0);
        target.Name = "もも";
        await Undo(cut, false);

        Assert.Equal("ぶどう", restoredRow);
        Assert.Equal("もも", sheet.GetValue(1, 0));
    }

    [Fact]
    public async Task RestoredCellsKeepTheirErrorMarksWhileThePropertyIsUnchanged()
    {
        var sheet = FormSheet();
        var target = new Stock { Quantity = 10m };
        using var binding = sheet.Bind(target).Cell("B2", static x => x.Quantity);
        var cut = RenderSheet(sheet);
        await cut.InvokeAsync(() => cut.Instance.PasteTextAsync(new CellRange(1, 1, 1, 1), "12個"));
        var pasted = Read();

        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 1);
        await Undo(cut, false);
        var row = Read();
        await Change(cut, "deleteColumns", new CellRange(0, 1, 3, 1), 0, 1);
        await Undo(cut, false);
        var column = Read();
        await Undo(cut, true);
        target.Quantity = 20m;
        await Undo(cut, false);
        var changed = Read();

        Assert.Equal(("12個", JapaneseTexts.Default.Number), pasted);
        Assert.Equal(pasted, row);
        Assert.Equal(pasted, column);
        Assert.Equal((20m, null), changed);

        (object? Value, string? Error) Read() => (sheet.GetValue(1, 1), sheet.GetError(1, 1));
    }

    [Fact]
    public async Task RestoredRowsOfAListKeepTheirErrorMarksWhileThePropertyIsUnchanged()
    {
        var sheet = FormSheet();
        var target = new Warehouse { Stocks = { new Stock { Name = "りんご", Quantity = 10m }, new Stock { Name = "みかん", Quantity = 5m } } };
        using var binding = sheet.Bind(target).Rows("A2:B3", static x => x.Stocks, static rows => rows
            .Column("A", static x => x.Name)
            .Column("B", static x => x.Quantity));
        var cut = RenderSheet(sheet);
        await cut.InvokeAsync(() => cut.Instance.PasteTextAsync(new CellRange(1, 1, 2, 1), "12個\r\n100"));
        var pasted = Read();

        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 1);
        await Undo(cut, false);
        var row = Read();
        await Change(cut, "deleteColumns", new CellRange(0, 1, 3, 1), 0, 1);
        await Undo(cut, false);
        var column = Read();
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 1);
        await Change(cut, "deleteColumns", new CellRange(0, 1, 2, 1), 0, 1);
        await Undo(cut, false);
        await Undo(cut, false);
        var both = Read();
        await Undo(cut, true);
        target.Removed!.Quantity = 20m;
        await Undo(cut, false);
        var changed = Read();

        Assert.Equal(("12個", JapaneseTexts.Default.Number, 100m), pasted);
        Assert.Equal(pasted, row);
        Assert.Equal(pasted, column);
        Assert.Equal(pasted, both);
        Assert.Equal((20m, null, 100m), changed);

        (object? Value, string? Error, object? Next) Read() => (sheet.GetValue(1, 1), sheet.GetError(1, 1), sheet.GetValue(2, 1));
    }

    [Fact]
    public async Task ErrorMarksComeBackWhenOtherColumnsAndRowsWereRemovedBetween()
    {
        var sheet = new Sheet(4, 4);
        sheet.Range("B:C").Configure(static c => c.Kind = CellKind.Number);
        var target = new Warehouse { Stocks = { new Stock { Quantity = 10m, Spare = 3m }, new Stock { Quantity = 5m } } };
        var single = new Stock { Quantity = 7m };
        using var list = sheet.Bind(target).Rows("A2:D3", static x => x.Stocks, static rows => rows
            .Column("C", static x => x.Spare)
            .Column("B", static x => x.Quantity));
        using var cell = sheet.Bind(single).Cell("B1", static x => x.Quantity);
        var cut = RenderSheet(sheet);
        await cut.InvokeAsync(() => cut.Instance.PasteTextAsync(new CellRange(0, 1, 1, 2), "7個\t\r\n12個\t3個"));
        var pasted = sheet.Range("B1:C2").GetValues();

        await Change(cut, "deleteColumns", new CellRange(0, 1, 3, 1), 0, 1);
        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 0);
        await Undo(cut, false);
        var next = (sheet.GetValue(1, 1), sheet.GetError(1, 1));
        await Change(cut, "deleteColumns", new CellRange(0, 1, 3, 1), 0, 1);
        await Change(cut, "deleteRows", new CellRange(0, 0, 1, 1), 0, 0);
        for (var i = 0; i < 3; i++)
        {
            await Undo(cut, false);
        }

        Assert.Equal([["7個", null], ["12個", "3個"]], pasted);
        Assert.Equal(("3個", JapaneseTexts.Default.Number), next);
        Assert.Equal(pasted, sheet.Range("B1:C2").GetValues());
        Assert.All([(0, 1), (1, 1), (1, 2)], x => Assert.Equal(JapaneseTexts.Default.Number, sheet.GetError(x.Item1, x.Item2)));
    }

    [Fact]
    public async Task ARestoredCellWithoutAnErrorMarkShowsItsProperty()
    {
        var sheet = FormSheet();
        var target = new Stock { Quantity = 10m };
        using var binding = sheet.Bind(target).Cell("B2", static x => x.Quantity);
        var cut = RenderSheet(sheet);
        await cut.InvokeAsync(() => sheet.SetValue(1, 1, "未定"));

        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 1);
        await Undo(cut, false);

        Assert.Equal(10m, sheet.GetValue(1, 1));
    }

    [Fact]
    public async Task AChangeMadeByTheAppWhileARowIsRemovedIsShownWhenItComesBack()
    {
        var sheet = FormSheet();
        var target = new Warehouse { Stocks = { new Stock { Name = "りんご", Quantity = 10m } } };
        target.Stocks.CollectionChanged += (_, e) =>
        {
            if (e.OldItems?[0] is Stock stock)
            {
                stock.Quantity = 0m;
            }
        };
        using var binding = sheet.Bind(target).Rows("A2:B3", static x => x.Stocks, static rows => rows.Column("B", static x => x.Quantity));
        var cut = RenderSheet(sheet);
        await cut.InvokeAsync(() => cut.Instance.PasteTextAsync(new CellRange(1, 1, 1, 1), "12個"));

        await Change(cut, "deleteRows", new CellRange(1, 0, 1, 1), 1, 1);
        await Undo(cut, false);

        Assert.Equal(0m, sheet.GetValue(1, 1));
        Assert.Null(sheet.GetError(1, 1));
    }

    private static Sheet FormSheet()
    {
        var sheet = new Sheet(4, 2);
        sheet.Range("1:1").Configure(c => c.Kind = CellKind.Label);
        sheet.Range("B2:B3").Configure(c => c.Kind = CellKind.Number);
        sheet.Range("4:4").Configure(c => c.Kind = CellKind.Label);
        sheet.Rows[1].Height = 30;
        sheet.SetValues(0, 0, [["品名", "数量"], ["りんご", 3m], ["みかん", 4m], ["合計", 7m]]);
        return sheet;
    }

    private static void InsertBefore(Sheet sheet)
    {
        sheet.InsertRows(0, 1);
        sheet.InsertColumns(0, 1);
    }

    private static Task<int[]?> Change(IRenderedComponent<MusselSheetView> cut, string action, CellRange selection, int row, int column) =>
        cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync(action, selection.Top, selection.Left, selection.Bottom, selection.Right, row, column));

    private static Sheet NumberedLines(int count, bool columns)
    {
        var sheet = columns ? new Sheet(1, count) : new Sheet(count, 1);
        for (var i = 0; i < count; i++)
        {
            sheet.SetValue(columns ? 0 : i, columns ? i : 0, i);
        }

        return sheet;
    }

    private static CellRange LinesFrom(int first, int last, bool columns) =>
        columns ? new CellRange(0, first, 0, last) : new CellRange(first, 0, last, 0);

    private static IEnumerable<object?> ValuesOf(Sheet sheet, bool columns) =>
        columns ? sheet.Columns.Select(x => sheet.GetValue(0, x.Index)) : sheet.Rows.Select(x => sheet.GetValue(x.Index, 0));

    private static Sheet NumberedRows(int count, int columnCount = 1)
    {
        var sheet = new Sheet(count, columnCount);
        for (var row = 0; row < count; row++)
        {
            sheet.SetValue(row, 0, row);
        }

        return sheet;
    }

    private static Task<int[]?> Undo(IRenderedComponent<MusselSheetView> cut, bool redo) =>
        cut.InvokeAsync(() => cut.Instance.UndoFromScriptAsync(redo));

    private IRenderedComponent<MusselSheetView> RenderSheet(Sheet sheet) =>
        Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.AllowInsertColumns, true)
            .Add(x => x.AllowDeleteColumns, true));

    private sealed class Warehouse
    {
        public Warehouse()
        {
            Stocks.CollectionChanged += (_, e) => Removed = e.OldItems?[0] as Stock ?? Removed;
        }

        public ObservableCollection<Stock> Stocks { get; } = [];

        public Stock? Removed { get; private set; }
    }

    private sealed class Stock
    {
        public string? Name { get; set; }

        public decimal? Quantity { get; set; }

        public decimal? Spare { get; set; }
    }
}
