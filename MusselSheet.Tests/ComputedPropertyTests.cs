namespace MusselSheet;

using System.Collections.ObjectModel;
using System.ComponentModel;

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
        using var ratio = sheet.Compute("B1", ["A2"], static x => 1m / x.Get<decimal>("A2"));
        var cut = Render<MusselSheetView>(p => p.Add(x => x.Sheet, sheet));
        await cut.InvokeAsync(() => cut.Instance.CommitAsync(1, 1, "30", false));
        var before = cut.Instance.CanUndo;
        order.Lines = [new Line { Price = 5m }];

        await Assert.ThrowsAsync<DivideByZeroException>(() => cut.InvokeAsync(order.TellAll));

        Assert.True(before);
        Assert.False(cut.Instance.CanUndo);
        Assert.Equal(5m, sheet.GetValue(1, 1));
    }

    // A1 is the rate and C1 the total; the lines are below them
    private static SheetBinding<Order> Bind(Sheet sheet, Order order)
    {
        var binding = sheet.Bind(order)
            .Cell("A1", static x => x.Rate)
            .Cell("C1", static x => x.Total)
            .Rows("A2:C4", static x => x.Lines, static rows => rows
                .Column("A", static x => x.Quantity)
                .Column("B", static x => x.Price)
                .Column("C", static x => x.Amount));
        sheet.ComputeRows("C2:C4", ["A", "B", "A1"], static x => x.Get<decimal?>("A") * x.Get<decimal?>("B") * (x.Get<decimal?>("A1") ?? 1m));
        sheet.Compute("C1", ["C2:C4"], static x => x.Values("C2:C4").OfType<decimal>().Sum());
        return binding;
    }

    private sealed class Order : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public decimal? Rate { get; set; }

        public decimal? Total { get; set; }

        public ObservableCollection<Line> Lines { get; set; } = [];

        public void TellAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private sealed class Line : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public List<decimal?> Written { get; } = [];

        public decimal? Quantity { get; set; }

        public decimal? Price { get; set; }

        public decimal? Amount
        {
            get;
            set
            {
                field = value;
                Written.Add(value);
            }
        }

        public void Set(decimal quantity, decimal price)
        {
            (Quantity, Price) = (quantity, price);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }
}
