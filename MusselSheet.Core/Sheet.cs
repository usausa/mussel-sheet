namespace MusselSheet;

using System.Globalization;

using MusselSheet.Internal;

public sealed partial class Sheet
{
    private readonly List<SheetRow> rowList = [];

    private readonly List<SheetColumn> columnList = [];

    private readonly SettingsStore settings = new();

    private int updateDepth;

    private bool pendingReset;

    private MusselSheetOptions? registeredOptions;

    public Sheet(int rows, int columns)
    {
        DefaultRowHeight = 24;
        DefaultColumnWidth = 100;
        Culture = DefaultCulture();
        for (var c = 0; c < columns; c++)
        {
            columnList.Add(new SheetColumn(this, null));
        }

        for (var r = 0; r < rows; r++)
        {
            rowList.Add(new SheetRow(this, columns, null));
        }

        Reindex();
    }

    public event EventHandler<SheetChangedEventArgs>? Changed;

    public int RowCount => rowList.Count;

    public int ColumnCount => columnList.Count;

    public IReadOnlyList<SheetRow> Rows => rowList;

    public IReadOnlyList<SheetColumn> Columns => columnList;

    public int DefaultRowHeight
    {
        get;
        set
        {
            field = value;
            NotifyLayout();
        }
    }

    public int DefaultColumnWidth
    {
        get;
        set
        {
            field = value;
            NotifyLayout();
        }
    }

    public int FrozenRows
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                NotifyLayout();
            }
        }
    }

    public int FrozenColumns
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                NotifyLayout();
            }
        }
    }

    public SheetMoveGroupEndMode MoveGroupEndMode
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                NotifyLayout();
            }
        }
    }

    // Not set, the sheet uses the built-in languages until a view shows it with registered options
    public MusselSheetOptions? Options
    {
        get;
        set
        {
            field = value;
            ClearInputTexts();
            Raise(new SheetChangedEventArgs(SheetChangeKind.Reset));
        }
    }

    public CultureInfo Culture
    {
        get;
        set
        {
            field = ReadingRules.Gregorian(value);
            ClearInputTexts();
            Raise(new SheetChangedEventArgs(SheetChangeKind.Reset));
        }
    }

    public SheetRange Cells => new(this, CellRange.All);

    internal MusselSheetOptions EffectiveOptions => Options ?? registeredOptions ?? MusselSheetOptions.Default;

    internal IReadOnlyList<SettingsRule> Rules => settings.Rules;

    // Not bumped by value changes, which SheetRow.ContentVersion tracks per row
    internal int StructureVersion { get; private set; }

    public Cell this[int row, int column] => new(this, row, column);

    public Cell this[string address]
    {
        get
        {
            var parsed = CellAddress.Parse(address);
            return this[parsed.Row, parsed.Column];
        }
    }

    public SheetRange Range(string range) => new(this, CellRange.Parse(range));

    public SheetRange Range(CellRange range) => new(this, range);

    public void Configure(CellRange range, Action<CellSettings> configure)
    {
        var patch = new CellSettings();
        configure(patch);
        AddRule(range, patch);
    }

    public void Configure(CellRange range, CellSettings patch) => AddRule(range, patch.Clone());

    public ResolvedCellSettings GetSettings(int row, int column) => settings.Resolve(row, column);

    internal CellEdges GetEdges(int row, int column) => settings.ResolveEdges(row, column, column + 1 < ColumnCount, row + 1 < RowCount);

    public IDisposable BeginUpdate()
    {
        updateDepth++;
        return new UpdateScope(this);
    }

    internal void NotifyLayout() => Raise(new SheetChangedEventArgs(SheetChangeKind.Layout));

    internal bool Resize(IEnumerable<SizeChange> changes, bool redo)
    {
        var resized = false;
        foreach (var (line, before, after) in changes)
        {
            var size = redo ? after : before;
            if (Contains(line) && (line.Size != size))
            {
                line.Size = size;
                resized = true;
            }
        }

        if (resized)
        {
            NotifyLayout();
        }

        return resized;
    }

    internal bool Hide(IEnumerable<ISizedLine> lines, bool hidden)
    {
        var changed = false;
        foreach (var line in lines)
        {
            if (Contains(line) && (line.Hidden != hidden))
            {
                line.Hidden = hidden;
                changed = true;
            }
        }

        if (changed)
        {
            NotifyLayout();
        }

        return changed;
    }

    // Not a change of the sheet: a view calls this before it first shows the sheet
    internal void UseRegisteredOptions(MusselSheetOptions? registered) => registeredOptions ??= registered;

    private static CultureInfo DefaultCulture() => CultureInfo.CurrentCulture;

    private void AddRule(CellRange range, CellSettings patch)
    {
        settings.Add(range, patch);
        Raise(new SheetChangedEventArgs(SheetChangeKind.Settings, range));
    }

    private void Raise(SheetChangedEventArgs e)
    {
        if (e.Kind is not (SheetChangeKind.Values or SheetChangeKind.Errors))
        {
            StructureVersion++;
        }

        // Before the bindings, which can change the structure again inside, so the view gets the changes in their order
        if (e.Kind is SheetChangeKind.RowsInserted or SheetChangeKind.RowsDeleted or SheetChangeKind.ColumnsInserted or SheetChangeKind.ColumnsDeleted)
        {
            Restructured?.Invoke(this, e);
        }

        try
        {
            Follow(e);
        }
        finally
        {
            if (updateDepth > 0)
            {
                pendingReset = true;
            }
            else
            {
                Changed?.Invoke(this, e);
            }
        }
    }

    // The computations wait for the bindings, so their results are written to the properties too
    private void Follow(SheetChangedEventArgs e)
    {
        if ((bindings.Count == 0) && (computations.Count == 0))
        {
            return;
        }

        using var held = HoldComputations();
        var cells = CellsFor(e);
        try
        {
            NotifyBindings(e, cells);
        }
        finally
        {
            NotifyComputations(e, cells is null ? e.Range : cells.CurrentRange(this));
        }
    }

    private void EndUpdate()
    {
        updateDepth--;
        RunComputations();
    }

    private void Reindex()
    {
        for (var r = 0; r < rowList.Count; r++)
        {
            rowList[r].Index = r;
        }

        for (var c = 0; c < columnList.Count; c++)
        {
            columnList[c].Index = c;
        }
    }

    private sealed class UpdateScope : IDisposable
    {
        private Sheet? sheet;

        public UpdateScope(Sheet owner)
        {
            sheet = owner;
        }

        public void Dispose()
        {
            sheet?.EndUpdate();
            sheet = null;
        }
    }
}
