namespace MusselSheet;

using System.Runtime.ExceptionServices;

using MusselSheet.Internal;

public sealed partial class Sheet
{
    private const int MaxComputationRounds = 10;

    private readonly List<SheetComputation> computations = [];

    private List<SheetComputation> computationOrder = [];

    private int computationOrderVersion = -1;

    private int heldComputations;

    private bool computationsWaiting;

    private SheetComputation? running;

    private readonly Dictionary<(SheetRow Row, SheetColumn Column), Exception> computeFailures = [];

    private readonly Queue<(SheetRow Row, SheetColumn Column, Exception Exception)> computeFailureOrder = [];

    public event EventHandler<SheetComputeFailedEventArgs>? ComputeFailed;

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

    internal void Uncompute(SheetComputation computation)
    {
        computations.Remove(computation);
        computationOrder.Remove(computation);
    }

    internal SheetComputation? FindComputation(int row, int column)
    {
        foreach (var computation in computations)
        {
            if (computation.Computes(rowList[row], columnList[column]))
            {
                return computation;
            }
        }

        return null;
    }

    internal void SetComputed(SheetRow row, SheetColumn column, object? value)
    {
        if (IsFailed(row.Index, column.Index) || !Equals(GetValue(row.Index, column.Index), value))
        {
            SetValue(row.Index, column.Index, value);
        }
    }

    internal void SetComputeFailed(SheetRow row, SheetColumn column, Exception? exception)
    {
        if ((exception is not null) && (ComputeFailed is not null))
        {
            computeFailures[(row, column)] = exception;
            computeFailureOrder.Enqueue((row, column, exception));
        }
        else
        {
            computeFailures.Remove((row, column));
        }

        if (IsFailed(row.Index, column.Index))
        {
            SetError(row.Index, column.Index, null);
            return;
        }

        Store(row.Index, column.Index, null, null, null, true);
        Raise(new SheetChangedEventArgs(SheetChangeKind.Values, CellRange.Cell(row.Index, column.Index)));
    }

    // The read-only rule is already part of the design, so it is not added again
    internal SheetComputation Restore(CellRange target, bool perRow, Observation[] observations, Func<CellComputeContext, object?> compute) =>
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
            var failure = RunPending();
            var telling = RaiseComputeFailures();
            failure ??= telling;
            if (failure is not null)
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

    internal Exception? RunWaiting() => (heldComputations > 0) || IsComputing ? null : RunPending();

    internal ComputationHold HoldComputations()
    {
        heldComputations++;
        return new ComputationHold(this);
    }

    private Exception? RaiseComputeFailures()
    {
        Exception? thrown = null;
        while (computeFailureOrder.TryDequeue(out var failure))
        {
            var (row, column, exception) = failure;
            if (!computeFailures.TryGetValue((row, column), out var latest) || !ReferenceEquals(latest, exception))
            {
                continue;
            }

            computeFailures.Remove((row, column));
            if (Contains(row) && Contains(column) && IsFailed(row.Index, column.Index))
            {
                var telling = AppCall.Catch((Sheet: this, Args: new SheetComputeFailedEventArgs(new CellAddress(row.Index, column.Index), exception)), static x => x.Sheet.ComputeFailed?.Invoke(x.Sheet, x.Args));
                thrown ??= telling;
            }
        }

        return thrown;
    }

    // Runs every pending computation after those it reads; a result that cannot be taken marks its cell, and the first other exception is returned
    private Exception? RunPending()
    {
        Exception? failure = null;
        IsComputing = true;
        for (var round = 1; round <= MaxComputationRounds; round++)
        {
            while (NextPending() is { } computation)
            {
                running = computation;
                var thrown = Run(computation);
                failure ??= thrown;
            }

            var again = false;
            foreach (var computation in computations)
            {
                again |= computation.EndRun(round == MaxComputationRounds);
            }

            if (!again)
            {
                break;
            }
        }

        running = null;
        IsComputing = false;
        return failure;
    }

    private SheetComputation? NextPending()
    {
        var first = computations.Find(static x => x.IsPending);
        if ((first is null) || ReferenceEquals(first, computations.FindLast(static x => x.IsPending)))
        {
            return first;
        }

        if (computationOrderVersion != StructureVersion)
        {
            computationOrder = ComputationOrder.Sort(computations);
            computationOrderVersion = StructureVersion;
        }

        return computationOrder.Find(static x => x.IsPending);
    }

    private static Exception? Run(SheetComputation computation)
    {
        Exception? failure = null;
        var rows = computation.TakePending();
        var next = 0;
        while (next < rows.Length)
        {
            var thrown = AppCall.Catch(CalculateRest, static x => x());
            failure ??= thrown;
        }

        var writing = computation.WriteBack();
        return failure ?? writing;

        void CalculateRest()
        {
            while (next < rows.Length)
            {
                computation.Calculate(rows[next++]);
            }
        }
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
        computationOrderVersion = -1;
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

        var isResult = IsResult(values);
        List<(CellRange Range, bool ReadOnly)>? joined = null;
        foreach (var computation in computations.ToArray())
        {
            if (computation.OnSheetChanged(e, values, isResult) is { } rows)
            {
                (joined ??= []).Add(rows);
            }
        }

        if (joined is not null)
        {
            foreach (var (range, readOnly) in joined)
            {
                Configure(range, readOnly ? static c => c.ReadOnly = true : static c => c.ReadOnly = false);
            }
        }

        RunComputations();
    }

    private bool IsResult(CellRange? values) =>
        (running is not null) && (values is { } cell) && (cell.Top == cell.Bottom) && (cell.Left == cell.Right) && running.Computes(rowList[cell.Top], columnList[cell.Left]);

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
