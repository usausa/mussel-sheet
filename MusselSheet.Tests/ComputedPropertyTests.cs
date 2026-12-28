namespace MusselSheet;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

public sealed class ComputedPropertyTests : BunitContext
{
    public ComputedPropertyTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void AnElementAddedByTheAppGetsItsAmountAndTheTotalFollows()
    {
        var order = new Order { Lines = [new Line { Quantity = 2m, Price = 10m }] };
        var sheet = new Sheet(4, 3);
        using var binding = Bind(sheet, order);

        order.Lines.Add(new Line { Quantity = 3m, Price = 20m });

        Assert.Equal((60m, 80m), (sheet.GetValue(2, 2), sheet.GetValue(0, 2)));
        Assert.Equal((60m, 80m), (order.Lines[1].Amount, order.Total));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APropertyChangedByASetterIsReadInAnyOrderOfRegistration(bool sumFirst)
    {
        var taxed = new Taxed();
        var sheet = new Sheet(5, 1);
        if (sumFirst)
        {
            ComputeSum();
        }

        sheet.Compute("A2", ["A1"], static x => x.Get<decimal>("A1"));
        if (!sumFirst)
        {
            ComputeSum();
        }

        using var binding = sheet.Bind(taxed).Cell("A2", static x => x.Total).Cell("A3", static x => x.Tax).Cell("A5", static x => x.Shown);

        sheet.SetValue(0, 0, 100m);

        Assert.Equal((10m, 110m, 220m), (sheet.GetValue(2, 0), sheet.GetValue(3, 0), sheet.GetValue(4, 0)));
        Assert.Equal((100m, 10m, 220m), (taxed.Total, taxed.Tax, taxed.Shown));

        void ComputeSum()
        {
            sheet.Compute("A4", ["A1", "A3"], static x => x.Get<decimal>("A1") + x.Get<decimal>("A3"));
            sheet.Compute("A5", ["A4"], static x => x.Get<decimal>("A4") * 2);
        }
    }

    [Fact]
    public void AComputedPropertyChangedByALaterSetterIsWrittenBackBeforeTheNextRound()
    {
        var crossed = new Crossed();
        var sheet = new Sheet(5, 1);
        var runs = 0;
        sheet.Compute("A2", ["A1", "A5"], static x => x.Get<decimal>("A1") + x.Get<decimal>("A5"));
        sheet.Compute("A3", ["A2"], x =>
        {
            runs++;
            return x.Get<decimal>("A2") * 2;
        });
        sheet.Compute("A4", ["A1"], static x => x.Get<decimal>("A1"));
        using var binding = sheet.Bind(crossed).Cell("A2", static x => x.Sum).Cell("A4", static x => x.Copy).Cell("A5", static x => x.Extra);
        var before = runs;

        sheet.SetValue(0, 0, 100m);
        var first = (runs, sheet.GetValue(1, 0), sheet.GetValue(2, 0), crossed.Sum);
        crossed.KeepsExtra = true;
        sheet.SetValue(0, 0, 200m);

        Assert.Equal((before + 2, 101m, 202m, 101m), first);
        Assert.Equal((before + 3, 201m, 402m, 201m), (runs, sheet.GetValue(1, 0), sheet.GetValue(2, 0), crossed.Sum));
    }

    [Fact]
    public void AnElementChangedByTheAppGetsItsAmountAndTheTotalFollows()
    {
        var order = new Order { Lines = [new Line { Quantity = 2m, Price = 10m }, new Line { Quantity = 3m, Price = 20m }] };
        var sheet = new Sheet(4, 3);
        using var binding = Bind(sheet, order);

        order.Lines[0].Set(5m, 100m);

        Assert.Equal((500m, 560m), (sheet.GetValue(1, 2), sheet.GetValue(0, 2)));
        Assert.Equal((500m, 560m), (order.Lines[0].Amount, order.Total));
        Assert.Equal([20m, 500m], order.Lines[0].Written);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangingTheWholeObjectComputesOnceFromTheNewValues(bool refresh)
    {
        var old = new Line { Quantity = 2m, Price = 10m };
        var order = new Order { Rate = 1m, Lines = [old] };
        var sheet = new Sheet(4, 3);
        using var binding = Bind(sheet, order);
        var kinds = new List<SheetChangeKind>();
        sheet.Changed += (_, e) => kinds.Add(e.Kind);
        (order.Rate, order.Lines) = (2m, [new Line { Quantity = 3m, Price = 20m }]);

        if (refresh)
        {
            binding.Refresh();
        }
        else
        {
            order.TellAll();
        }

        Assert.Equal((120m, 120m), (order.Lines[0].Amount, order.Total));
        Assert.Equal([120m], order.Lines[0].Written);
        Assert.Equal([20m], old.Written);
        Assert.Equal(SheetChangeKind.Reset, kinds[^1]);
        Assert.Single(kinds, SheetChangeKind.Reset);
    }

    [Fact]
    public async Task ReplacingTheListForgetsTheUndoStepsWhenAComputationThrows()
    {
        var order = new Order { Rate = 1m, Lines = [new Line { Quantity = 2m, Price = 10m }] };
        var sheet = new Sheet(4, 3);
        using var binding = Bind(sheet, order);
        using var ratio = sheet.Compute("B1", ["A2"], static x => x.Get<decimal>("A2") == 0m ? x.Get<decimal>("Z1") : 1m);
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(1, 1, "30", false));
        var before = cut.Instance.CanUndo;
        order.Lines = [new Line { Price = 5m }];

        await Assert.ThrowsAsync<ArgumentException>(() => cut.InvokeAsync(order.TellAll));

        Assert.True(before);
        Assert.False(cut.Instance.CanUndo);
        Assert.Equal(5m, sheet.GetValue(1, 1));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TheResultIsWrittenWhicheverIsRegisteredFirst(bool boundFirst, bool inUpdate)
    {
        var order = new Order { Rate = 2m, Total = 7m, Lines = [new Line { Quantity = 2m, Price = 10m, Amount = 99m }] };
        var sheet = new Sheet(4, 3);
        using (inUpdate ? sheet.BeginUpdate() : null)
        {
            if (boundFirst)
            {
                BindOnly(sheet, order);
                Compute(sheet);
            }
            else
            {
                Compute(sheet);
                BindOnly(sheet, order);
            }
        }

        Assert.Equal((40m, 40m), (sheet.GetValue(1, 2), sheet.GetValue(0, 2)));
        Assert.Equal((40m, 40m), (order.Lines[0].Amount, order.Total));
        Assert.Equal([99m, 40m], order.Lines[0].Written);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AComputedPropertyTheAppSetsIsWrittenBack(bool sameResult)
    {
        var order = new Order { Lines = [new Line { Quantity = 2m, Price = 10m }, new Line { Quantity = 1m, Price = 1m }] };
        var sheet = new Sheet(4, 3);
        using var binding = Bind(sheet, order);
        var calls = 0;
        using var counted = sheet.Compute("B1", ["C2"], _ => ++calls);
        var before = calls;
        order.Lines[0].Amount = 99m;
        order.Total = 98m;

        if (sameResult)
        {
            order.Lines[0].Set(4m, 5m);
        }
        else
        {
            order.Lines[0].Tell(nameof(Line.Amount));
        }

        order.Tell(nameof(Order.Total));

        Assert.Equal((20m, 21m), (sheet.GetValue(1, 2), sheet.GetValue(0, 2)));
        Assert.Equal((20m, 21m), (order.Lines[0].Amount, order.Total));
        Assert.Equal([20m, 99m, 20m], order.Lines[0].Written);
        Assert.Equal([1m], order.Lines[1].Written);
        Assert.Equal(before, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARoundingSetterIsShownInTheComputedCell(bool boundFirst)
    {
        var model = new Rounded();
        var sheet = new Sheet(1, 3);
        sheet.SetValue(0, 0, 10m);
        if (boundFirst)
        {
            sheet.Bind(model).Cell("B1", static x => x.Value);
        }

        sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1") / 4m);
        if (!boundFirst)
        {
            sheet.Bind(model).Cell("B1", static x => x.Value);
        }

        var first = (sheet.GetValue(0, 1), model.Value);
        sheet.SetValue(0, 0, 14m);

        Assert.Equal((2m, 2m), first);
        Assert.Equal((4m, 4m), (sheet.GetValue(0, 1), model.Value));
    }

    [Fact]
    public void ARoundingSetterOfAnElementIsShownInTheComputedCell()
    {
        var order = new Order { Rate = 1m, Lines = [new Line { Quantity = 3m, Price = 1.2m, Rounds = true }] };
        var sheet = new Sheet(4, 3);

        using var binding = Bind(sheet, order);

        Assert.Equal((4m, 4m), (sheet.GetValue(1, 2), order.Lines[0].Amount));
        Assert.Equal((4m, 4m), (sheet.GetValue(0, 2), order.Total));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AComputedCellKeepsItsValueWhenThePropertyHasNoSetter(bool boundFirst)
    {
        var model = new Fixed { Value = 1m };
        var sheet = new Sheet(1, 2);
        sheet.SetValue(0, 0, 3m);
        if (boundFirst)
        {
            sheet.Bind(model).Cell("B1", static x => x.Value);
        }

        sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1") * 2m);
        if (!boundFirst)
        {
            sheet.Bind(model).Cell("B1", static x => x.Value);
        }

        var first = sheet.GetValue(0, 1);
        model.Tell();

        Assert.Equal((6m, 6m), (first, sheet.GetValue(0, 1)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailedComputationLeavesThePropertyEmptyAndTheCellMarked(bool boundFirst)
    {
        var model = new Results();
        var sheet = new Sheet(1, 5);
        sheet.SetValue(0, 0, 2m);
        if (boundFirst)
        {
            BindResults();
        }

        sheet.Compute("B1", ["A1"], static x => 10m / x.Get<decimal>("A1"));
        sheet.Compute("C1", ["A1"], static x => 10m / x.Get<decimal>("A1"));
        sheet.Compute("D1", ["A1"], static x => 10m / x.Get<decimal>("A1"));
        if (!boundFirst)
        {
            BindResults();
        }

        var worked = (model.Number, model.Optional, model.Checked);
        sheet.SetValue(0, 0, 0m);
        var failed = (model.Number, model.Optional, model.Checked);
        (model.Number, model.Optional) = (7m, 8m);
        model.TellAll();
        var told = (model.Number, model.Optional);
        var cells = Enumerable.Range(1, 3).Select(x => (sheet.GetValue(0, x), sheet.GetError(0, x))).ToArray();
        sheet.SetValue(0, 0, 5m);

        Assert.Equal((5m, 5m, 5m), worked);
        Assert.Equal((0m, null, 5m), failed);
        Assert.Equal((0m, null), told);
        Assert.All(cells, static x => Assert.Equal((null, "計算できませんでした"), x));
        Assert.Equal((2m, 2m, 2m), (model.Number, model.Optional, model.Checked));
        Assert.Equal([2m, 2m, 2m], Enumerable.Range(1, 3).Select(x => sheet.GetValue(0, x)));
        Assert.All(Enumerable.Range(1, 3), x => Assert.Null(sheet.GetError(0, x)));

        void BindResults() => sheet.Bind(model)
            .Cell("B1", static x => x.Number)
            .Cell("C1", static x => x.Optional)
            .Cell("D1", static x => x.Checked);
    }

    [Fact]
    public void TheMarkOfARefusedResultGoesWhenThePropertyTakesIt()
    {
        var model = new Capped { Limit = 10m };
        var sheet = new Sheet(1, 2);
        sheet.Bind(model).Cell("B1", static x => x.Value);
        sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.SetValue(0, 0, 50m);
        Assert.Equal((50m, 0m, "Limit"), (sheet.GetValue(0, 1), model.Value, sheet.GetError(0, 1)));

        model.TellAll();
        Assert.Equal((50m, 0m, "Limit"), (sheet.GetValue(0, 1), model.Value, sheet.GetError(0, 1)));

        model.Limit = 100m;
        model.TellAll();
        Assert.Equal((50m, 50m, null), (sheet.GetValue(0, 1), model.Value, sheet.GetError(0, 1)));
    }

    [Fact]
    public void TheMarksOfTheAppStayWhenAResultIsWrittenBack()
    {
        var model = new Capped { Limit = 100m };
        var sheet = new Sheet(1, 2);
        sheet.Bind(model).Cell("B1", static x => x.Value);
        sheet.Compute("B1", ["A1"], static x => 10m / x.Get<decimal>("A1"));
        sheet.SetValue(0, 0, 2m);

        sheet.SetError(0, 1, "App");
        model.TellAll();
        Assert.Equal("App", sheet.GetError(0, 1));

        model.Setting = () => sheet.SetError(0, 1, "Setter");
        model.Reset(1m);
        Assert.Equal((5m, "Setter"), (model.Value, sheet.GetError(0, 1)));

        model.Setting = null;
        sheet.SetValue(0, 0, 0m);
        sheet.SetError(0, 1, "Failed");
        model.Reset(1m);
        Assert.Equal((0m, "Failed"), (model.Value, sheet.GetError(0, 1)));
    }

    [Fact]
    public void TheMarkGoesWhenTheAppGivesThePropertyTheRefusedResult()
    {
        var model = new Capped { Limit = 10m };
        var sheet = new Sheet(1, 2);
        sheet.Bind(model).Cell("B1", static x => x.Value);
        sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.SetValue(0, 0, 50m);

        model.Limit = 100m;
        model.Reset(50m);

        Assert.Equal((50m, null), (sheet.GetValue(0, 1), sheet.GetError(0, 1)));
    }

    [Theory]
    [InlineData(10, 100, "Limit")]
    [InlineData(100, 10, "Limit")]
    [InlineData(10, 10, "Limit")]
    [InlineData(100, 100, null)]
    public void AMarkStaysWhileOneOfTwoPropertiesRefusesTheResult(int first, int second, string? expected)
    {
        Capped[] models = [new() { Limit = 10m }, new() { Limit = 10m }];
        var sheet = new Sheet(1, 2);
        foreach (var model in models)
        {
            sheet.Bind(model).Cell("B1", static x => x.Value);
        }

        var computation = sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.SetValue(0, 0, 50m);
        Assert.Equal("Limit", sheet.GetError(0, 1));

        (models[0].Limit, models[1].Limit) = (first, second);
        computation.WriteLater(sheet.Rows[0]);

        Assert.Equal(expected, sheet.GetError(0, 1));
    }

    [Fact]
    public void AMarkOfTheAppInPlaceOfARefusalStaysWhenThePropertyTakesTheResult()
    {
        var model = new Capped { Limit = 10m };
        var sheet = new Sheet(1, 2);
        sheet.Bind(model).Cell("B1", static x => x.Value);
        sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.SetValue(0, 0, 50m);
        sheet.SetError(0, 1, "App");

        model.Limit = 100m;
        model.Reset(50m);

        Assert.Equal("App", sheet.GetError(0, 1));
    }

    [Fact]
    public void ARefusalIsForgottenOnceThePropertyTakesTheResult()
    {
        var model = new Capped { Limit = 10m };
        var sheet = new Sheet(1, 2);
        sheet.Bind(model).Cell("B1", static x => x.Value);
        sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.SetValue(0, 0, 50m);
        model.Limit = 100m;
        model.Reset(50m);

        sheet.SetError(0, 1, "Limit");
        model.Reset(50m);

        Assert.Equal("Limit", sheet.GetError(0, 1));
    }

    [Fact]
    public void AMarkOfTheInputRulesStaysAlsoWithTheTextOfARefusal()
    {
        var model = new Capped { Limit = 100m };
        var sheet = new Sheet(1, 1);
        sheet.Bind(model).Cell("A1", static x => x.Value);
        sheet.SetValue(0, 0, 150m);
        Assert.Equal("Limit", sheet.GetError(0, 0));

        sheet.SetInput(0, 0, 70m, "70", "Limit");

        Assert.Equal((70m, "Limit"), (model.Value, sheet.GetError(0, 0)));
    }

    [Fact]
    public void AMarkOfTheInputRulesStaysAfterAComputationWithARefusalStopped()
    {
        var model = new Capped { Limit = 10m };
        var sheet = new Sheet(1, 2);
        sheet.Bind(model).Cell("B1", static x => x.Value);
        var computation = sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.SetValue(0, 0, 50m);
        computation.Dispose();

        sheet.SetInput(0, 1, 5m, "5", "Limit");

        Assert.Equal((5m, "Limit"), (model.Value, sheet.GetError(0, 1)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheMarkGoesWhenAPropertyBoundInPlaceOfTheOneThatRefusedTakesTheResult(bool same)
    {
        var model = new Capped { Limit = 10m };
        var sheet = new Sheet(1, 2);
        sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.SetValue(0, 0, 50m);
        using (sheet.Bind(model).Cell("B1", static x => x.Value))
        {
            Assert.Equal("Limit", sheet.GetError(0, 1));
        }

        var next = same ? model : new Capped();
        next.Limit = 100m;
        sheet.Bind(next).Cell("B1", static x => x.Value);

        Assert.Equal((50m, 50m, null), (next.Value, sheet.GetValue(0, 1), sheet.GetError(0, 1)));
    }

    [Fact]
    public void TheMarkOfASetterThatThrowsAfterItStoredTheResultStaysUntilItTakesOne()
    {
        var model = new Late { IsLate = true };
        var sheet = new Sheet(1, 2);
        sheet.Bind(model).Cell("B1", static x => x.Value);
        var computation = sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.SetValue(0, 0, 50m);
        Assert.Equal((50m, 50m, "Late"), (model.Value, sheet.GetValue(0, 1), sheet.GetError(0, 1)));

        computation.Refresh();
        Assert.Equal("Late", sheet.GetError(0, 1));

        model.IsLate = false;
        model.Value = 20m;
        Assert.Equal((50m, null), (model.Value, sheet.GetError(0, 1)));
    }

    [Fact]
    public void TheMarkGoesWhenAnotherElementAlreadyHoldsTheResultThatThrewLate()
    {
        var order = new Lates { Lines = [new Late { IsLate = true }] };
        var sheet = new Sheet(1, 2);
        sheet.ComputeRows("B1", ["A"], static x => x.Get<decimal>("A"));
        sheet.SetValue(0, 0, 50m);
        sheet.Bind(order).Rows("A1:B1", static x => x.Lines, static c => c.Column("B", static x => x.Value));
        Assert.Equal("Late", sheet.GetError(0, 1));

        order.Lines[0] = new Late { Value = 50m };

        Assert.Equal((50m, null), (sheet.GetValue(0, 1), sheet.GetError(0, 1)));
    }

    [Fact]
    public void ARefusalLetsGoOfADeletedRow()
    {
        var model = new Caps();
        var sheet = new Sheet(3, 2);
        using var binding = sheet.Bind(model).Rows("A1:B3", static x => x.Lines, static c => c.Column("B", static x => x.Value));
        using var computation = sheet.ComputeRows("B1:B3", ["A"], static x => x.Get<decimal>("A"));
        var deleted = RefuseAndDeleteRow(sheet, 1);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(deleted.IsAlive);
    }

    [Fact]
    public void AMarkOfTheInputRulesStaysWhenThePropertyTakesTheValue()
    {
        var model = new Capped { Limit = 100m };
        var sheet = new Sheet(1, 1);
        sheet.Bind(model).Cell("A1", static x => x.Value);

        sheet.SetInput(0, 0, 5m, "5", "Rule");

        Assert.Equal((5m, "Rule"), (model.Value, sheet.GetError(0, 0)));
    }

    [Fact]
    public void TheResultsOfTheOtherRowsAreWrittenBackWhenAGetterThrows()
    {
        var order = new Guards();
        var sheet = new Sheet(3, 2);
        sheet.SetValues(0, 0, [[10m], [20m], [30m]]);
        sheet.ComputeRows("B1:B3", ["A"], static x => x.Get<decimal>("A"));
        order.Lines[0].Message = "first";
        order.Lines[1].Message = "second";

        var thrown = Assert.Throws<InvalidOperationException>(() => sheet.Bind(order).Rows("A1:B3", static x => x.Lines, static c => c.Column("B", static x => x.Value)));

        Assert.Equal("first", thrown.Message);
        Assert.Equal([0m, 0m, 30m], order.Lines.Select(static x => x.Stored));
    }

    [Fact]
    public void TheExceptionOfAGetterIsThrownBeforeThatOfAComputeFailedHandler()
    {
        var order = new Guards();
        var sheet = new Sheet(3, 3);
        sheet.Bind(order).Rows("A1:B3", static x => x.Lines, static c => c.Column("B", static x => x.Value));
        sheet.ComputeRows("B1:B3", ["A"], static x => x.Get<decimal>("A"));
        sheet.Compute("C1", ["A1"], static x => x.Get<decimal>("A1") > 0m ? throw new NotSupportedException() : 0m);
        sheet.ComputeFailed += static (_, _) => throw new InvalidOperationException("handler");
        order.Lines[0].Message = "getter";

        var thrown = Assert.Throws<InvalidOperationException>(() => sheet.SetValue(0, 0, 10m));

        Assert.Equal("getter", thrown.Message);
        Assert.True(sheet.IsFailed(0, 2));
    }

    [Fact]
    public void TheFirstExceptionIsThrownWhenAGetterMakesAnotherResultGoBack()
    {
        var order = new Guards();
        var sheet = new Sheet(3, 2);
        var computation = sheet.ComputeRows("B1:B3", ["A"], static x => x.Get<decimal>("A"));
        sheet.Bind(order).Rows("A1:B3", static x => x.Lines, static c => c.Column("B", static x => x.Value));
        order.Lines[0].Message = "first";
        order.Lines[0].Getting = () => computation.WriteLater(sheet.Rows[1]);
        order.Lines[1].Message = "second";

        var thrown = Assert.Throws<InvalidOperationException>(() => computation.WriteLater(sheet.Rows[0]));

        Assert.Equal("first", thrown.Message);
    }

    [Fact]
    public void DisposingInsideAnUpdateFirstFinishesWhatWaits()
    {
        var model = new Results();
        var order = new Order();
        var sheet = new Sheet(4, 2);
        sheet.SetValue(0, 0, 2m);
        sheet.Bind(model).Cell("B1", static x => x.Number);
        sheet.Bind(order).Rows("A3:B3", static x => x.Lines, static c => c.Column("A", static x => x.Quantity).Column("B", static x => x.Amount));
        var number = sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1") * 10);
        var amounts = sheet.ComputeRows("B3:B3", ["A"], static x => x.Get<decimal?>("A") * 10);
        var told = 0;
        sheet.Changed += (_, _) => told++;

        using (sheet.BeginUpdate())
        {
            model.Number = 7m;
            model.TellAll();
            number.Dispose();
            order.Lines.Add(new Line { Quantity = 3m, Amount = 1m });
            amounts.Dispose();
            Assert.Equal(0, told);
        }

        Assert.Equal((20m, 20m), (sheet.GetValue(0, 1), model.Number));
        Assert.Equal((30m, 30m), (sheet.GetValue(2, 1), order.Lines[0].Amount));
        Assert.Equal(1, told);
    }

    [Fact]
    public void AComputationIsDisposedAlsoWhenAnotherOneThrows()
    {
        var model = new Results();
        var sheet = new Sheet(1, 3);
        sheet.Bind(model).Cell("B1", static x => x.Number);
        var number = sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
        string[] names = ["A1"];
        sheet.Compute("C1", ["A1"], x => x.Get<decimal>(names[0]));
        names[0] = "B1";

        using (sheet.BeginUpdate())
        {
            sheet.SetValue(0, 0, 3m);
            model.Number = 7m;
            model.TellAll();
            Assert.Throws<ArgumentException>(number.Dispose);
        }

        names[0] = "A1";
        sheet.SetValue(0, 0, 4m);

        Assert.Equal((3m, 3m), (sheet.GetValue(0, 1), model.Number));
        Assert.Equal(4m, sheet.GetValue(0, 2));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DisposingWhileTheSheetFollowsAChangeRunsNothingInside(bool computing)
    {
        var model = new Results();
        var follower = new Follower();
        var sheet = new Sheet(1, 5);
        sheet.Bind(model).Cell("B1", static x => x.Number);
        sheet.Bind(follower).Cell("A1", static x => x.Value);
        var number = sheet.Compute("B1", ["E1"], static x => x.Get<decimal>("E1"));
        Queue<Action> inside = [];
        List<string> steps = [];
        sheet.Compute("C1", ["A1"], x =>
        {
            steps.Add("C1");
            if (computing && inside.TryDequeue(out var action))
            {
                action();
            }

            return x.Get<decimal>("A1");
        });
        sheet.Compute("D1", ["A1", "E1"], x =>
        {
            steps.Add("D1");
            return x.Get<decimal>("A1") + x.Get<decimal>("E1");
        });
        steps.Clear();
        inside.Enqueue(() =>
        {
            sheet.SetValue(0, 4, 5m);
            model.Number = 7m;
            model.TellAll();
            number.Dispose();
            steps.Add("disposed");
        });
        if (!computing)
        {
            follower.Setting = () =>
            {
                if (inside.TryDequeue(out var action))
                {
                    action();
                }
            };
        }

        sheet.SetValue(0, 0, 1m);

        Assert.Equal(computing ? ["C1", "disposed", "D1"] : ["disposed", "C1", "D1"], steps);
        Assert.Equal(6m, sheet.GetValue(0, 3));
    }

    [Fact]
    public void ADisposedComputationLeavesAnOrdinaryBoundCell()
    {
        var model = new Results();
        var sheet = new Sheet(1, 2);
        sheet.SetValue(0, 0, 2m);
        sheet.Bind(model).Cell("B1", static x => x.Number);
        var computation = sheet.Compute("B1", ["A1"], static x => 10m / x.Get<decimal>("A1"));
        computation.Dispose();

        model.Number = 7m;
        model.TellAll();

        Assert.Equal((7m, 7m), (sheet.GetValue(0, 1), model.Number));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RowsWithoutAnElementKeepTheirComputedValuesAndAddNone(bool boundFirst)
    {
        var order = new Order { Rate = 5m, Lines = [new Line { Quantity = 1m }] };
        var sheet = new Sheet(4, 3);
        sheet.Range("A2:B4").Configure(static c => c.Kind = CellKind.Number);
        if (boundFirst)
        {
            BindOnly(sheet, order);
        }

        sheet.ComputeRows("C2:C4", ["A", "A1"], static x => x.Get<decimal>("A1") + x.Get<decimal>("A"));
        if (!boundFirst)
        {
            BindOnly(sheet, order);
        }

        var first = Enumerable.Range(1, 3).Select(x => sheet.GetValue(x, 2)).ToArray();
        sheet.SetValue(2, 1, null);
        var cleared = order.Lines.Count;
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(2, 0, "3", false));

        Assert.Equal([6m, 5m, 5m], first);
        Assert.Equal((1, 2), (cleared, order.Lines.Count));
        Assert.Equal([8m], order.Lines[1].Written);
        Assert.Equal((8m, 5m), (sheet.GetValue(2, 2), sheet.GetValue(3, 2)));
    }

    [Fact]
    public async Task AValueTypedInAnOpenedComputedCellAddsAnElement()
    {
        var order = new Order { Rate = 5m };
        var sheet = new Sheet(4, 3);
        BindOnly(sheet, order);
        sheet.ComputeRows("C2:C4", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.Range("C2:C4").Configure(static c => (c.Kind, c.ReadOnly) = (CellKind.Number, false));
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));

        await cut.InvokeAsync(() => cut.Instance.CommitAsync(1, 2, "3", false));

        Assert.Equal(3m, Assert.Single(order.Lines).Amount);
        Assert.Equal(3m, sheet.GetValue(1, 2));
    }

    [Fact]
    public void ADeletedRowPutBackShowsTheComputedValue()
    {
        var order = new Order { Rate = 1m, Lines = [new Line { Quantity = 2m, Price = 10m }] };
        var sheet = new Sheet(4, 3);
        using var binding = Bind(sheet, order);
        var line = order.Lines[0];
        var row = sheet.Rows[1];
        sheet.DeleteRows(1, 1);
        line.Amount = 99m;

        sheet.PutRows(1, [row], [.. sheet.Rules], []);

        Assert.Same(line, Assert.Single(order.Lines));
        Assert.Equal((20m, 20m), (sheet.GetValue(1, 2), line.Amount));
    }

    [Fact]
    public void AnElementReplacedBehindASetterIsShown()
    {
        var order = new Order { Rate = 1m, Lines = [new Line { Quantity = 2m, Price = 10m }] };
        var sheet = new Sheet(4, 3);
        using var binding = Bind(sheet, order);
        order.Lines[0].Setting = () => order.Lines[0] = new Line { Quantity = 3m, Price = 5m };

        sheet.SetValue(1, 0, 4m);

        Assert.Equal((3m, 15m), (sheet.GetValue(1, 0), sheet.GetValue(1, 2)));
        Assert.Equal(15m, order.Lines[0].Amount);
    }

    [Fact]
    public void AColumnAddedLaterWritesTheResults()
    {
        var order = new Order { Rate = 1m, Lines = [new Line { Quantity = 2m, Price = 10m }] };
        var sheet = new Sheet(4, 3);
        Compute(sheet);
        SheetRowsBinding<Line>? lines = null;
        using var binding = sheet.Bind(order)
            .Cell("A1", static x => x.Rate)
            .Rows("A2:C4", static x => x.Lines, rows => lines = rows
                .Column("A", static x => x.Quantity)
                .Column("B", static x => x.Price));

        lines!.Column("C", static x => x.Amount);

        Assert.Equal((20m, 20m), (sheet.GetValue(1, 2), order.Lines[0].Amount));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PropertiesThatSetEachOtherStop(bool sameComputation)
    {
        var pair = new Pair();
        var sheet = new Sheet(2, 2);
        sheet.SetValue(0, 0, 1m);
        if (sameComputation)
        {
            sheet.ComputeRows("B1:B2", ["A1"], static x => x.Get<decimal>("A1") + x.Address.Row);
        }
        else
        {
            sheet.Compute("B1", ["A1"], static x => x.Get<decimal>("A1"));
            sheet.Compute("B2", ["A1"], static x => x.Get<decimal>("A1") + 1m);
        }

        sheet.Bind(pair).Cell("B1", static x => x.First).Cell("B2", static x => x.Second);

        Assert.Equal((1m, 2m), (sheet.GetValue(0, 1), sheet.GetValue(1, 1)));
        Assert.InRange(pair.Calls, 2, 8);
    }

    [Fact]
    public void APropertyChangedBehindAnotherWriteIsWrittenBack()
    {
        var pair = new Pair { OneWay = true };
        var sheet = new Sheet(2, 2);
        sheet.SetValue(0, 0, 1m);
        sheet.ComputeRows("B1:B2", ["A1"], static x => x.Get<decimal>("A1") + x.Address.Row);
        sheet.Bind(pair).Cell("B1", static x => x.First).Cell("B2", static x => x.Second);
        var bound = (pair.First, pair.Second);

        pair.Second = 50m;
        var second = (pair.First, pair.Second);
        sheet.SetValue(0, 0, 10m);

        Assert.Equal((1m, 2m), bound);
        Assert.Equal((1m, 2m), second);
        Assert.Equal((10m, 11m), (pair.First, pair.Second));
    }

    [Fact]
    public void APropertyChangedByAComputationThatFollowsIsWrittenBack()
    {
        var results = new Results();
        var follower = new Follower();
        var sheet = new Sheet(2, 3);
        sheet.SetValues(0, 0, [[1m], [2m]]);
        sheet.ComputeRows("B1:B2", ["A"], static x => x.Get<decimal>("A"));
        sheet.Compute("C1", ["B1"], static x => x.Get<decimal>("B1"));
        sheet.Bind(results).Cell("B2", static x => x.Number);
        sheet.Bind(follower).Cell("C1", static x => x.Value);
        follower.Setting = () =>
        {
            results.Number = 99m;
            results.TellAll();
        };

        sheet.SetValue(0, 0, 5m);

        Assert.Equal((5m, 2m, 2m), (follower.Value, results.Number, sheet.GetValue(1, 1)));
    }

    [Fact]
    public void ARowDeletedBeforeItsResultIsWrittenBackIsLeft()
    {
        var order = new Order { Rate = 1m, Lines = [new Line { Quantity = 2m, Price = 10m }, new Line { Quantity = 3m, Price = 10m }] };
        var results = new Results();
        var sheet = new Sheet(5, 3);
        using var binding = Bind(sheet, order);
        sheet.Compute("B5", ["A1"], static x => x.Get<decimal>("A1"));
        sheet.Bind(results).Cell("B5", static x => x.Number);
        var (first, second) = (order.Lines[0], order.Lines[1]);

        using (sheet.BeginUpdate())
        {
            (first.Amount, second.Amount, results.Number) = (99m, 98m, 97m);
            first.Tell(nameof(Line.Amount));
            second.Tell(nameof(Line.Amount));
            results.TellAll();
            sheet.DeleteRows(4, 1);
            sheet.DeleteRows(1, 1);
        }

        Assert.Same(second, Assert.Single(order.Lines));
        Assert.Equal((99m, 30m, 97m), (first.Amount, second.Amount, results.Number));
        Assert.Equal((30m, 30m), (sheet.GetValue(1, 2), sheet.GetValue(0, 2)));
    }

    [Fact]
    public void AGetterThatThrowsWhileAResultIsWrittenReachesTheCaller()
    {
        var sheet = new Sheet(1, 3);
        sheet.Compute("B1", ["A1"], static _ => 1m);
        var calls = 0;
        sheet.Compute("C1", ["A1"], _ => ++calls);

        Assert.Throws<InvalidOperationException>(() => sheet.Bind(new Broken("Broken")).Cell("B1", static x => x.Value));
        sheet.SetValue(0, 0, 1m);

        Assert.Equal(2, calls);
        Assert.Equal((1m, null), (sheet.GetValue(0, 1), sheet.GetError(0, 1)));
    }

    // A1 is the rate and C1 the total; the lines are below them
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RefuseAndDeleteRow(Sheet sheet, int index)
    {
        sheet.SetValue(index, 0, 50m);
        Assert.Equal("Limit", sheet.GetError(index, 1));
        var row = new WeakReference(sheet.Rows[index]);
        sheet.DeleteRows(index, 1);
        return row;
    }

    private static SheetBinding<Order> Bind(Sheet sheet, Order order)
    {
        var binding = BindOnly(sheet, order);
        Compute(sheet);
        return binding;
    }

    private static SheetBinding<Order> BindOnly(Sheet sheet, Order order) =>
        sheet.Bind(order)
            .Cell("A1", static x => x.Rate)
            .Cell("C1", static x => x.Total)
            .Rows("A2:C4", static x => x.Lines, static rows => rows
                .Column("A", static x => x.Quantity)
                .Column("B", static x => x.Price)
                .Column("C", static x => x.Amount));

    private static void Compute(Sheet sheet)
    {
        sheet.ComputeRows("C2:C4", ["A", "B", "A1"], static x => x.Get<decimal?>("A") * x.Get<decimal?>("B") * (x.Get<decimal?>("A1") ?? 1m));
        sheet.Compute("C1", ["C2:C4"], static x => x.Values("C2:C4").OfType<decimal>().Sum());
    }

    private sealed class Order : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public decimal? Rate { get; set; }

        public decimal? Total { get; set; }

        public ObservableCollection<Line> Lines { get; set; } = [];

        public void TellAll() => Tell(null);

        public void Tell(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private sealed class Line : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public List<decimal?> Written { get; } = [];

        public bool Rounds { get; set; }

        public Action? Setting { get; set; }

        public decimal? Quantity
        {
            get;
            set
            {
                field = value;
                Setting?.Invoke();
            }
        }

        public decimal? Price { get; set; }

        public decimal? Amount
        {
            get;
            set
            {
                field = Rounds && (value is { } amount) ? Math.Round(amount) : value;
                Written.Add(value);
            }
        }

        public void Set(decimal quantity, decimal price)
        {
            (Quantity, Price) = (quantity, price);
            Tell(null);
        }

        public void Tell(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private sealed class Taxed : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public decimal Total
        {
            get;
            set
            {
                field = value;
                Tax = value / 10;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tax)));
            }
        }

        public decimal Tax { get; set; }

        public decimal Shown { get; set; }
    }

    private sealed class Crossed : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public bool KeepsExtra { get; set; }

        public decimal Sum { get; set; }

        public decimal Extra { get; set; }

        public decimal Copy
        {
            get;
            set
            {
                field = value;
                Sum = -1m;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Sum)));
                if (!KeepsExtra)
                {
                    Extra = 1m;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Extra)));
                }
            }
        }
    }

    private sealed class Rounded
    {
        public decimal Value
        {
            get;
            set => field = Math.Round(value);
        }
    }

    private sealed class Fixed : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public decimal Value { get; init; }

        public void Tell() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class Broken(string message)
    {
        public decimal Value
        {
            get => throw new InvalidOperationException(message);
            set => throw new NotSupportedException();
        }
    }

    // Checked takes no null
    private sealed class Results : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public decimal Number { get; set; }

        public decimal? Optional { get; set; }

        public decimal? Checked
        {
            get;
            set => field = value ?? throw new InvalidOperationException("Checked");
        }

        public void TellAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private sealed class Lates
    {
        public ObservableCollection<Late> Lines { get; init; } = [];
    }

    private sealed class Late : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public bool IsLate { get; set; }

        public decimal Value
        {
            get;
            set
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
                if (IsLate)
                {
                    throw new InvalidOperationException("Late");
                }
            }
        }
    }

    private sealed class Caps
    {
        public List<Capped> Lines { get; } = [new(), new(), new()];
    }

    private sealed class Capped : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public decimal Limit { get; set; }

        public Action? Setting { get; set; }

        public decimal Value
        {
            get;
            set
            {
                field = value <= Limit ? value : throw new InvalidOperationException("Limit");
                Setting?.Invoke();
            }
        }

        public void Reset(decimal value)
        {
            var setting = Setting;
            Setting = null;
            Value = value;
            Setting = setting;
            TellAll();
        }

        public void TellAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private sealed class Guards
    {
        public List<Guard> Lines { get; } = [new(), new(), new()];
    }

    private sealed class Guard
    {
        public string? Message { get; set; }

        public Action? Getting { get; set; }

        public decimal Stored { get; private set; }

        public decimal Value
        {
            get
            {
                Getting?.Invoke();
                return Message is null ? Stored : throw new InvalidOperationException(Message);
            }
            set => Stored = value;
        }
    }

    private sealed class Follower
    {
        public Action? Setting { get; set; }

        public decimal Value
        {
            get;
            set
            {
                field = value;
                Setting?.Invoke();
            }
        }
    }

    private sealed class Pair : INotifyPropertyChanged
    {
        private decimal first;

        private decimal second;

        public event PropertyChangedEventHandler? PropertyChanged;

        public int Calls { get; private set; }

        public bool OneWay { get; set; }

        public decimal First
        {
            get => first;
            set
            {
                Calls++;
                first = value;
                if (!OneWay)
                {
                    second = value * 10m;
                    Tell(nameof(Second));
                }
            }
        }

        public decimal Second
        {
            get => second;
            set
            {
                Calls++;
                second = value;
                first = value * 10m;
                Tell(nameof(First));
                Tell(nameof(Second));
            }
        }

        private void Tell(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
