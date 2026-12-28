namespace MusselSheet;

using MusselSheet.Internal;

public sealed class CellComputeContext
{
    private readonly SheetComputation computation;

    private readonly SheetRow? row;

    public Sheet Sheet { get; }

    public CellAddress Address { get; }

    internal bool ReadsFailed { get; private set; }

    internal Exception? Unobserved { get; private set; }

    internal CellComputeContext(Sheet sheet, CellAddress address, SheetComputation computation, SheetRow? row)
    {
        Sheet = sheet;
        Address = address;
        this.computation = computation;
        this.row = row;
    }

    public T? Get<T>(string observed)
    {
        foreach (var cell in Find(observed).Cells(Sheet, row))
        {
            return CellText.TryConvert<T>(Read(cell), out var value) ? value : default;
        }

        return default;
    }

    public IReadOnlyList<object?> Values(string observed)
    {
        var values = new List<object?>();
        foreach (var cell in Find(observed).Cells(Sheet, row))
        {
            values.Add(Read(cell));
        }

        return values;
    }

    private Observation Find(string observed)
    {
        foreach (var observation in computation.Observations)
        {
            if (String.Equals(observation.Name, observed, StringComparison.OrdinalIgnoreCase))
            {
                return observation;
            }
        }

        var exception = new ArgumentException($"'{observed}' is not one of the observed cells.", nameof(observed));
        Unobserved = exception;
        throw exception;
    }

    private object? Read(CellAddress cell)
    {
        ReadsFailed |= (cell != Address) && Sheet.IsFailed(cell.Row, cell.Column) && !computation.Awaits(cell);
        return Sheet.GetValue(cell.Row, cell.Column);
    }
}
