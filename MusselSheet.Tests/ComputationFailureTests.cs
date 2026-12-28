namespace MusselSheet;

using System.Globalization;
using System.Runtime.ExceptionServices;

public sealed class ComputationFailureTests : BunitContext
{
    private const string Failed = "計算できませんでした";

    public ComputationFailureTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void AFailedCellIsEmptyAndMarkedUntilItsSourceIsRight()
    {
        var sheet = RatioSheet();
        var worked = State(sheet, 0, 2);
        var changes = new List<string>();
        sheet.Changed += (_, e) => changes.Add($"{e.Kind} {e.Range}");

        sheet.SetValue(0, 1, 0m);
        var failed = State(sheet, 0, 2);
        sheet.SetValue(0, 1, 5m);

        Assert.Equal((5m, null), worked);
        Assert.Equal((null, Failed), failed);
        Assert.Equal((2m, null), State(sheet, 0, 2));
        Assert.Equal(["Values C1", "Values B1", "Values C1", "Values B1"], changes);
    }

    [Fact]
    public void AnEmptyResultAlsoRemovesTheMark()
    {
        var sheet = new Sheet(1, 3);
        using var first = sheet.Compute("B1", ["A1"], static x => x.Get<string>("A1") == "bad" ? throw new InvalidOperationException("Bad") : null);
        using var second = sheet.Compute("C1", ["B1"], static x => x.Get<string>("B1") is null ? "empty" : "value");

        sheet.SetValue(0, 0, "bad");
        var failed = (State(sheet, 0, 1), State(sheet, 0, 2));
        sheet.SetValue(0, 0, "good");

        Assert.Equal(((null, Failed), (null, Failed)), failed);
        Assert.Equal(((null, null), ("empty", null)), (State(sheet, 0, 1), State(sheet, 0, 2)));
    }

    [Fact]
    public void TheMessageFollowsTheLanguageOfTheUserAndTheOptions()
    {
        var sheet = RatioSheet();
        sheet.SetValue(0, 1, 0m);
        var culture = CultureInfo.CurrentUICulture;
        string? english;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            english = sheet["C1"].Error;
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
        }

        sheet.Options = new MusselSheetOptions { Cultures = { ["ja"] = new SheetCulture { Texts = new SheetTexts { ComputeFailed = "?" } } } };

