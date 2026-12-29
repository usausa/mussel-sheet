namespace MusselSheet;

using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;

using MusselSheet.Internal;

public sealed class SheetComputation : IDisposable
{
    private readonly Sheet sheet;

    private readonly TrackedRows rows;

    private readonly SheetColumn column;

    private readonly HashSet<SheetRow> dirty = [];

    private readonly bool watchesOtherRows;

    private HashSet<SheetRow>? unwritten;

    private HashSet<SheetRow>? written;

    private HashSet<SheetRow>? recovering;

    private object? result;

    private bool ran;

    private bool disposed;

    private bool allMarked;

    private bool allMarkedAgain;

    internal SheetComputation(Sheet sheet, CellRange target, bool perRow, Observation[] observations, Func<CellComputeContext, object?> compute)
    {
        this.sheet = sheet;
        PerRow = perRow;
        Observations = observations;
        Function = compute;
        Target = target;
        watchesOtherRows = observations.Any(static x => !x.IsSameRow);
        rows = target.IsEntireColumns ? TrackedRows.All() : TrackedRows.Of(sheet, target.Top, Math.Min(target.Bottom, sheet.RowCount - 1), perRow);
        column = sheet.Columns[target.Left];
    }

    internal CellRange Target { get; }

    internal Func<CellComputeContext, object?> Function { get; }

    internal bool PerRow { get; }

    internal Observation[] Observations { get; }

    internal bool IsPending => (!ran && (dirty.Count > 0)) || HasUnwritten;

    [MemberNotNullWhen(true, nameof(unwritten))]
    private bool HasUnwritten => unwritten is { Count: > 0 };

