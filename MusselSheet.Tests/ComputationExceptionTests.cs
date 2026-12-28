namespace MusselSheet;

using System.ComponentModel;

public sealed class ComputationExceptionTests : BunitContext
{
    public ComputationExceptionTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void TheOtherRowsAndComputationsRunBeforeTheExceptionIsThrown()
    {
        var sheet = new Sheet(5, 4);
        sheet.SetValues(0, 0, [[10m, 2m], [10m, 2m], [10m, 2m], [10m, 2m]]);
        using var ratios = sheet.ComputeRows("C1:C4", ["A", "B"], static x => x.Get<decimal>("A") / (x.Get<decimal>("B") is var divisor and not 0m ? divisor : x.Get<decimal>("Z")));
        using var total = sheet.Compute("C5", ["C1:C4"], static x => x.Values("C1:C4").OfType<decimal>().Sum());
        using var doubled = sheet.Compute("D1", ["A4"], static x => x.Get<decimal>("A4") * 2);

        Assert.Throws<ArgumentException>(() =>
        {
            using (sheet.BeginUpdate())
            {
                sheet.SetValue(1, 1, 0m);
                sheet.SetValue(2, 1, 5m);
                sheet.SetValue(3, 0, 20m);
            }
        });
        var thrown = Enumerable.Range(0, 5).Select(x => sheet.GetValue(x, 2)).ToArray();
        sheet.SetValue(1, 1, 1m);

        Assert.Equal([5m, 5m, 2m, 10m, 22m], thrown);
        Assert.Equal(40m, sheet.GetValue(0, 3));
        Assert.Equal((10m, 27m), (sheet.GetValue(1, 2), sheet.GetValue(4, 2)));
    }

    [Theory]
    [InlineData("B2,B3,C1,D1", "B2")]
    [InlineData("C1,D1", "C1")]
    [InlineData("D1", "D1")]
    public void OnlyTheFirstExceptionIsThrown(string failing, string expected)
    {
        var sheet = new Sheet(3, 4);
        var cells = new List<string>();
        var calls = 0;
        using var rows = sheet.ComputeRows("B1:B3", ["A"], Compute);
        using var watching = sheet.Compute("C1", ["B1:B3"], Compute);
        using var later = sheet.Compute("D1", ["A1"], Compute);
        cells.AddRange(failing.Split(','));

        var thrown = Assert.Throws<ArgumentException>(() => sheet.SetValues(0, 0, [["a"], ["b"], ["c"]]));

        Assert.StartsWith($"'not {expected}'", thrown.Message, StringComparison.Ordinal);

        object? Compute(CellComputeContext x) => cells.Contains(x.Address.ToString()) ? x.Get<string>($"not {x.Address}") : ++calls;
    }

    [Fact]
    public void TheChangeIsToldBeforeTheExceptionIsThrown()
    {
        var sheet = RatioSheet();
        var changes = new List<string>();
        sheet.Changed += (_, e) => changes.Add($"{e.Kind} {e.Range}");

        Assert.Throws<ArgumentException>(() => sheet.SetValue(0, 1, 0m));
        Assert.Throws<ArgumentException>(() =>
        {
            using (sheet.BeginUpdate())
            {
                sheet.SetValue(0, 0, 20m);
            }
        });

        Assert.Equal(["Values B1", "Reset "], changes);
    }

    [Fact]
    public void AComputationThatThrowsWhenItIsAddedIsNotKept()
    {
        var sheet = new Sheet(2, 3);

        Assert.Throws<ArgumentException>(() => sheet.Compute("C1", ["A1"], static x => x.Get<decimal>("A1") / x.Get<decimal>("B1")));
        sheet.SetValue(0, 0, 10m);

        Assert.Empty(sheet.Computations);
        Assert.False(sheet.GetSettings(0, 2).ReadOnly);
    }

    [Fact]
    public void TheChangeIsToldAndComputedWhenABoundGetterThrows()
    {
        var sheet = new Sheet(1, 3);
        var source = new Source();
        using var binding = sheet.Bind(source).Cell("A1", static x => x.Value);
        using var computation = sheet.Compute("C1", ["A1"], static x => x.Get<string>("A1"));
        var changes = new List<string>();
        sheet.Changed += (_, e) => changes.Add($"{e.Kind} {e.Range}");
        source.Broken = true;

        Assert.Throws<InvalidOperationException>(() => sheet.SetValue(0, 0, "x"));

        Assert.Equal("x", sheet.GetValue(0, 2));
        Assert.Equal(["Values C1", "Values A1"], changes);
    }

    [Fact]
    public void AnExceptionBehindASetterIsNotTheMarkOfTheTypedCell()
    {
        var sheet = new Sheet(1, 3);
        using var binding = sheet.Bind(new Pair()).Cell("A1", static x => x.Quantity).Cell("B1", static x => x.Boxes);
        using var computation = sheet.Compute("C1", ["B1"], static x => x.Get<decimal>("B1") == 0m ? x.Get<decimal>("Z1") : 1m);

        Assert.Throws<ArgumentException>(() => sheet.SetValue(0, 0, 0m));

        Assert.Equal((0m, 0m), (sheet.GetValue(0, 0), sheet.GetValue(0, 1)));
        Assert.Null(sheet.GetError(0, 0));
    }