        Assert.Equal("The value could not be calculated.", english);
        Assert.Equal("?", sheet.GetError(0, 2));
    }

    [Fact]
    public void ComputationsThatReadAFailedCellFailAndTheOthersDoNot()
    {
        var sheet = new Sheet(4, 5);
        sheet.SetValues(0, 0, [[10m, 2m], [10m, 5m], [10m, 1m]]);
        using var ratios = sheet.ComputeRows("C1:C3", ["A", "B"], static x => x.Get<decimal>("A") / x.Get<decimal>("B"));
        using var total = sheet.Compute("C4", ["C1:C3"], static x => x.Values("C1:C3").OfType<decimal>().Sum());
        using var doubled = sheet.ComputeRows("D1:D3", ["C"], static x => x.Get<decimal>("C") * 2m);
        using var top = sheet.Compute("D4", ["C1:C3"], static x => x.Get<decimal>("C1:C3"));
        using var unread = sheet.Compute("E1", ["A1", "C2"], static x => x.Get<decimal>("A1"));
        using var caught = sheet.Compute("E2", ["C2"], static x => x.Get<decimal?>("C2") ?? -1m);

        sheet.SetValue(1, 1, 0m);
        var failed = Enumerable.Range(0, 4).SelectMany(r => Enumerable.Range(2, 3).Select(c => State(sheet, r, c))).ToArray();
        sheet.SetValue(1, 1, 2m);

        Assert.Equal(
            [
                (5m, null), (10m, null), (10m, null),
                (null, Failed), (null, Failed), (null, Failed),
                (10m, null), (20m, null), (null, null),
                (null, Failed), (5m, null), (null, null)
            ],
            failed);
        Assert.Equal([5m, 20m, 10m, 5m], new[] { sheet.GetValue(1, 2), sheet.GetValue(3, 2), sheet.GetValue(1, 3), sheet.GetValue(1, 4) });
        Assert.All(Enumerable.Range(0, 4), r => Assert.All(Enumerable.Range(2, 3), c => Assert.Null(sheet.GetError(r, c))));
    }

    [Fact]
    public void TheMarksOfTheInputRulesAreNotPassedOn()
    {
        var sheet = RatioSheet();
        sheet.SetError(0, 0, "Rule");

        sheet.SetValue(0, 1, 4m);

        Assert.Equal((2.5m, null), State(sheet, 0, 2));
    }

    [Fact]
    public void AFailureWhenAComputationIsAddedIsAMark()
    {
        var sheet = new Sheet(1, 3);

        using var computation = sheet.Compute("C1", ["A1", "B1"], static x => x.Get<decimal>("A1") / x.Get<decimal>("B1"));
        var failed = State(sheet, 0, 2);
        sheet.SetValues(0, 0, [[10m, 2m]]);

        Assert.Equal((null, Failed), failed);
        Assert.True(sheet.GetSettings(0, 2).ReadOnly);
        Assert.Equal((5m, null), State(sheet, 0, 2));
    }

    [Fact]
    public void ADesignLoadsWithTheFailedCellsMarkedAndRefusesUnobservedNames()
    {
        var functions = new SheetFunctions();
        functions.AddComputation("Ratio", static x => x.Get<decimal>("A1") / x.Get<decimal>("B1"));
        var sheet = new Sheet(1, 3);
        sheet.SetValues(0, 0, [[10m, 0m]]);
        sheet.Compute("C1", ["A1", "B1"], functions.Computation("Ratio"));
        var design = sheet.ToDesign(functions, true);

        var loaded = Sheet.FromDesign(design, functions);
        design.Computations![0].Observed = [new SheetObservedDesign { Name = "A1" }];

        Assert.DoesNotContain(design.Values!, static x => x.Cell == "C1");
        Assert.Equal((null, Failed), State(loaded, 0, 2));
        Assert.Throws<ArgumentException>(() => Sheet.FromDesign(design, functions));
    }

    [Fact]
    public void ReadingAnUnobservedNameKeepsTheCellAndReachesTheCaller()
    {
        var sheet = new Sheet(1, 3);
        sheet.SetValue(0, 0, 1m);
        using var computation = sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1") > 1m ? x.Get<decimal>("C1") : 7m);
        var told = 0;
        sheet.ComputeFailed += (_, _) => told++;

        Assert.Throws<ArgumentException>(() => sheet.SetValue(0, 0, 2m));

        Assert.Equal((7m, null), State(sheet, 0, 1));
        Assert.Equal(0, told);
    }

    [Fact]
    public void AnArgumentExceptionOfTheFunctionIsAFailure()
    {
        var sheet = new Sheet(1, 2);
        using var computation = sheet.Compute("B1", ["A1"], static x =>
        {
            try
            {
                return x.Get<string>("Z1");
            }
            catch (ArgumentException)
            {
                throw new ArgumentException("Own");
            }
        });

        Assert.Equal((null, Failed), State(sheet, 0, 1));
    }

    [Fact]
    public void ComputeFailedTellsEachCauseOnceAfterEverythingIsComputed()
    {
        var sheet = new Sheet(4, 3);
        sheet.SetValues(0, 0, [[10m, 2m], [10m, 5m], [10m, 1m]]);
        using var ratios = sheet.ComputeRows("C1:C3", ["A", "B"], static x => x.Get<decimal>("A") / x.Get<decimal>("B"));
        using var total = sheet.Compute("C4", ["C1:C3"], static x => x.Values("C1:C3").Cast<decimal>().Sum());
        var told = new List<string>();
        sheet.ComputeFailed += (s, e) => told.Add($"{ReferenceEquals(s, sheet)} {e.Address} {e.Exception.GetType().Name} {sheet.GetValue(2, 2)} {sheet.GetError(3, 2)}");

        using (sheet.BeginUpdate())
        {
            sheet.SetValue(0, 1, 0m);
            sheet.SetValue(1, 1, 0m);
            sheet.SetValue(2, 1, 4m);
            Assert.Empty(told);
        }

        var first = told.ToArray();
        sheet.SetValue(0, 1, 1m);
        sheet.SetValue(1, 0, 20m);

        Assert.Equal([$"True C1 DivideByZeroException 2.5 {Failed}", $"True C2 DivideByZeroException 2.5 {Failed}"], first);
        Assert.Equal([$"True C2 DivideByZeroException 2.5 {Failed}"], told.Skip(2));
    }

    [Theory]
    [InlineData(0, "C1")]
    [InlineData(1, "C1")]
    [InlineData(2, "C1 C3")]
    public void ComputeFailedLeavesOutTheCellsAHandlerRepairsOrDeletes(int action, string expected)
    {
        var sheet = new Sheet(4, 4);
        sheet.SetValues(0, 0, [[10m, 2m], [10m, 5m], [10m, 1m]]);
        using var ratios = sheet.ComputeRows("C1:C3", ["A", "B"], static x => x.Get<decimal>("A") / x.Get<decimal>("B"));
        using var other = sheet.ComputeRows("D2:D3", ["C"], static x => x.Get<decimal>("C"));
        var told = new List<string>();
        sheet.ComputeFailed += (_, e) =>
        {
            told.Add(e.Address.ToString());
            if (told.Count > 1)
            {
                return;
            }

            switch (action)
            {
                case 0:
                    sheet.SetValues(1, 1, [[1m], [1m]]);
                    break;
                case 1:
                    sheet.DeleteColumns(2, 1);
                    break;
                default:
                    sheet.SetValue(1, 1, 1m);
                    break;
            }
        };

        sheet.SetValues(0, 1, [[0m], [0m], [0m]]);

        Assert.Equal(expected, String.Join(' ', told));
    }

    [Fact]
    public void ComputeFailedTellsTheCurrentAddressAndSkipsDeletedRows()
    {
        var sheet = new Sheet(4, 3);
        sheet.SetValues(0, 0, [[10m, 2m], [10m, 5m], [10m, 1m]]);
        using var ratios = sheet.ComputeRows("C1:C3", ["A", "B"], static x => x.Get<decimal>("A") / x.Get<decimal>("B"));
        var told = new List<string>();
        sheet.ComputeFailed += (_, e) =>
        {
            told.Add(e.Address.ToString());
            if (told.Count == 1)
            {
                sheet.DeleteRows(1, 1);
            }
        };

        sheet.SetValues(0, 1, [[0m], [0m], [0m]]);

        Assert.Equal(["C1", "C2"], told);
    }

    [Fact]
    public void SetErrorReplacesTheMessageAndTheCellStaysFailed()
    {
        var sheet = new Sheet(1, 4);
        sheet.SetValues(0, 0, [[10m, 2m]]);
        using var ratio = sheet.Compute("C1", ["A1", "B1"], static x => x.Get<decimal>("A1") / x.Get<decimal>("B1"));
        using var doubled = sheet.Compute("D1", ["C1", "A1"], static x => x.Get<decimal>("C1") * 2m);
        var messages = new Queue<string?>(["Divided by zero", null]);
        sheet.ComputeFailed += (_, e) => sheet[e.Address.Row, e.Address.Column].Error = messages.Dequeue();

        sheet.SetValue(0, 1, 0m);
        var replaced = (State(sheet, 0, 2), State(sheet, 0, 3));
        sheet.SetValue(0, 0, 20m);
        var again = (State(sheet, 0, 2), State(sheet, 0, 3));
        sheet.SetError(0, 2, "x");
        sheet.SetError(0, 2, null);
        sheet.AcceptChanges();
        var restored = State(sheet, 0, 2);
        sheet.SetError(0, 2, "x");
        sheet.SetValue(0, 1, 5m);

        Assert.Equal(((null, "Divided by zero"), (null, Failed)), replaced);
        Assert.Equal(((null, Failed), (null, Failed)), again);
        Assert.Equal((null, Failed), restored);
        Assert.Equal(((4m, null), (8m, null)), (State(sheet, 0, 2), State(sheet, 0, 3)));
    }

    [Fact]
    public void FailingAgainRestoresTheMessageAndTellsNoChangeWithoutOne()
    {
        var sheet = RatioSheet();
        sheet.SetValue(0, 1, 0m);
        var changes = new List<string>();
        sheet.Changed += (_, e) => changes.Add($"{e.Kind} {e.Range}");

        sheet.SetValue(0, 0, 20m);
        sheet.SetError(0, 2, "x");
        sheet.SetValue(0, 0, 30m);

        Assert.Equal((null, Failed), State(sheet, 0, 2));
        Assert.Equal(["Values A1", "Errors C1", "Errors C1", "Values A1"], changes);
    }

    [Fact]
    public void ComputeFailedSkipsADeletedColumnWhoseNeighborFailed()
    {
        var sheet = new Sheet(1, 4);
        sheet.SetValue(0, 0, 1m);
        using var first = sheet.Compute("B1", ["A1"], static x => 1m / x.Get<decimal>("A1"));
        using var second = sheet.Compute("C1", ["A1"], static x => x.Get<decimal>("A1") == 0m ? throw new NotSupportedException() : 1m);
        using var third = sheet.Compute("D1", ["A1"], static x => 1m / x.Get<decimal>("A1"));
        var told = new List<string>();
        sheet.ComputeFailed += (_, e) =>
        {
            told.Add($"{e.Address} {e.Exception.GetType().Name}");
            if (told.Count == 1)
            {
                sheet.DeleteColumns(2, 1);
            }
        };

        sheet.SetValue(0, 0, 0m);

        Assert.Equal("C1 DivideByZeroException", told[^1]);
        Assert.All(told, static x => Assert.EndsWith(nameof(DivideByZeroException), x, StringComparison.Ordinal));
    }

    [Fact]
    public void ComputeFailedComesAlsoWhenAnotherComputationThrows()
    {
        var sheet = RatioSheet();
        sheet.InsertColumns(3, 1);
        using var wrong = sheet.Compute("D1", ["B1"], static x => x.Get<decimal>("B1") == 0m ? x.Get<decimal>("Z1") : 1m);
        var told = new List<string>();
        sheet.ComputeFailed += (_, e) => told.Add(e.Address.ToString());

        Assert.Throws<ArgumentException>(() => sheet.SetValue(0, 1, 0m));

        Assert.Equal(["C1"], told);
    }

    [Fact]
    public void AValueTheAppSetsRemovesTheMark()
    {
        var sheet = RatioSheet();
        sheet.SetValue(0, 1, 0m);

        sheet.SetValue(0, 2, null);

        Assert.Equal((null, null), State(sheet, 0, 2));
    }

    [Fact]
    public void AComputationThatObservesItselfRecovers()
    {
        var sheet = new Sheet(1, 2);
        using var running = sheet.Compute("B1", ["A1", "B1"], static x => x.Get<decimal?>("A1") is { } value and >= 0m ? x.Get<decimal>("B1") + value : throw new InvalidOperationException("Negative"));

        sheet.SetValue(0, 0, -1m);
        var failed = State(sheet, 0, 1);
        sheet.SetValue(0, 0, 3m);
        sheet.SetValue(0, 0, 4m);

        Assert.Equal((null, Failed), failed);
        Assert.Equal((7m, null), State(sheet, 0, 1));
    }

    [Fact]
    public void ABalanceOverItsOwnColumnRecovers()
    {
        var sheet = new Sheet(4, 3);
        sheet.SetValues(0, 1, [[10], [10], [10], [10]]);
        sheet.ComputeRows("C1:C4", ["B1:B4", "C1:C4"], static x =>
        {
            var row = x.Address.Row;
            var above = row > 0 ? (x.Values("C1:C4")[row - 1] as int?) ?? 0 : 0;
            return above + (int)x.Values("B1:B4")[row]!;
        });

        sheet.SetValue(1, 1, "x");

        Assert.Equal([10, null, null, null], Balances());
        Assert.Equal([false, true, true, true], Enumerable.Range(0, 4).Select(r => sheet.GetError(r, 2) is not null));

        sheet.SetValue(0, 1, 20);

        Assert.Equal([20, null, null, null], Balances());
        Assert.Equal([false, true, true, true], Enumerable.Range(0, 4).Select(r => sheet.GetError(r, 2) is not null));

        sheet.SetValue(1, 1, 10);

        Assert.Equal([20, 30, 40, 50], Balances());
        Assert.All(Enumerable.Range(0, 4), r => Assert.Null(sheet.GetError(r, 2)));

        IEnumerable<object?> Balances() => Enumerable.Range(0, 4).Select(r => sheet.GetValue(r, 2));
    }

    [Theory]
    [InlineData(false, "C1:0 C1:9 C2:9")]
    [InlineData(true, "C1:0 E1:source C1:9")]
    public void ComputeFailedTellsOnlyTheLatestFailureWhenAHandlerChangesTheCells(bool reads, string expected)
    {
        var sheet = new Sheet(2, 6);
        sheet.Compute("E1", ["F1"], static x => x.Get<int>("F1") > 0 ? throw new InvalidOperationException("source") : 0);
        sheet.ComputeRows("C1:C2", ["A", "D1", "E1"], static x =>
        {
            if (x.Address.Row > 0)
            {
                x.Get<int>("E1");
            }

            return x.Get<int>("A") < 0 ? throw new InvalidOperationException($"{x.Get<int>("D1")}") : 1;
        });
        List<string> told = [];
        sheet.ComputeFailed += (_, e) =>
        {
            told.Add($"{e.Address}:{e.Exception.Message}");
            if (told.Count == 1)
            {
                using (sheet.BeginUpdate())
                {
                    sheet.SetValue(0, 3, 9);
                    sheet.SetValue(0, 5, reads ? 1 : 0);
                }
            }
        };

        using (sheet.BeginUpdate())
        {
            sheet.SetValue(0, 0, -1);
            sheet.SetValue(1, 0, -1);
        }

        Assert.Equal(expected, String.Join(' ', told));
    }

    [Fact]
    public void ComputeFailedTellsEveryCellBeforeTheExceptionOfAHandlerIsThrown()
    {
        var sheet = new Sheet(3, 3);
        sheet.ComputeRows("B1:B3", ["A1"], static x => x.Get<int>("A1") > 0 ? throw new NotSupportedException() : 0);
        List<string> told = [];
        sheet.ComputeFailed += (_, e) =>
        {
            told.Add(e.Address.ToString());
            throw new InvalidOperationException(e.Address.ToString());
        };

        var thrown = Assert.Throws<InvalidOperationException>(() => sheet.SetValue(0, 0, 1));
        sheet.SetValue(0, 2, 1);

        Assert.Equal("B1", thrown.Message);
        Assert.Equal(["B1", "B2", "B3"], told);
    }

    [Fact]
    public void AHandlerThatRepairsAnAddedComputationAlsoRepairsThoseThatReadIt()
    {
        var sheet = new Sheet(1, 4);
        sheet.Compute("C1", ["A1", "B1"], static x => x.Get<int>("A1") + x.Get<int>("B1"));
        sheet.Compute("D1", ["A1"], static x => x.Get<int>("A1"));
        sheet.SetValue(0, 0, -1);
        sheet.ComputeFailed += (_, _) => sheet.SetValue(0, 0, 5);

        sheet.Compute("B1", ["A1"], static x => x.Get<int>("A1") < 0 ? throw new NotSupportedException() : x.Get<int>("A1") * 2);

        Assert.Equal([10, 15, 5], Enumerable.Range(1, 3).Select(x => sheet.GetValue(0, x)));
    }

    [Fact]
    public void ComputeFailedTellsACellOnceWhenTheFunctionThrowsTheSameException()
    {
        var sheet = new Sheet(2, 3);
        var exception = new InvalidOperationException();
        sheet.ComputeRows("C1:C2", ["A1", "B1"], x => x.Get<int>("A1") > 0 ? throw exception : 0);
        List<string> told = [];
        sheet.ComputeFailed += (_, e) =>
        {
            told.Add(e.Address.ToString());
            if (told.Count == 1)
            {
                sheet.SetValue(0, 1, 1);
            }
        };

        sheet.SetValue(0, 0, 1);

        Assert.Equal(["C1", "C2", "C1"], told);
    }

    [Fact]
    public void AFailureInAnotherColumnIsReadWhileTheOwnRowsRecover()
    {
        var sheet = new Sheet(2, 4);
        sheet.SetValues(0, 0, [[0, 1], [0, 1]]);
        sheet.ComputeRows("C1:C2", ["A"], static x => 10 / x.Get<int>("A"));
        sheet.ComputeRows("D1:D2", ["B", "C1:C2"], static x => x.Get<int>("B") + x.Values("C1:C2").Count);

        sheet.SetValue(0, 0, 5);

        Assert.Equal([null, null], [sheet.GetValue(0, 3), sheet.GetValue(1, 3)]);
        Assert.NotNull(sheet.GetError(0, 3));

        sheet.SetValue(1, 0, 5);

        Assert.Equal([3, 3], [sheet.GetValue(0, 3), sheet.GetValue(1, 3)]);
    }

    [Fact]
    public void OnlyTheCausesThrowWhenThousandsOfCellsFail()
    {
        const int rows = 3000;
        var sheet = new Sheet(rows + 1, 4);
        using var ratios = sheet.ComputeRows($"B1:B{rows}", ["A", $"D{rows + 1}"], x => 1m / x.Get<decimal>($"D{rows + 1}"));
        using var doubled = sheet.ComputeRows($"C1:C{rows}", ["B"], static x => x.Get<decimal>("B") * 2m);
        using var total = sheet.Compute($"C{rows + 1}", [$"C1:C{rows}"], x => x.Values($"C1:C{rows}").OfType<decimal>().Sum());
        sheet.SetValue(rows, 3, 1m);
        var thread = Environment.CurrentManagedThreadId;
        var (thrown, told) = (0, 0);
        sheet.ComputeFailed += (_, _) => told++;
        AppDomain.CurrentDomain.FirstChanceException += Count;
        try
        {
            sheet.SetValue(rows, 3, 0m);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Count;
        }

        Assert.Equal((rows, rows), (thrown, told));
        Assert.Equal((null, Failed), State(sheet, rows, 2));

        void Count(object? sender, FirstChanceExceptionEventArgs e) => thrown += Environment.CurrentManagedThreadId == thread ? 1 : 0;
    }

    [Fact]
    public async Task ACommitThatMakesAComputationFailIsStoredToldDrawnAndUndone()
    {
        var sheet = RatioSheet();
        var committed = new List<string>();
        var cut = Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, sheet)
            .Add(x => x.CellCommitted, e => committed.Add($"{e.Address} {e.Value}")));

        var result = await cut.InvokeAsync(() => cut.Instance.CommitAsync(0, 1, "0", false));
        var cell = cut.Find(".mussel-sheet-row[data-r='0'] .mussel-sheet-cell[data-c='2']");
        var drawn = (cell.TextContent.Trim(), cell.GetAttribute("title"), cell.ClassList.Contains("mussel-sheet-error"));
        await cut.InvokeAsync(cut.Instance.UndoAsync);
        cell = cut.Find(".mussel-sheet-row[data-r='0'] .mussel-sheet-cell[data-c='2']");

        Assert.True(result.Ok);
        Assert.Equal(["B1 0", "B1 2"], committed);
        Assert.Equal((string.Empty, Failed, true), drawn);
        Assert.Equal(("5", null), (cell.TextContent.Trim(), cell.GetAttribute("title")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedCellTheUserMayEditIsClearedAndUndone(bool type)
    {
        var sheet = RatioSheet();
        sheet["C1"].Configure(static c => c.ReadOnly = false);
        sheet.SetValue(0, 1, 0m);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        await cut.InvokeAsync(() => type ? cut.Instance.CommitAsync(0, 2, "3", false) : cut.Instance.ClearAsync(0, 2));
        var edited = State(sheet, 0, 2);
        await cut.InvokeAsync(cut.Instance.UndoAsync);

        Assert.Equal((type ? 3m : null, null), edited);
        Assert.Equal((null, Failed), State(sheet, 0, 2));
    }

    private static (object? Value, string? Error) State(Sheet sheet, int row, int column) => (sheet.GetValue(row, column), sheet.GetError(row, column));

    private static Sheet RatioSheet()
    {
        var sheet = new Sheet(1, 3);
        sheet.Range("A1:C1").Configure(static c => c.Kind = CellKind.Number);
        sheet.SetValues(0, 0, [[10m, 2m]]);
        sheet.Compute("C1", ["A1", "B1"], static x => x.Get<decimal>("A1") / x.Get<decimal>("B1"));
        return sheet;
    }
}