    public void Refresh()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        MarkAll();
        sheet.RunComputations();
    }

    internal bool Computes(SheetRow row, SheetColumn target) => ReferenceEquals(target, column) && rows.Contains(sheet, row);

    internal void WriteLater(SheetRow row)
    {
        (unwritten ??= []).Add(row);
        sheet.RunComputations();
    }

    internal bool Reads(CellRange range, CellRange? own)
    {
        var sharesRows = (own is { } current) && (range.Top <= current.Bottom) && (current.Top <= range.Bottom);
        foreach (var observation in Observations)
        {
            if ((sharesRows || !observation.IsSameRow) && observation.Intersects(sheet, range))
            {
                return true;
            }
        }

        return false;
    }

    internal bool Awaits(CellAddress cell) => (cell.Column == column.Index) && (recovering?.Contains(sheet.Rows[cell.Row]) is true);

    internal CellRange? CurrentRange()
    {
        if (!sheet.Contains(column))
        {
            return null;
        }

        return rows.Span(sheet) is { } span ? new CellRange(span.Top, column.Index, span.Bottom, column.Index) : null;
    }

    // Null when the target cells were deleted
    internal string? CurrentTarget()
    {
        if (!sheet.Contains(column))
        {
            return null;
        }

        if (rows.IsAll)
        {
            return CellRange.Columns(column.Index, column.Index).ToString();
        }

        return rows.SpanWithoutGap(sheet) is { } span ? new CellRange(span.Top, column.Index, span.Bottom, column.Index).ToString() : null;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        var failure = HasUnwritten ? sheet.RunWaiting() : null;
        disposed = true;
        sheet.Uncompute(this);
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    // One that has run is marked for the next round, except by the results of the others, which stops computation loops
    internal (CellRange Range, bool ReadOnly)? OnSheetChanged(SheetChangedEventArgs e, CellRange? values, bool isResult)
    {
        if (disposed || (ran && isResult))
        {
            return null;
        }

        if (!ran)
        {
            return Follow(e, values);
        }

        allMarked = allMarkedAgain;
        var joined = Follow(e, values);
        allMarkedAgain = allMarked;
        allMarked = true;
        return joined;
    }

    private (CellRange Range, bool ReadOnly)? Follow(SheetChangedEventArgs e, CellRange? values)
    {
        (CellRange Range, bool ReadOnly)? joined = null;
        switch (e.Kind)
        {
            case SheetChangeKind.Values when values is { } range:
                MarkChanged(range);
                break;
            case SheetChangeKind.RowsInserted:
                foreach (var observation in Observations)
                {
                    observation.OnRowsInserted(sheet, e.Index, e.Count);
                }

                if (rows.OnInserted(sheet, e.Index, e.Count, e.InheritedFrom, dirty, out var neighbor) && sheet.Contains(column))
                {
                    var readOnly = (neighbor is null) || sheet.GetSettings(neighbor.Index, column.Index).ReadOnly;
                    if ((neighbor is null) || (sheet.GetSettings(e.Index, column.Index).ReadOnly != readOnly))
                    {
                        joined = (new CellRange(e.Index, column.Index, e.Index + e.Count - 1, column.Index), readOnly);
                    }
                }

                if (!PerRow || watchesOtherRows)
                {
                    MarkAll();
                }

                break;
            case SheetChangeKind.RowsDeleted:
                foreach (var observation in Observations)
                {
                    observation.OnRowsRemoved(sheet, e.Index);
                }

                rows.OnRemoved(sheet, e.Index);
                if (!PerRow || watchesOtherRows)
                {
                    MarkAll();
                }

                break;
            case SheetChangeKind.ColumnsInserted or SheetChangeKind.ColumnsDeleted:
                MarkAll();
                break;
        }

        return joined;
    }

    internal SheetRow[] TakePending()
    {
        if (ran)
        {
            return [];
        }

        ran = true;
        allMarked = true;
        var targets = dirty.Where(sheet.Contains).OrderBy(static x => x.Index).ToArray();
        dirty.Clear();
        foreach (var row in targets)
        {
            if (sheet.Contains(column) && sheet.IsFailed(row.Index, column.Index))
            {
                (recovering ??= []).Add(row);
            }
        }

        return targets;
    }

    // True when it runs again in the next round
    internal bool EndRun(bool last)
    {
        if (last)
        {
            dirty.Clear();
        }

        allMarked = allMarkedAgain && !last;
        allMarkedAgain = false;
        written = null;
        ran = false;
        return dirty.Count > 0;
    }

    internal void Calculate(SheetRow row)
    {
        if (!sheet.Contains(row) || !sheet.Contains(column))
        {
            return;
        }

        recovering?.Remove(row);
        var (r, c) = (row.Index, column.Index);
        var context = new CellComputeContext(sheet, new CellAddress(r, c), this, PerRow ? row : null);
        var thrown = AppCall.Catch((Computation: this, Context: context), static x => x.Computation.result = x.Computation.Function(x.Context));
        if ((thrown is not null) && ReferenceEquals(thrown, context.Unobserved))
        {
            ExceptionDispatchInfo.Throw(thrown);
        }

        if (context.ReadsFailed || (thrown is not null))
        {
            sheet.SetComputeFailed(row, column, context.ReadsFailed ? null : thrown);
        }
        else
        {
            sheet.SetComputed(row, column, result);
        }
    }

    internal Exception? WriteBack()
    {
        Exception? failure = null;
        while (HasUnwritten)
        {
            written ??= [];
            var targets = unwritten.Where(written.Add).ToArray();
            unwritten.Clear();
            if (Write(targets) is not { } thrown)
            {
                continue;
            }

            failure ??= thrown;
            foreach (var row in targets)
            {
                Write([row]);
            }
        }

        return failure;

        Exception? Write(SheetRow[] targets) => AppCall.Catch((Computation: this, Targets: targets), static x => x.Computation.sheet.WriteComputed(x.Targets, x.Computation.column));
    }

    private void MarkChanged(CellRange range)
    {
        if (allMarked)
        {
            return;
        }

        // A change outside a row's own cells (a range, or a rate in the header) recomputes every row
        if (Observations.Any(x => !x.IsSameRow && x.Intersects(sheet, range)))
        {
            MarkAll();
            return;
        }

        if (!PerRow || !Observations.Any(x => x.IsSameRow && x.Intersects(sheet, range)))
        {
            return;
        }

        var top = Math.Max(range.Top, 0);
        var bottom = Math.Min(range.Bottom, sheet.RowCount - 1);
        for (var r = top; r <= bottom; r++)
        {
            var row = sheet.Rows[r];
            if (rows.Contains(sheet, row))
            {
                dirty.Add(row);
            }
        }
    }

    private void MarkAll()
    {
        if (allMarked)
        {
            return;
        }

        allMarked = true;
        foreach (var row in rows.Current(sheet))
        {
            dirty.Add(row);
        }
    }
}
