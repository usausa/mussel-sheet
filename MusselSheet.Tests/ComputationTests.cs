namespace MusselSheet;

using System.Collections.ObjectModel;

using MusselSheet.Internal;

public sealed class ComputationTests : BunitContext
{
    public ComputationTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void ComputedCellFollowsTheObservedCells()
    {
        var sheet = new Sheet(3, 1);
        sheet.SetValues(0, 0, [[1m], [2m]]);
        using var sum = sheet.Compute("A3", ["A1", "A2"], x => x.Get<decimal>("A1") + x.Get<decimal>("A2"));

        Assert.Equal(3m, sheet.GetValue(2, 0));
        sheet.SetValue(0, 0, 10m);
        Assert.Equal(12m, sheet.GetValue(2, 0));
        Assert.True(sheet.GetSettings(2, 0).ReadOnly);

        sheet.Range("A3").Configure(c => c.ReadOnly = false);
        Assert.False(sheet.GetSettings(2, 0).ReadOnly);
    }

    [Fact]
    public void ContextReadsOnlyTheObservedCells()
    {
        var sheet = new Sheet(2, 2);
        sheet.SetValues(0, 0, [["x", 5m]]);
        string? seen = null;
        using var computation = sheet.Compute("A2", ["A1", "B1"], x =>
        {
            seen = $"{x.Get<decimal>("A1")}/{x.Get<decimal?>("A1")}/{x.Get<int>("b1")}/{x.Address}";
            return null;
        });

        Assert.Equal("0//5/A2", seen);
        Assert.Throws<ArgumentException>(() => sheet.Compute("B2", ["A1"], x => x.Get<decimal>("B1")));
        Assert.Throws<ArgumentException>(() => sheet.Compute("B2", ["Z99"], _ => null));
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.ComputeRows("A1:B2", ["A"], _ => null));
    }

    [Theory]
    [InlineData("A3")]
    [InlineData("C1")]
    public void AComputedCellOutsideTheSheetIsRefused(string target)
    {
        var sheet = new Sheet(2, 2);
        var functions = new SheetFunctions();
        functions.AddComputation("none", static _ => null);
        var design = new SheetDesign { RowCount = 2, ColumnCount = 2, Computations = [new SheetComputationDesign { Target = target, Function = "none" }] };

        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.Compute(target, ["A1"], static _ => null));
        Assert.Throws<ArgumentOutOfRangeException>(() => sheet.ComputeRows(target, ["A1"], static _ => null));
        Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.FromDesign(design, functions));

        Assert.Empty(sheet.Computations);
    }

    [Fact]
    public void RowsAndTotalsAreComputedOnceForABatch()
    {
        var sheet = DetailSheet();
        var calls = 0;
        using var amounts = sheet.ComputeRows("D2:D4", ["B", "C"], x =>
        {
            calls++;
            return x.Get<decimal?>("B") * x.Get<decimal?>("C");
        });
        using var total = sheet.Compute("D5", ["D2:D4"], x => x.Values("D2:D4").OfType<decimal>().Sum());

        Assert.Equal(1200m, sheet.GetValue(1, 3));
        Assert.Null(sheet.GetValue(2, 3));
        Assert.Equal(2800m, sheet.GetValue(4, 3));

        var before = calls;
        using (sheet.BeginUpdate())
        {
            sheet.SetValues(2, 1, [[5m, 100m]]);
            sheet.SetValue(2, 1, 6m);
        }

        Assert.Equal(before + 1, calls);
        Assert.Equal(600m, sheet.GetValue(2, 3));
        Assert.Equal(3400m, sheet.GetValue(4, 3));
    }

    [Fact]
    public void ATotalOfComputedRowsRunsOnceWhenEveryRowChanges()
    {
        var sheet = new Sheet(102, 4);
        sheet.Range("B2:D101").Configure(static c => c.Kind = CellKind.Number);
        sheet.SetValue(0, 3, 1m);
        for (var r = 1; r <= 100; r++)
        {
            sheet.SetValues(r, 1, [[1m, 10m]]);
        }

        using var amounts = sheet.ComputeRows("D2:D101", ["B", "C", "D1"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C") * x.Get<decimal>("D1"));
        var totals = 0;
        using var total = sheet.Compute("D102", ["D2:D101"], x =>
        {
            totals++;
            return x.Values("D2:D101").OfType<decimal>().Sum();
        });
        var registered = totals;

        sheet.SetValue(0, 3, 2m);
        var afterRate = totals - registered;
        using (sheet.BeginUpdate())
        {
            for (var r = 1; r <= 100; r++)
            {
                sheet.SetValue(r, 1, 2m);
            }
        }

        Assert.Equal(1, afterRate);
        Assert.Equal(2, totals - registered);
        Assert.Equal(4000m, sheet.GetValue(101, 3));
    }

    [Fact]
    public void RowComputationsCanObserveOtherCells()
    {
        var sheet = DetailSheet();
        sheet.SetValue(0, 3, 2m);

        using var amounts = sheet.ComputeRows("D2:D4", ["B", "C", "D1"], x => x.Get<decimal?>("B") * x.Get<decimal?>("C") * x.Get<decimal>("D1"));
        Assert.Equal(2400m, sheet.GetValue(1, 3));
        sheet.SetValue(0, 3, 3m);
        Assert.Equal(3600m, sheet.GetValue(1, 3));
        Assert.Equal(4800m, sheet.GetValue(3, 3));
    }

    [Fact]
    public void RangesGrowWithTheDetailAndNamesFollowTheCells()
    {
        var sheet = DetailSheet();
        using var amounts = sheet.ComputeRows("D2:D4", ["B", "C"], x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        using var total = sheet.Compute("D5", ["D2:D4"], x => x.Values("D2:D4").OfType<decimal>().Sum());

        sheet.InsertRows(4, 1);
        sheet.SetValues(4, 1, [[2m, 50m]]);
        Assert.Equal(100m, sheet.GetValue(4, 3));
        Assert.True(sheet.GetSettings(4, 3).ReadOnly);
        Assert.Equal(2900m, sheet.GetValue(5, 3));

        sheet.InsertRows(0, 1);
        sheet.SetValue(2, 1, 3m);
        Assert.Equal(360m, sheet.GetValue(2, 3));
        Assert.Equal(2060m, sheet.GetValue(6, 3));

        sheet.DeleteRows(2, 1);
        Assert.Equal(1700m, sheet.GetValue(5, 3));
    }

    [Fact]
    public async Task UndoRecomputesFromTheRestoredValues()
    {
        var sheet = DetailSheet();
        using var amounts = sheet.ComputeRows("D2:D4", ["B", "C"], x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        using var total = sheet.Compute("D5", ["D2:D4"], x => x.Values("D2:D4").OfType<decimal>().Sum());
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowDeleteRows, true));

        await cut.InvokeAsync(() => cut.Instance.CommitAsync(2, 1, "3", false));
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(2, 2, "70", false));
        Assert.Equal(210m, sheet.GetValue(2, 3));
        Assert.Equal(3010m, sheet.GetValue(4, 3));

        await cut.InvokeAsync(cut.Instance.UndoAsync);
        Assert.Null(sheet.GetValue(2, 3));
        Assert.Equal(2800m, sheet.GetValue(4, 3));

        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 1, 0, 1, 3, 1, 0));
        Assert.Equal(1600m, sheet.GetValue(3, 3));
        await cut.InvokeAsync(() => cut.Instance.UndoFromScriptAsync(false));
        Assert.Equal(2800m, sheet.GetValue(4, 3));
    }

    [Fact]
    public void RowsThatReadALongRangeDoNotBuildTheColumnsForEachLine()
    {
        var sheet = new Sheet(2001, 5);
        for (var r = 1; r <= 2000; r++)
        {
            sheet.SetValue(r, 3, 1m);
        }

        using var shares = sheet.ComputeRows("E2:E2001", ["D", "D2:D2001"], x => x.Get<decimal>("D") / x.Values("D2:D2001").OfType<decimal>().Sum());
        var before = GC.GetAllocatedBytesForCurrentThread();
        sheet.SetValue(1, 3, 3m);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(3m / 2002m, sheet.GetValue(1, 4));
        Assert.True(allocated < 256L * 1024 * 1024, $"{allocated} bytes");
    }

    [Fact]
    public void ChangesInsideAnUpdateMarkEveryRowOnce()
    {
        var sheet = new Sheet(2001, 5);
        for (var r = 1; r <= 2000; r++)
        {
            sheet.SetValue(r, 3, 1m);
        }

        using var shares = sheet.ComputeRows("E2:E2001", ["D", "D2:D2001"], x => x.Get<decimal>("D") / x.Values("D2:D2001").OfType<decimal>().Sum());
        using (sheet.BeginUpdate())
        {
            sheet.SetValue(1, 3, 3m);
        }

        long allocated;
        using (sheet.BeginUpdate())
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var r = 1; r <= 1000; r++)
            {
                sheet.SetValue(r, 3, 2m);
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Assert.Equal(2m / 3000m, sheet.GetValue(1, 4));
        Assert.True(allocated < 1024 * 1024, $"{allocated} bytes");
    }

    [Fact]
    public async Task UndoingARangeOperationComputesAndTellsOnce()
    {
        var sheet = new Sheet(10, 3);
        sheet.SetValues(0, 0, [[1m], [2m], [3m], [4m]]);
        var runs = 0;
        using var total = sheet.Compute("B1", ["A1:A4"], x =>
        {
            runs++;
            return x.Values("A1:A4").OfType<decimal>().Sum();
        });
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));
        await cut.InvokeAsync(() => cut.Instance.ClearRangeAsync(0, 0, 3, 0));
        Assert.Equal(0m, sheet.GetValue(0, 1));
        var kinds = new List<SheetChangeKind>();
        sheet.Changed += (_, e) => kinds.Add(e.Kind);
        var before = runs;

        await cut.InvokeAsync(() => cut.Instance.UndoFromScriptAsync(false));

        Assert.Equal(10m, sheet.GetValue(0, 1));
        Assert.Equal([SheetChangeKind.Values, SheetChangeKind.Reset], kinds);
        Assert.Equal(before + 1, runs);
    }

    [Fact]
    public async Task RowComputationsOverARangeFollowDeletedRowsAndUndo()
    {
        var sheet = new Sheet(10, 3);
        sheet.SetValues(1, 1, [[1m], [1m]]);
        using var shares = sheet.ComputeRows("C2:C3", ["B", "B2:B10"], x => x.Get<decimal>("B") / x.Values("B2:B10").OfType<decimal>().Sum());
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowDeleteRows, true));
        Assert.Equal(0.5m, sheet.GetValue(1, 2));

        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 2, 0, 2, 2, 2, 0));
        Assert.Equal(1m, sheet.GetValue(1, 2));

        await cut.InvokeAsync(() => cut.Instance.UndoFromScriptAsync(false));
        Assert.Equal(0.5m, sheet.GetValue(1, 2));
    }

    [Fact]
    public async Task RowsAddedWhereEveryDetailRowWasDeletedAreComputedAndSummed()
    {
        var order = new Order { Lines = { new Line { Name = "a", Quantity = 1m, Price = 10m }, new Line { Name = "b", Quantity = 2m, Price = 10m } } };
        var sheet = new Sheet(7, 4);
        sheet.Range("B4:C6").Configure(static c => c.Kind = CellKind.Number);
        using var binding = sheet.Bind(order).Rows("A4:D6", static x => x.Lines, static rows => rows
            .Column("A", static x => x.Name)
            .Column("B", static x => x.Quantity)
            .Column("C", static x => x.Price));
        using var amounts = sheet.ComputeRows("D4:D6", ["B", "C"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        using var total = sheet.Compute("D7", ["D4:D6"], static x => x.Values("D4:D6").OfType<decimal>().Sum());
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowDeleteRows, true));

        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 3, 0, 5, 3, 3, 0));
        Assert.Equal(0m, sheet.GetValue(3, 3));

        await cut.InvokeAsync(() => order.Lines.Add(new Line { Name = "x", Quantity = 2m, Price = 100m }));
        Assert.Equal(200m, sheet.GetValue(3, 3));
        Assert.True(sheet.GetSettings(3, 3).ReadOnly);
        Assert.Equal(200m, sheet.GetValue(4, 3));

        await cut.InvokeAsync(cut.Instance.UndoAsync);
        Assert.Equal(200m, sheet.GetValue(6, 3));
        Assert.Equal(230m, sheet.GetValue(7, 3));

        await cut.InvokeAsync(() => order.Lines.Add(new Line { Name = "y", Quantity = 1m, Price = 5m }));
        Assert.Equal(5m, sheet.GetValue(7, 3));
        Assert.Equal(235m, sheet.GetValue(8, 3));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoingADeleteOfEveryDetailRowAfterTheAppAddsAnElementBringsBackTheirSettings(bool behindAnotherDelete)
    {
        var order = new Order { Lines = { new Line { Name = "a", Quantity = 1m, Price = 10m }, new Line { Name = "b", Quantity = 2m, Price = 10m } } };
        var sheet = new Sheet(7, 4);
        sheet.Range("B3:C3").Configure(static c => c.Kind = CellKind.Date);
        sheet.Range("B4:C6").Configure(static c => c.Kind = CellKind.Number);
        using var binding = sheet.Bind(order).Rows("A4:D6", static x => x.Lines, static rows => rows
            .Column("A", static x => x.Name)
            .Column("B", static x => x.Quantity)
            .Column("C", static x => x.Price));
        using var amounts = sheet.ComputeRows("D4:D6", ["B", "C"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        using var total = sheet.Compute("D7", ["D4:D6"], static x => x.Values("D4:D6").OfType<decimal>().Sum());
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowDeleteRows, true));
        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 3, 0, 5, 3, 3, 0));
        if (behindAnotherDelete)
        {
            await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 0, 0, 0, 3, 0, 0));
        }

        await cut.InvokeAsync(() => order.Lines.Add(new Line { Name = "x", Quantity = 2m, Price = 100m }));
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        if (behindAnotherDelete)
        {
            await cut.InvokeAsync(cut.Instance.UndoAsync);
        }

        for (var row = 3; row <= 5; row++)
        {
            Assert.Equal(CellKind.Number, sheet.GetSettings(row, 1).Kind);
            Assert.Equal(CellKind.Number, sheet.GetSettings(row, 2).Kind);
            Assert.True(sheet.GetSettings(row, 3).ReadOnly);
        }

        Assert.Equal(CellKind.Date, sheet.GetSettings(2, 1).Kind);
        Assert.True(sheet.GetSettings(6, 3).ReadOnly);
        Assert.Equal(230m, sheet.GetValue(7, 3));
    }

    [Fact]
    public async Task DeletedDetailRowsTakeTheirSettingsBackWhenTheRowAboveWasOutAsTheAppAddedAnElement()
    {
        var order = new Order { Lines = { new Line { Name = "a", Quantity = 1m, Price = 10m }, new Line { Name = "b", Quantity = 2m, Price = 10m } } };
        var sheet = new Sheet(7, 4);
        sheet.Range("B3:C3").Configure(static c => c.Kind = CellKind.Date);
        sheet.Range("B4:C6").Configure(static c => c.Kind = CellKind.Number);
        using var binding = sheet.Bind(order).Rows("A4:D6", static x => x.Lines, static rows => rows
            .Column("A", static x => x.Name)
            .Column("B", static x => x.Quantity)
            .Column("C", static x => x.Price));
        using var amounts = sheet.ComputeRows("D4:D6", ["B", "C"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        using var total = sheet.Compute("D7", ["D4:D6"], static x => x.Values("D4:D6").OfType<decimal>().Sum());
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowDeleteRows, true));
        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 3, 0, 5, 3, 3, 0));
        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 2, 0, 2, 3, 2, 0));

        await cut.InvokeAsync(() => order.Lines.Add(new Line { Name = "x", Quantity = 2m, Price = 100m }));
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        await cut.InvokeAsync(cut.Instance.UndoAsync);

        CellKind[] expected = [CellKind.Date, CellKind.Number, CellKind.Number, CellKind.Number];
        Assert.Equal(expected, Enumerable.Range(2, 4).Select(x => sheet.GetSettings(x, 1).Kind));
        Assert.Equal(expected, Enumerable.Range(2, 4).Select(x => sheet.GetSettings(x, 2).Kind));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RowsAddedAfterUndoBringsBackTheRowsAboveTheDeletedDetailAreComputedAndSummed(int deletions)
    {
        var order = new Order { Lines = { new Line { Name = "a", Quantity = 1m, Price = 10m }, new Line { Name = "b", Quantity = 2m, Price = 10m } } };
        var sheet = new Sheet(7, 4);
        sheet.Range("B4:C6").Configure(static c => c.Kind = CellKind.Number);
        using var binding = sheet.Bind(order).Rows("A4:D6", static x => x.Lines, static rows => rows
            .Column("A", static x => x.Name)
            .Column("B", static x => x.Quantity)
            .Column("C", static x => x.Price));
        using var amounts = sheet.ComputeRows("D4:D6", ["B", "C"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        using var total = sheet.Compute("D7", ["D4:D6"], static x => x.Values("D4:D6").OfType<decimal>().Sum());
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowDeleteRows, true));
        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 3, 0, 5, 3, 3, 0));
        for (var row = 2; row > 2 - deletions; row--)
        {
            var above = row;
            await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", above, 0, above, 3, above, 0));
        }

        for (var i = 0; i < deletions; i++)
        {
            await cut.InvokeAsync(cut.Instance.UndoAsync);
        }

        await cut.InvokeAsync(() => order.Lines.Add(new Line { Name = "x", Quantity = 2m, Price = 100m }));

        Assert.Equal(200m, sheet.GetValue(3, 3));
        Assert.True(sheet.GetSettings(3, 3).ReadOnly);
        Assert.Equal(200m, sheet.GetValue(4, 3));
    }

    [Fact]
    public async Task ComputedValuesInDetailRowsWithoutAnElementAddNoElement()
    {
        var order = new Order { Lines = { new Line { Name = "a", Quantity = 1m, Price = 10m } } };
        var sheet = new Sheet(7, 4);
        sheet.Range("B4:D6").Configure(static c => c.Kind = CellKind.Number);
        sheet["D1"].Configure(static c => c.Kind = CellKind.Number);
        sheet.SetValue(0, 3, 1m);
        using var binding = sheet.Bind(order).Rows("A4:D6", static x => x.Lines, static rows => rows
            .Column("A", static x => x.Name)
            .Column("B", static x => x.Quantity)
            .Column("C", static x => x.Price)
            .Column("D", static x => x.Amount));
        using var amounts = sheet.ComputeRows("D4:D6", ["B", "C", "D1"], static x => x.Get<decimal>("B") * x.Get<decimal>("C") * x.Get<decimal>("D1"));
        var registered = order.Lines.Count;
        sheet.InsertRows(5, 1);
        var inserted = order.Lines.Count;
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        await cut.InvokeAsync(() => cut.Instance.CommitAsync(4, 1, "2", false));
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(4, 2, "5", false));
        var typed = order.Lines.Count;
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 3, "3", false));
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        await cut.InvokeAsync(cut.Instance.RedoAsync);

        Assert.Equal(1, registered);
        Assert.Equal(1, inserted);
        Assert.Equal(2, typed);
        Assert.Equal(2, order.Lines.Count);
        Assert.Equal(30m, order.Lines[1].Amount);
        Assert.Equal(30m, order.Lines[0].Amount);
    }

    [Fact]
    public async Task ARowAnotherDetailAddsNextToAComputedRangeStaysOutOfIt()
    {
        var slip = new Slip
        {
            Lines = { new Line { Name = "a", Quantity = 2m, Price = 10m }, new Line { Name = "b", Quantity = 3m, Price = 10m } },
            Extras = { new Extra { Name = "x", Note = "first" }, new Extra { Name = "w", Note = "second" } }
        };
        var sheet = new Sheet(6, 4);
        sheet.Range("B2:C3").Configure(static c => c.Kind = CellKind.Number);
        using var lines = sheet.Bind(slip).Rows("A2:C3", static x => x.Lines, static rows => rows
            .Column("A", static x => x.Name)
            .Column("B", static x => x.Quantity)
            .Column("C", static x => x.Price));
        using var extras = sheet.Bind(slip).Rows("A4:D5", static x => x.Extras, static rows => rows
            .Column("A", static x => x.Name)
            .Column("D", static x => x.Note));
        using var amounts = sheet.ComputeRows("D2:D3", ["B", "C"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowInsertRows, true).Add(x => x.AllowDeleteRows, true));

        await cut.InvokeAsync(() => slip.Extras.Insert(0, new Extra { Name = "z", Note = "next" }));
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(3, 1, "1", false));
        var next = (sheet.GetValue(3, 3), sheet.GetSettings(3, 3).ReadOnly);
        await cut.InvokeAsync(() => slip.Lines.Add(new Line { Name = "c", Quantity = 4m, Price = 10m }));
        var own = (sheet.GetValue(3, 3), sheet.GetSettings(3, 3).ReadOnly);
        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("insertRowsBelow", 1, 0, 1, 3, 1, 0));
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(2, 1, "6", false));
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(2, 2, "10", false));
        var menu = (sheet.GetValue(2, 3), sheet.GetSettings(2, 3).ReadOnly);
        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 1, 0, 4, 3, 1, 0));
        await cut.InvokeAsync(() => slip.Extras.Insert(0, new Extra { Name = "y", Note = "memo" }));
        var top = (sheet.GetValue(1, 3), sheet.GetSettings(1, 3).ReadOnly);
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(1, 1, "5", false));

        Assert.Equal(("next", false), next);
        Assert.Equal("next", slip.Extras[1].Note);
        Assert.Equal((40m, true), own);
        Assert.Equal((60m, true), menu);
        Assert.Empty(slip.Lines);
        Assert.Equal(("memo", false), top);
        Assert.Equal("memo", slip.Extras[0].Note);
    }

    [Theory]
    [InlineData(4, "insertRowsAbove", 4, 5)]
    [InlineData(1, "insertRowsAbove", 1, 1)]
    [InlineData(0, "insertRowsBelow", 1, 1)]
    public async Task RowsAddedNextToAComputedRangeAreReadOnlyAsTheirNeighbor(int selected, string action, int first, int last)
    {
        var sheet = DetailSheet();
        sheet.Range("5:5").Configure(static c => c.Kind = CellKind.Text);
        using var amounts = sheet.ComputeRows("D2:D4", ["B", "C"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowInsertRows, true));
        var bottom = selected + last - first;
        if (bottom >= sheet.RowCount)
        {
            sheet.AddRows(1);
        }

        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync(action, selected, 0, bottom, 0, selected, 0));
        var added = Settings();
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(first, 3, "777", false));
        var typed = sheet.GetValue(first, 3);
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        var undone = sheet.Range("D2:D4").GetValues().Select((_, i) => sheet.GetSettings(i + 1, 3).ReadOnly).ToArray();
        await cut.InvokeAsync(cut.Instance.RedoAsync);

        Assert.All(added, Assert.True);
        Assert.NotEqual("777", typed?.ToString());
        Assert.Equal([true, true, true], undone);
        Assert.All(Settings(), Assert.True);

        bool[] Settings() => [.. Enumerable.Range(first, last - first + 1).Select(x => sheet.GetSettings(x, 3).ReadOnly)];
    }

    [Fact]
    public void RowsAddedNextToAComputedRangeCanBeTypedInWhereTheirNeighborCan()
    {
        var sheet = DetailSheet();
        using var amounts = sheet.ComputeRows("D2:D4", ["B", "C"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        sheet.Range("D4").Configure(static c => c.ReadOnly = false);
        sheet.Range("5:5").Configure(static c => c.ReadOnly = true);

        sheet.InsertRows(4, 1, inheritSettings: false);
        var below = sheet.GetSettings(4, 3).ReadOnly;
        sheet.InsertRows(1, 1);
        var above = sheet.GetSettings(1, 3).ReadOnly;
        sheet.InsertRows(3, 1);

        Assert.False(below);
        Assert.True(above);
        Assert.True(sheet.GetSettings(3, 3).ReadOnly);
        Assert.False(sheet.GetSettings(5, 3).ReadOnly);

        sheet.Range("D2").Configure(static c => c.ReadOnly = false);
        sheet.Range("1:1").Configure(static c => c.ReadOnly = true);
        sheet.InsertRows(1, 1);
        Assert.False(sheet.GetSettings(1, 3).ReadOnly);

        var rules = sheet.Rules.Count;
        sheet.Range("1:1").Configure(static c => c.ReadOnly = false);
        sheet.InsertRows(1, 1);
        Assert.Equal(rules + 1, sheet.Rules.Count);
    }

    [Fact]
    public async Task ARowOfAComputedRangeComesBackWithItsOwnReadOnly()
    {
        var sheet = DetailSheet();
        using var amounts = sheet.ComputeRows("D2:D4", ["B", "C"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        sheet.Range("D2").Configure(static c => c.ReadOnly = false);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowInsertRows, true).Add(x => x.AllowDeleteRows, true));

        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 1, 0, 1, 0, 1, 0));
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        var removed = (sheet.GetValue(1, 3), sheet.GetSettings(1, 3).ReadOnly);
        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("insertRowsAbove", 4, 0, 4, 0, 4, 0));
        sheet.Range("D5").Configure(static c => c.ReadOnly = false);
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        await cut.InvokeAsync(cut.Instance.RedoAsync);

        Assert.Equal((1200m, false), removed);
        Assert.True(sheet.GetSettings(3, 3).ReadOnly);
        Assert.False(sheet.GetSettings(4, 3).ReadOnly);
    }

    [Fact]
    public async Task ARowThatInheritsFromTheComputedRangeKeepsItsSettings()
    {
        var sheet = DetailSheet();
        using var amounts = sheet.ComputeRows("D2:D4", ["B", "C"], static x => x.Get<decimal?>("B") * x.Get<decimal?>("C"));
        sheet.Range("D3").Configure(static c => c.ReadOnly = false);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet).Add(x => x.AllowInsertRows, true).Add(x => x.AllowDeleteRows, true));

        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("insertRowsAbove", 2, 0, 2, 0, 2, 0));
        var inherited = sheet.GetSettings(2, 3).ReadOnly;
        await cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync("deleteRows", 3, 0, 3, 0, 3, 0));
        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.False(inherited);
        Assert.False(sheet.GetSettings(3, 3).ReadOnly);
        Assert.True(sheet.GetSettings(4, 3).ReadOnly);
    }

    [Fact]
    public void LoopsStopAndDisposeStopsComputing()
    {
        var sheet = new Sheet(2, 2);
        using var first = sheet.Compute("A1", ["B1"], x => x.Get<decimal>("B1") + 1);
        var second = sheet.Compute("B1", ["A1"], x => x.Get<decimal>("A1") + 1);

        Assert.Equal(3m, sheet.GetValue(0, 0));
        Assert.Equal(2m, sheet.GetValue(0, 1));

        second.Dispose();
        decimal[] rate = [1m];
        using var price = sheet.Compute("A2", ["B2"], x => x.Get<decimal>("B2") * rate[0]);
        sheet.SetValue(1, 1, 100m);
        rate[0] = 1.1m;
        Assert.Equal(100m, sheet.GetValue(1, 0));
        price.Refresh();
        Assert.Equal(110.0m, sheet.GetValue(1, 0));
    }

    [Fact]
    public void ComputationsRunOnceAfterThoseTheyReadInAnyOrderOfRegistration()
    {
        (string Target, string[] Observed, Func<CellComputeContext, object?> Compute)[] computations =
        [
            ("B1", ["A1"], static x => x.Get<int>("A1") * 10),
            ("C1", ["B1"], static x => x.Get<int>("B1") + 1),
            ("D1", ["A1", "C1"], static x => x.Get<int>("A1") + x.Get<int>("C1")),
            ("E1", ["B1", "D1"], static x => x.Get<int>("B1") + x.Get<int>("D1"))
        ];
        for (var order = 0; order < 256; order++)
        {
            int[] indexes = [order & 3, (order >> 2) & 3, (order >> 4) & 3, order >> 6];
            if (indexes.Distinct().Count() < indexes.Length)
            {
                continue;
            }

            var sheet = new Sheet(1, 5);
            sheet.SetValue(0, 0, 1);
            var runs = new List<string>();
            foreach (var index in indexes)
            {
                var (target, observed, compute) = computations[index];
                sheet.Compute(target, observed, x =>
                {
                    runs.Add(target);
                    return compute(x);
                });
            }

            Assert.Equal([1, 10, 11, 12, 22], Enumerable.Range(0, 5).Select(x => sheet.GetValue(0, x)));

            runs.Clear();
            sheet.SetValue(0, 0, 2);

            Assert.Equal([2, 20, 21, 23, 43], Enumerable.Range(0, 5).Select(x => sheet.GetValue(0, x)));
            Assert.Equal(["B1", "C1", "D1", "E1"], runs);
        }
    }

    [Fact]
    public void AComputationAfterALoopWaitsForIt()
    {
        var sheet = new Sheet(1, 4);
        var runs = new List<string>();
        Add("D1", ["A1", "C1"], static x => x.Get<int>("A1") + x.Get<int>("C1"));
        Add("C1", ["B1"], static x => x.Get<int>("B1") + 1);
        Add("B1", ["A1", "C1"], static x => x.Get<int>("C1") < 0 ? 0 : x.Get<int>("A1") * 10);

        runs.Clear();
        sheet.SetValue(0, 0, 2);

        Assert.Equal([2, 20, 21, 23], Enumerable.Range(0, 4).Select(x => sheet.GetValue(0, x)));
        Assert.Equal(["B1", "C1", "D1"], runs);

        void Add(string target, string[] observed, Func<CellComputeContext, object?> compute) => sheet.Compute(target, observed, x =>
        {
            runs.Add(target);
            return compute(x);
        });
    }

    [Fact]
    public void TheOrderFollowsRowsThatComeBackToTheRanges()
    {
        var sheet = new Sheet(6, 5);
        sheet.Compute("D1", ["B2:B3", "A1:A6"], static x => x.Values("B2:B3").OfType<int>().Sum());
        sheet.ComputeRows("B2:B3", ["A", "E1"], static x => x.Get<int>("A") * 10);
        sheet.Compute("C1", ["A1:A6"], static x => x.Values("A1:A6").Count);
        sheet.Compute("C2", ["A1:A6"], static x => x.Values("A1:A6").Count);
        sheet.DeleteRows(1, 2);
        sheet.InsertRows(1, 2);

        sheet.SetValue(1, 0, 3);

        Assert.Equal(30, sheet.GetValue(1, 1));
        Assert.Equal(30, sheet.GetValue(0, 3));
    }

    [Fact]
    public void ManyComputationsRunWithoutGrowingTheStack()
    {
        const int count = 400;
        object? last = null;
        var thread = new Thread(
            () =>
            {
                var sheet = new Sheet(count, 3);
                using (sheet.BeginUpdate())
                {
                    for (var r = count; r >= 2; r--)
                    {
                        var (above, input) = ($"B{r - 1}", $"A{r}");
                        sheet.Compute($"B{r}", [above, input], x => x.Get<int>(above) + x.Get<int>(input));
                    }
                }

                sheet.SetValue(0, 1, 1);
                sheet.InsertColumns(2, 1);
                using (sheet.BeginUpdate())
                {
                    sheet.SetValue(0, 1, 5);
                    sheet.SetValue(count - 1, 0, 2);
                }

                last = sheet.GetValue(count - 1, 1);
            },
            192 * 1024);

        thread.Start();
        thread.Join();

        Assert.Equal(7, last);
    }

    [Fact]
    public void AComputationThatRefreshesItselfRunsOnce()
    {
        var sheet = new Sheet(2, 2);
        List<SheetComputation> self = [];
        var runs = 0;
        self.Add(sheet.ComputeRows("B1:B2", ["A"], x =>
        {
            runs++;
            if (runs < 100)
            {
                self.ForEach(static c => c.Refresh());
            }

            return x.Get<int>("A");
        }));

        sheet.SetValue(0, 0, 1);

        Assert.Equal(3, runs);

        sheet.SetValue(1, 0, 2);

        Assert.Equal(4, runs);
        Assert.Equal([1, 2], [sheet.GetValue(0, 1), sheet.GetValue(1, 1)]);
    }

    [Fact]
    public void ComputationsAddedAndDisposedWhileOthersRunAreFollowed()
    {
        var sheet = new Sheet(1, 5);
        List<string> stopped = [];
        sheet.Compute("B1", ["A1"], static x => x.Get<int>("A1") * 10);
        var last = sheet.Compute("C1", ["A1", "B1"], x =>
        {
            stopped.Add(x.Address.ToString());
            return x.Get<int>("B1");
        });
        stopped.Clear();
        sheet.Changed += (_, e) =>
        {
            if ((e.Range?.Left == 1) && (last is not null))
            {
                last.Dispose();
                last = null;
                sheet.Compute("D1", ["A1", "E1"], static x => x.Get<int>("A1") + x.Get<int>("E1"));
                sheet.Compute("E1", ["A1", "B1"], static x => x.Get<int>("A1") + x.Get<int>("B1"));
            }
        };

        sheet.SetValue(0, 0, 1);

        Assert.Empty(stopped);
        Assert.Equal([11, 12], [sheet.GetValue(0, 4), sheet.GetValue(0, 3)]);

        sheet.SetValue(0, 0, 2);

        Assert.Empty(stopped);
        Assert.Equal([22, 24], [sheet.GetValue(0, 4), sheet.GetValue(0, 3)]);
    }

    [Fact]
    public void ADisposedComputationThatWaitsDoesNotRun()
    {
        var sheet = new Sheet(1, 5);
        List<string> stopped = [];
        sheet.Compute("B1", ["A1"], static x => x.Get<int>("A1") * 10);
        var waiting = sheet.Compute("C1", ["A1", "B1"], x =>
        {
            stopped.Add(x.Address.ToString());
            return x.Get<int>("B1");
        });
        sheet.Compute("D1", ["A1", "B1"], static x => x.Get<int>("B1") + 1);
        sheet.Compute("E1", ["A1", "B1"], static x => x.Get<int>("B1") + 2);
        stopped.Clear();
        sheet.Changed += (_, _) => waiting.Dispose();

        sheet.SetValue(0, 0, 1);

        Assert.Empty(stopped);
        Assert.Equal([11, 12], [sheet.GetValue(0, 3), sheet.GetValue(0, 4)]);
    }

    [Fact]
    public void ADeletedTargetDoesNotChangeTheOrder()
    {
        var sheet = new Sheet(1, 6);
        sheet.Compute("C1", ["A1", "B1"], static x => x.Get<int>("A1") + x.Get<int>("B1"));
        sheet.Compute("E1", ["C1"], static x => x.Get<int>("C1"));
        sheet.Compute("B1", ["A1", "F1"], static x => x.Get<int>("A1") * 10);
        sheet.DeleteColumns(4, 1);

        sheet.SetValue(0, 0, 2);

        Assert.Equal(22, sheet.GetValue(0, 2));
    }

    [Fact]
    public void TheOthersRunAfterTheLastColumnWithAComputationIsDeleted()
    {
        var sheet = new Sheet(2, 3);
        sheet.ComputeRows("C1:C2", ["A"], static x => x.Get<int>("A"));
        sheet.ComputeRows("B1:B2", ["A"], static x => x.Get<int>("A") * 10);
        sheet.DeleteColumns(2, 1);

        sheet.SetValue(1, 0, 3);
        sheet.SetValue(0, 0, 2);

        Assert.Equal([20, 30], [sheet.GetValue(0, 1), sheet.GetValue(1, 1)]);
    }

    [Fact]
    public void DisposingInsideAnUpdateLeavesTheValueOfACellThatIsNotBound()
    {
        var sheet = new Sheet(1, 2);
        sheet.SetValue(0, 0, 1);
        var computation = sheet.Compute("B1", ["A1"], static x => x.Get<int>("A1"));

        using (sheet.BeginUpdate())
        {
            sheet.SetValue(0, 0, 2);
            computation.Dispose();
        }

        Assert.Equal(1, sheet.GetValue(0, 1));
    }

    [Fact]
    public void ChangedRowsRunFromTheTopWithoutTheDeletedOnes()
    {
        var sheet = new Sheet(5, 2);
        List<string> runs = [];
        sheet.ComputeRows("B1:B5", ["A"], x =>
        {
            runs.Add(x.Address.ToString());
            return x.Get<int?>("A");
        });
        runs.Clear();

        using (sheet.BeginUpdate())
        {
            sheet.SetValue(4, 0, 5);
            sheet.SetValue(1, 0, 2);
            sheet.SetValue(0, 0, 1);
            sheet.DeleteRows(1, 1);
        }

        Assert.Equal(["B1", "B4"], runs);
        Assert.Equal([1, null, null, 5], Enumerable.Range(0, 4).Select(x => sheet.GetValue(x, 1)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RowsDeletedWhileTheOthersRunAreSkipped(bool fails)
    {
        var sheet = new Sheet(8, 2);
        sheet.SetValue(6, 1, "Note");
        sheet.SetValue(7, 1, "Last");
        sheet.ComputeRows("B2:B6", ["A1"], x => fails && (x.Address.Row > 1) ? throw new InvalidOperationException("Rows") : x.Get<int>("A1"));
        var deleted = false;
        sheet.Changed += (_, e) =>
        {
            if (!deleted && (e.Kind == SheetChangeKind.Values) && (e.Range?.Left == 1))
            {
                deleted = true;
                sheet.DeleteRows(4, 2);
            }
        };

        sheet.SetValue(0, 0, 3);

        object?[] rows = fails ? [null, null] : [3, 3];
        Assert.Equal([null, 3, .. rows, "Note", "Last"], Enumerable.Range(0, sheet.RowCount).Select(x => sheet.GetValue(x, 1)));
        Assert.Null(sheet.GetError(5, 1));
    }

    [Fact]
    public void TheLastRowsDeletedWhileTheOthersRunAreSkipped()
    {
        var sheet = new Sheet(3, 2);
        sheet.ComputeRows("B1:B3", ["A1"], static x => x.Get<int>("A1"));
        var deleted = false;
        sheet.Changed += (_, e) =>
        {
            if (!deleted && (e.Kind == SheetChangeKind.Values) && (e.Range?.Left == 1))
            {
                deleted = true;
                sheet.DeleteRows(2, 1);
            }
        };

        sheet.SetValue(0, 0, 3);

        Assert.Equal([3, 3], [sheet.GetValue(0, 1), sheet.GetValue(1, 1)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AComputationThatHasRunFollowsWhatAHandlerSets(bool asRange)
    {
        var sheet = new Sheet(3, 4);
        var runs = 0;
        sheet.Compute("D1", ["A1", "C1"], x =>
        {
            runs++;
            return x.Get<decimal>("A1") + x.Get<decimal>("C1");
        });
        sheet.Compute("D2", ["D1"], static x => x.Get<decimal>("D1") * 2);
        sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.Changed += (_, e) =>
        {
            if (e.Range is { Top: 0, Right: 1 })
            {
                var value = sheet.GetValue(0, 1);
                if (asRange)
                {
                    sheet.SetValues(0, 1, [[value, value]]);
                }
                else
                {
                    sheet.SetValue(0, 2, value);
                }
            }
        };
        var before = runs;

        sheet.SetValue(0, 0, 5m);

        Assert.Equal((10m, 20m), (sheet.GetValue(0, 3), sheet.GetValue(1, 3)));
        Assert.Equal(before + 2, runs);
    }

    [Fact]
    public void ARowInsertedByAHandlerJoinsATotalThatHasRun()
    {
        var sheet = new Sheet(4, 3);
        sheet.Compute("C4", ["A1:A3"], static x => x.Values("A1:A3").OfType<decimal>().Sum());
        sheet.ComputeRows("C1:C3", ["A"], static x => x.Get<decimal>("A") * 2);
        sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        var inserted = false;
        sheet.Changed += (_, e) =>
        {
            if (!inserted && (e.Range is { Top: 0, Left: 1 }))
            {
                inserted = true;
                sheet.InsertRows(1, 1);
                sheet.SetValue(1, 0, 7m);
            }
        };

        sheet.SetValue(0, 0, 100m);
        var first = (sheet.GetValue(1, 2), sheet.GetValue(4, 2));
        sheet.SetValue(1, 0, 8m);

        Assert.Equal((14m, 107m), first);
        Assert.Equal((16m, 108m), (sheet.GetValue(1, 2), sheet.GetValue(4, 2)));
        Assert.True(sheet.GetSettings(1, 2).ReadOnly);
    }

    [Fact]
    public void AHandlerThatChangesAWatchedCellEachTimeStopsAfterTenRounds()
    {
        var sheet = new Sheet(1, 4);
        var runs = 0;
        sheet.Compute("C1", ["A1", "B1"], x =>
        {
            runs++;
            return x.Get<decimal>("A1") + x.Get<decimal>("B1");
        });
        sheet.Changed += (_, e) =>
        {
            if (e.Range is { Left: 2 })
            {
                sheet.SetValue(0, 1, (sheet.GetValue(0, 1) as decimal? ?? 0m) + 1m);
            }
        };
        var before = runs;

        sheet.SetValue(0, 0, 100m);
        var first = (runs, sheet.GetValue(0, 2), sheet.GetValue(0, 1));
        sheet.SetValue(0, 3, 1m);
        var unrelated = runs;
        sheet.SetValue(0, 0, 200m);

        Assert.Equal((before + 10, 109m, 10m), first);
        Assert.Equal(before + 10, unrelated);
        Assert.Equal((before + 20, 219m, 20m), (runs, sheet.GetValue(0, 2), sheet.GetValue(0, 1)));
    }

    [Fact]
    public void RowsInsertedForEachComputedValueStopAfterTenRounds()
    {
        var sheet = new Sheet(2, 2);
        sheet.ComputeRows("B1:B2", ["A"], static x => x.Get<int>("A"));
        sheet.Changed += (_, e) =>
        {
            if ((e.Kind == SheetChangeKind.Values) && (e.Range?.Left == 1) && (sheet.RowCount < 20))
            {
                sheet.InsertRows(1, 1);
            }
        };

        sheet.SetValue(0, 0, 1);

        Assert.Equal(12, sheet.RowCount);
        Assert.Equal(1, sheet.GetValue(0, 1));
    }

    [Fact]
    public void TheOrderHasEachComputationOnce()
    {
        var sheet = new Sheet(1, 4);
        sheet.Compute("D1", ["C1"], static x => x.Get<int>("C1"));
        sheet.Compute("C1", ["B1", "D1"], static x => x.Get<int>("B1"));
        sheet.Compute("B1", ["A1"], static x => x.Get<int>("A1"));

        Assert.Equal(["B1", "D1", "C1"], ComputationOrder.Sort(sheet.Computations).Select(static x => x.Target.ToString()));
    }

    [Theory]
    [InlineData("C1", true)]
    [InlineData("C1", false)]
    [InlineData("C6", true)]
    [InlineData("C6", false)]
    public void ATotalInAColumnTheRowsReadRunsAfterThem(string target, bool totalFirst)
    {
        var sheet = new Sheet(6, 4);
        var total = CellAddress.Parse(target);
        sheet.SetValues(2, 2, [[1], [2]]);
        if (totalFirst)
        {
            AddTotal();
        }

        sheet.ComputeRows("D3:D4", ["C", "A1"], static x => x.Get<int>("C") * x.Get<int>("A1"));
        if (!totalFirst)
        {
            AddTotal();
        }

        sheet.SetValue(0, 0, 10);

        Assert.Equal(300, sheet.GetValue(total.Row, total.Column));

        void AddTotal() => sheet.Compute(target, ["D3:D4", "A1"], static x => x.Values("D3:D4").OfType<int>().Sum() * x.Get<int>("A1"));
    }

    [Fact]
    public void ColumnsThatReadTheSameRowRunInTheirOrder()
    {
        var sheet = new Sheet(3, 4);
        sheet.ComputeRows("D2:D3", ["C", "A1"], static x => x.Get<int>("C") + x.Get<int>("A1"));
        sheet.ComputeRows("C1:C2", ["B", "A1"], static x => x.Get<int>("B") + x.Get<int>("A1"));

        sheet.SetValue(0, 0, 10);

        Assert.Equal([null, 20, 10], Enumerable.Range(0, 3).Select(x => sheet.GetValue(x, 3)));
    }

    [Fact]
    public void ATotalBesideTheRowsKeepsTheOrderOfRegistration()
    {
        var sheet = new Sheet(5, 4);
        sheet.SetValues(0, 2, [[1], [2]]);
        sheet.ComputeRows("D:D", ["C", "A1"], static x => x.Get<int>("C") * x.Get<int>("A1"));
        sheet.Compute("C5", ["D1:D4", "A1"], static x => x.Values("D1:D4").OfType<int>().Sum() + x.Get<int>("A1"));

        sheet.SetValue(0, 0, 10);

        Assert.Equal(40, sheet.GetValue(4, 2));
    }

    [Fact]
    public void ManyLoopsAreOrderedBeforeThoseThatReadThem()
    {
        var sheet = new Sheet(1, 9);
        Add("A1", "B1", "C1");
        Add("B1", "F1");
        Add("C1", "E1", "I1");
        Add("D1", "C1", "B1");
        Add("E1", "C1");
        Add("F1", "D1");
        Add("G1", "H1");
        Add("H1", "G1", "A1");

        Assert.Equal(["C1", "E1", "B1", "D1", "F1", "A1", "G1", "H1"], ComputationOrder.Sort(sheet.Computations).Select(static x => x.Target.ToString()));

        void Add(string target, params string[] observed) => sheet.Compute(target, observed, static _ => null);
    }

    private static Sheet DetailSheet()
    {
        var sheet = new Sheet(5, 4);
        sheet.Range("B2:C4").Configure(c => c.Kind = CellKind.Number);
        sheet.SetValues(0, 0, [
            ["品名", "数量", "単価", "金額"],
            ["ノート", 10m, 120m],
            [],
            ["ペン", 20m, 80m]
        ]);
        return sheet;
    }

    private sealed class Order
    {
        public ObservableCollection<Line> Lines { get; } = [];
    }

    private sealed class Line
    {
        public string? Name { get; set; }

        public decimal? Quantity { get; set; }

        public decimal? Price { get; set; }

        public decimal? Amount { get; set; }
    }

    private sealed class Slip
    {
        public ObservableCollection<Line> Lines { get; } = [];

        public ObservableCollection<Extra> Extras { get; } = [];
    }

    private sealed class Extra
    {
        public string? Name { get; set; }

        public string? Note { get; set; }
    }
}