    [Fact]
    public async Task ACommitIsDrawnAndUndoneWhenAComputationThrows()
    {
        var sheet = RatioSheet();
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        await Assert.ThrowsAsync<ArgumentException>(() => cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 1, "0", false)));
        var drawn = cut.Find(".mussel-sheet-row[data-r='0'] .mussel-sheet-cell[data-c='1']").TextContent.Trim();
        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.Equal("0", drawn);
        Assert.Equal((2m, 5m), (sheet.GetValue(0, 1), sheet.GetValue(0, 2)));
    }

    [Theory]
    [InlineData("insertRowsAbove")]
    [InlineData("deleteRows")]
    [InlineData("insertColumnsLeft")]
    [InlineData("deleteColumns")]
    public async Task InsertedAndDeletedLinesAreUndoneWhenAComputationThrows(string action)
    {
        var sheet = SizedSheet();
        var cut = RenderEditable(sheet);

        await Assert.ThrowsAsync<ArgumentException>(() => cut.InvokeAsync(() => cut.Instance.ChangeStructureAsync(action, 1, 1, 1, 1, 1, 1)));
        var changed = (sheet.RowCount, sheet.ColumnCount);
        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.NotEqual((3, 3), changed);
        Assert.Equal((3, 3), (sheet.RowCount, sheet.ColumnCount));
        Assert.Equal(["a", "b", "c", "d"], new[] { sheet.GetValue(0, 0), sheet.GetValue(0, 1), sheet.GetValue(1, 0), sheet.GetValue(1, 1) });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARowAddedAtTheEndIsUndoneWhenAComputationThrows(bool paste)
    {
        var sheet = SizedSheet();
        var cut = RenderEditable(sheet);

        await Assert.ThrowsAsync<ArgumentException>(() => cut.InvokeAsync(async () =>
        {
            if (paste)
            {
                await cut.Instance.PasteTextAsync(CellRange.Parse("A3"), "x\ny").ConfigureAwait(true);
            }
            else
            {
                await cut.Instance.AddRowFromScriptAsync(2, 0).ConfigureAwait(true);
            }
        }));
        var added = sheet.RowCount;
        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.Equal((4, 3), (added, sheet.RowCount));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APasteOrAClearThatStopsHalfWayIsOneUndoStep(bool paste)
    {
        var sheet = new Sheet(3, 1);
        sheet.SetValues(0, 0, [["a"], ["b"], ["c"]]);
        sheet.Range("A:A").Configure(static c => c.Validator = static x => x.Text == "bad" ? throw new InvalidOperationException("Validator") : null);
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.CellCommitting, static e =>
            {
                if ((e.Reason == CellChangeReason.ClearContents) && (e.Address.Row == 2))
                {
                    throw new InvalidOperationException("Handler");
                }
            }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => cut.InvokeAsync(() => paste ? cut.Instance.PasteTextAsync(CellRange.Parse("A1"), "x\ny\nbad") : cut.Instance.ClearRangeAsync(0, 0, 2, 0)));
        var stopped = Enumerable.Range(0, 3).Select(x => sheet.GetValue(x, 0)).ToArray();
        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.Equal(paste ? ["x", "y", "c"] : [null, null, "c"], stopped);
        Assert.Equal(["a", "b", "c"], Enumerable.Range(0, 3).Select(x => sheet.GetValue(x, 0)));
        Assert.False(cut.Instance.CanUndo);
    }

    private static Sheet RatioSheet()
    {
        var sheet = new Sheet(1, 3);
        sheet.Range("A1:C1").Configure(static c => c.Kind = CellKind.Number);
        sheet.SetValues(0, 0, [[10m, 2m]]);
        sheet.Compute("C1", ["A1", "B1"], static x => x.Get<decimal>("A1") / (x.Get<decimal>("B1") is var divisor and not 0m ? divisor : x.Get<decimal>("Z1")));
        return sheet;
    }

    // The computation throws while the sheet is not 3 x 3
    private static Sheet SizedSheet()
    {
        var sheet = new Sheet(3, 3);
        sheet.SetValues(0, 0, [["a", "b"], ["c", "d"]]);
        sheet.Compute("C3", ["A1"], static x => (x.Sheet.RowCount == 3) && (x.Sheet.ColumnCount == 3) ? null : x.Get<string>("Z1"));
        return sheet;
    }

    private IRenderedComponent<MusselSheetView> RenderEditable(Sheet sheet) =>
        Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.LastRowEnterMode, SheetLastRowEnterMode.AddRow)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.AllowInsertColumns, true)
            .Add(x => x.AllowDeleteColumns, true)
            .Add(x => x.Pasting, static e => e.AddRows = true));

    private sealed class Source
    {
        public bool Broken { get; set; }

        public string? Value
        {
            get => Broken ? throw new InvalidOperationException("Broken") : field;
            set;
        }
    }

    // Setting the quantity also changes the boxes
    private sealed class Pair : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public decimal Quantity
        {
            get;
            set
            {
                field = value;
                Boxes = value / 10m;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Boxes)));
            }
        } = 10m;

        public decimal Boxes { get; set; } = 1m;
    }
}
