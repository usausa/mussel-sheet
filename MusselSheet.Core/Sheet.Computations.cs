namespace MusselSheet;

using System.Runtime.ExceptionServices;

using MusselSheet.Internal;

public sealed partial class Sheet
{
    private readonly List<SheetComputation> computations = [];

    private int heldComputations;

    private bool computationsWaiting;

    public SheetComputation Compute(string target, IReadOnlyList<string> observed, Func<CellComputeContext, object?> compute)
    {
        var cell = Inside(CellRange.Cell(CellAddress.Parse(target)), nameof(target));
        return Register(new SheetComputation(this, cell, false, [.. observed.Select(x => Observation.Of(this, x))], compute));
    }

    public SheetComputation ComputeRows(string range, IReadOnlyList<string> observed, Func<CellComputeContext, object?> compute)
    {
        var target = Inside(CellRange.Parse(range), nameof(range));
        return Register(new SheetComputation(this, target, true, [.. observed.Select(x => CellAddress.TryParseColumn(x, out _) ? Observation.SameRow(this, x) : Observation.Of(this, x))], compute));
    }

    internal IReadOnlyList<SheetComputation> Computations => computations;

    internal bool IsComputing { get; private set; }

    internal void Uncompute(SheetComputation computation) => computations.Remove(computation);

    // The read-only rule is already part of the design, so it is not added again
    internal SheetComputation Restore(CellRange target, bool perRow, IReadOnlyList<Observation> observations, Func<CellComputeContext, object?> compute) =>
        Register(new SheetComputation(this, Inside(target, nameof(target)), perRow, observations, compute), false);

    // Waits inside BeginUpdate, while they are held and while a function runs; the Reset of an update comes after the computed cells
    internal void RunComputations()
    {
        computationsWaiting = (updateDepth > 0) || (heldComputations > 0) || IsComputing;
        if (computationsWaiting)
        {
            return;
        }

        try
        {
            if (RunPending() is { } failure)
            {
                ExceptionDispatchInfo.Throw(failure);
            }
        }
        finally
        {
            if (pendingReset)
            {
                pendingReset = false;
                Changed?.Invoke(this, new SheetChangedEventArgs(SheetChangeKind.Reset));
            }
        }
    }

    internal ComputationHold HoldComputations()
    {
        heldComputations++;
        return new ComputationHold(this);
    }

    // The computations that watch these rows run after the last one; the first exception is returned
    internal Exception? RunRows(SheetComputation computation, SheetRow[] rows)
    {
        Exception? failure = null;
        var next = 0;
        IsComputing = true;
        while (next < rows.Length)
        {
            var thrown = AppCall.Catch(CalculateRest, static x => x());
            failure ??= thrown;
        }

        IsComputing = false;
        var watching = RunPending();
        return failure ?? watching;

        void CalculateRest()
        {
            while (next < rows.Length)
            {
                computation.Calculate(rows[next++]);
            }
        }
    }

    // Each one also runs those that are still pending, so nothing is left after an exception
    private Exception? RunPending()
    {
        foreach (var computation in computations.ToArray())
        {
            if (computation.RunPending() is { } failure)
            {
                return failure;
            }
        }

        return null;
    }

    private CellRange Inside(CellRange target, string name)
    {
        if ((target.Left != target.Right) || (target.Left >= ColumnCount) || (!target.IsEntireColumns && (target.Bottom >= RowCount)))
        {
            throw new ArgumentOutOfRangeException(name, "The range must be one column inside the sheet.");
        }

        return target;
    }

    private SheetComputation Register(SheetComputation computation, bool readOnly = true)
    {
        computations.Add(computation);
        try
        {
            computation.Refresh();
        }
        catch
        {
            computation.Dispose();
            throw;
        }

        if (readOnly)
        {
            Configure(computation.Target, static c => c.ReadOnly = true);
        }

        return computation;
    }

    private void NotifyComputations(SheetChangedEventArgs e, CellRange? values)
    {
        if (computations.Count == 0)
        {
            return;
        }

        List<CellRange>? joined = null;
        foreach (var computation in computations.ToArray())
        {
            if (computation.OnSheetChanged(e, values) is { } range)
            {
                (joined ??= []).Add(range);
            }
        }

        if (joined is not null)
        {
            foreach (var range in joined)
            {
                Configure(range, static c => c.ReadOnly = true);
            }
        }

        RunComputations();
    }

    internal readonly struct ComputationHold(Sheet sheet) : IDisposable
    {
        public void Dispose()
        {
            sheet.heldComputations--;
            if (sheet.computationsWaiting)
            {
                sheet.RunComputations();
            }
        }
    }
}
