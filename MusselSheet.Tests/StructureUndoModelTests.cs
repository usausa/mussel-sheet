namespace MusselSheet;

using MusselSheet.Internal;

public sealed class StructureUndoModelTests : BunitContext
{
    public StructureUndoModelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(2000)]
    [InlineData(3000)]
    public async Task UndoAndRedoAgreeWithTheModelWhenTheAppChangesTheSheetBetween(int first)
    {
        for (var seed = first; seed < first + 60; seed++)
        {
            await Run(seed, false, 1, 40).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(2000)]
    [InlineData(3000)]
    public async Task StepsWithoutEffectDoNotMoveThePlacesOfOtherSteps(int first)
    {
        for (var seed = first; seed < first + 60; seed++)
        {
            await Run(seed, true, 1, 50).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(2000)]
    public async Task TheRowsOfASheetInTwoViewsComeBackInTheirOrder(int first)
    {
        for (var seed = first; seed < first + 60; seed++)
        {
            await Run(seed, false, 2, 40).ConfigureAwait(true);
        }
    }

    private async Task Run(int seed, bool stalls, int viewCount, int count)
    {
        var random = new Dice(seed);
        var model = new Model(random.Next(3, 8), random.Next(3, 6), viewCount);
        for (var r = 0; r < model.Sheet.RowCount; r++)
        {
            for (var c = 0; c < model.Sheet.ColumnCount; c++)
            {
                model.SetValue(r, c, $"{r}-{c}");
                if (!stalls && (random.Next(3) == 0))
                {
                    model.Configure(new CellRange(r, c, r, c), random.Next(1, 100));
                }
            }
        }

        var views = Enumerable.Range(0, viewCount).Select(_ => Render<MusselSheetView>(p => p
            .Add(x => x.Sheet, model.Sheet)
            .Add(x => x.AllowInsertRows, true)
            .Add(x => x.AllowDeleteRows, true)
            .Add(x => x.AllowInsertColumns, true)
            .Add(x => x.AllowDeleteColumns, true))).ToArray();
        var log = new List<string>();
        for (var i = 0; i < count; i++)
        {
            string? operation = null;
            model.View = random.Next(viewCount);
            var cut = views[model.View];
            var replays = stalls && (i > count / 4) && (random.Next(4) != 0);
            await cut.InvokeAsync(async () => operation = await Step(random, model, cut.Instance, stalls, replays).ConfigureAwait(true)).ConfigureAwait(true);
            log.Add($"{model.View}: {operation}");
            if (model.Differs() is { } difference)
            {
                Assert.Fail($"seed {seed}, step {i}: {difference}\n{String.Join('\n', log)}");
            }

            if (!stalls && model.Ineffective)
            {
                return;
            }
        }
    }

    private static async Task<string?> Step(Dice random, Model model, MusselSheetView view, bool stalls, bool replays)
    {
        var axis = random.Next(3) == 0 ? Axis.Column : Axis.Row;
        var size = model.Present(axis).Count;
        var index = random.Next(size);
        var length = Math.Min(random.Next(1, 4), size - index);
        switch (replays ? random.Next(4, 8) : random.Next(stalls ? 9 : 13))
        {
            case 0:
            case 1:
            {
                var below = random.Next(2) == 0;
                if (!model.CanInsert(axis, below ? index + length : index, !stalls))
                {
                    return null;
                }

                var name = axis == Axis.Row ? (below ? "insertRowsBelow" : "insertRowsAbove") : (below ? "insertColumnsRight" : "insertColumnsLeft");
                await Change(view, name, axis, index, length, model.Sheet).ConfigureAwait(true);
                model.UserInsert(axis, below ? index + length : index, length, below ? index + length - 1 : index);
                return $"{name} {index} x{length}";
            }

            case 2:
            case 3:
                if (size - length < 2)
                {
                    return null;
                }

                await Change(view, axis == Axis.Row ? "deleteRows" : "deleteColumns", axis, index, length, model.Sheet).ConfigureAwait(true);
                model.UserDelete(axis, index, length);
                return $"delete {axis} {index} x{length}";
            case 4:
            {
                var at = random.Next(size + 1);
                var inherit = random.Next(2) == 0;
                return model.AppInsert(axis, at, Math.Min(length, 2), inherit, !stalls) ? $"app insert {axis} {at} x{Math.Min(length, 2)} {inherit}" : null;
            }

            case 5:
                return (size - length >= 2) && model.AppDelete(axis, index, length, !stalls) ? $"app delete {axis} {index} x{length}" : null;
            case 6:
            case 7:
            {
                var redo = random.Next(replays ? 4 : 5) < 2;
                var merged = stalls && (random.Next(3) == 0) ? model.MergeAcrossNext(redo) : null;
                await view.UndoFromScriptAsync(redo).ConfigureAwait(true);
                model.Replay(redo);
                if (merged is { } range)
                {
                    model.Unmerge(range);
                }

                return $"{(redo ? "redo" : "undo")} {merged}";
            }

            case 8:
            {
                var (row, column) = (random.Next(model.Sheet.RowCount), random.Next(model.Sheet.ColumnCount));
                if (model.Sheet.IsCovered(row, column))
                {
                    return null;
                }

                var text = $"v{random.Next(1000)}";
                if (random.Next(2) == 0)
                {
                    model.SetValue(row, column, text);
                    return $"app value {row},{column} {text}";
                }

                var before = model.ValueAt(row, column);
                await view.CommitAsync(row, column, text, true).ConfigureAwait(true);
                model.UserEdit(row, column, before, text);
                return $"edit {row},{column} {text}";
            }

            case 9:
            case 10:
            {
                var range = RandomRange(random, model.Sheet);
                var limit = random.Next(1, 100);
                model.Configure(range, limit);
                return $"configure {range} {limit}";
            }

            case 11:
            {
                var range = RandomRange(random, model.Sheet);
                return model.TryMerge(range) ? $"merge {range}" : null;
            }

            default:
            {
                var range = RandomRange(random, model.Sheet);
                model.Unmerge(range);
                return $"unmerge {range}";
            }
        }
    }

    private static CellRange RandomRange(Dice random, Sheet sheet)
    {
        var (top, left) = (random.Next(sheet.RowCount), random.Next(sheet.ColumnCount));
        return new CellRange(top, left, Math.Min(top + random.Next(3), sheet.RowCount - 1), Math.Min(left + random.Next(3), sheet.ColumnCount - 1));
    }

    private static Task<int[]?> Change(MusselSheetView view, string action, Axis axis, int index, int length, Sheet sheet) => axis == Axis.Row
        ? view.ChangeStructureAsync(action, index, 0, index + length - 1, sheet.ColumnCount - 1, index, 0)
        : view.ChangeStructureAsync(action, 0, index, sheet.RowCount - 1, index + length - 1, 0, index);

    private sealed class Dice(int seed)
    {
        private uint state = ((uint)seed * 2654435761u) + 12345u;

        public int Next(int below) => Next(0, below);

        public int Next(int from, int below)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return from + (int)(state % (uint)(below - from));
        }
    }

    private sealed class Line(ISizedLine source)
    {
        public ISizedLine Source { get; } = source;

        public bool In { get; set; } = true;
    }

    private sealed class Area(IEnumerable<Line> rows, IEnumerable<Line> columns)
    {
        public HashSet<Line> Rows { get; } = [.. rows];

        public HashSet<Line> Columns { get; } = [.. columns];

        public HashSet<Line> Of(Axis axis) => axis == Axis.Row ? Rows : Columns;
    }

    private abstract class ModelStep;

    private sealed class LineStep(Axis axis, bool inserted, Line[] lines) : ModelStep
    {
        public Axis Axis { get; } = axis;

        public bool Inserted { get; } = inserted;

        public Line[] Lines { get; } = lines;

        public List<Part> Parts { get; set; } = [new Part(lines, inserted)];
    }

    private sealed class Part(Line[] lines, bool present)
    {
        public Line[] Lines { get; } = lines;

        public bool Present { get; set; } = present;
    }

    private sealed class ValueStep(Line row, Line column, string? before, string? after) : ModelStep
    {
        public Line Row { get; } = row;

        public Line Column { get; } = column;

        public string? Before { get; } = before;

        public string? After { get; } = after;
    }

    private sealed class Model
    {
        private readonly List<Line> rows;

        private readonly List<Line> columns;

        private readonly Dictionary<(Line Row, Line Column), string?> values = [];

        private readonly Dictionary<(Line Row, Line Column), int?> limits = [];

        private readonly List<Area> areas = [];

        private readonly List<Area> former = [];

        private readonly Stack<ModelStep>[] undoStacks;

        private readonly Stack<ModelStep>[] redoStacks;

        private bool checksLimits = true;

        public Model(int rowCount, int columnCount, int viewCount)
        {
            undoStacks = [.. Enumerable.Range(0, viewCount).Select(static _ => new Stack<ModelStep>())];
            redoStacks = [.. Enumerable.Range(0, viewCount).Select(static _ => new Stack<ModelStep>())];
            Sheet = new Sheet(rowCount, columnCount);
            rows = [.. Sheet.Rows.Select(static x => new Line(x))];
            columns = [.. Sheet.Columns.Select(static x => new Line(x))];
        }

        public Sheet Sheet { get; }

        public int View { get; set; }

        private Stack<ModelStep> Undo => undoStacks[View];

        private Stack<ModelStep> Redo => redoStacks[View];

        private IEnumerable<ModelStep> Steps => undoStacks.Concat(redoStacks).SelectMany(static x => x);

        public bool Ineffective { get; private set; }

        public List<Line> Present(Axis axis) => All(axis).Where(static x => x.In).ToList();

        public string? ValueAt(int row, int column) => values.GetValueOrDefault(At(row, column));

        public void SetValue(int row, int column, string? value)
        {
            Sheet.SetValue(row, column, value);
            values[At(row, column)] = value;
        }

        public void UserEdit(int row, int column, string? before, string after)
        {
            var (r, c) = At(row, column);
            if (before == after)
            {
                return;
            }

            values[(r, c)] = after;
            Record(new ValueStep(r, c, before, after));
        }

        public void Configure(CellRange range, int limit)
        {
            Sheet.Range(range).Configure(x => x.MaxLength = limit);
            foreach (var key in CellsIn(range))
            {
                limits[key] = limit;
            }
        }

        public bool TryMerge(CellRange range)
        {
            if (((range.Top == range.Bottom) && (range.Left == range.Right)) || Sheet.MergeAreas.Any(x => x.Intersects(range) && !Encloses(range, x)))
            {
                return false;
            }

            Sheet.Merge(range);
            var enclosed = areas.Where(x => (RangeOf(x) is { } current) && Encloses(range, current)).ToArray();
            var same = enclosed.Concat(former).FirstOrDefault(x => RangeOf(x) == range);
            foreach (var area in enclosed)
            {
                areas.Remove(area);
                former.Add(area);
            }

            areas.Add(same ?? new Area(Present(Axis.Row).GetRange(range.Top, range.Bottom - range.Top + 1), Present(Axis.Column).GetRange(range.Left, range.Right - range.Left + 1)));
            foreach (var key in CellsIn(range).Skip(1))
            {
                values[key] = null;
            }

            return true;
        }

        public void Unmerge(CellRange range)
        {
            Sheet.Unmerge(range);
            foreach (var area in areas.Where(x => (RangeOf(x) is { } current) && current.Intersects(range)).ToArray())
            {
                areas.Remove(area);
                former.Add(area);
            }
        }

        public CellRange? MergeAcrossNext(bool redoing)
        {
            if (!(redoing ? Redo : Undo).TryPeek(out var next) || (next is not LineStep step) || step.Parts.Exists(static x => x.Present))
            {
                return null;
            }

            var all = All(step.Axis);
            var place = all.Take(all.IndexOf(step.Lines[0])).Count(static x => x.In);
            if ((place == 0) || (place == Present(step.Axis).Count))
            {
                return null;
            }

            var range = step.Axis == Axis.Row ? new CellRange(place - 1, 0, place, 0) : new CellRange(0, place - 1, 0, place);
            return TryMerge(range) ? range : null;
        }

        public void UserInsert(Axis axis, int index, int count, int source)
        {
            var from = Present(axis)[source];
            if (Steps.Except(Undo).OfType<LineStep>().Any(x => (x.Axis == axis) && x.Lines.Contains(from)))
            {
                checksLimits = false;
            }

            var lines = Insert(axis, index, count, from);
            Record(new LineStep(axis, true, lines));
        }

        public void UserDelete(Axis axis, int index, int count)
        {
            var lines = Present(axis).GetRange(index, count).ToArray();
            foreach (var line in lines)
            {
                line.In = false;
            }

            Record(new LineStep(axis, false, lines));
        }

        public bool CanInsert(Axis axis, int index, bool careful) =>
            !careful || !areas.Exists(x => IsBetween(axis, x, index, static _ => true) && !IsBetween(axis, x, index, static line => line.In));

        public bool AppInsert(Axis axis, int index, int count, bool inherit, bool careful)
        {
            var present = Present(axis);
            var source = index > 0 ? present[index - 1] : present[0];
            if (!CanInsert(axis, index, careful))
            {
                return false;
            }

            if (inherit && Steps.OfType<LineStep>().Any(x => (x.Axis == axis) && x.Lines.Contains(source)))
            {
                checksLimits = false;
            }

            if (axis == Axis.Row)
            {
                Sheet.InsertRows(index, count, inherit);
            }
            else
            {
                Sheet.InsertColumns(index, count, inherit);
            }

            Insert(axis, index, count, inherit ? source : null);
            return true;
        }

        public bool AppDelete(Axis axis, int index, int count, bool careful)
        {
            var lines = Present(axis).GetRange(index, count);
            var left = All(axis).Except(lines).ToList();
            var gap = left.FindLastIndex(x => All(axis).IndexOf(x) < All(axis).IndexOf(lines[0]));
            if ((gap >= 0) && (gap + 1 < left.Count) && IsOfStep(axis, left[gap]) && IsOfStep(axis, left[gap + 1]))
            {
                return false;
            }

            if (careful && Steps.OfType<LineStep>().SelectMany(static x => x.Parts).Any(x => x.Present && x.Lines.Intersect(lines).Any()) && (index % 3 != 0))
            {
                return false;
            }

            if (axis == Axis.Row)
            {
                Sheet.DeleteRows(index, count);
            }
            else
            {
                Sheet.DeleteColumns(index, count);
            }

            All(axis).RemoveAll(lines.Contains);
            areas.ForEach(x => x.Of(axis).ExceptWith(lines));
            areas.RemoveAll(static x => x.Rows.Count * x.Columns.Count <= 1);
            foreach (var line in lines)
            {
                line.In = false;
            }

            return true;
        }

        public void Replay(bool redoing)
        {
            var (from, to) = redoing ? (Redo, Undo) : (Undo, Redo);
            if (!from.TryPop(out var step))
            {
                return;
            }

            to.Push(step);
            if (step is ValueStep edit)
            {
                if (edit.Row.In && edit.Column.In && !Sheet.IsCovered(edit.Row.Source.Index, edit.Column.Source.Index))
                {
                    values[(edit.Row, edit.Column)] = redoing ? edit.After : edit.Before;
                }

                return;
            }

            var lines = (LineStep)step;
            var put = lines.Inserted == redoing;
            if (!put)
            {
                lines.Parts = [.. lines.Parts.SelectMany(x => Divided(lines.Axis, x))];
            }

            foreach (var part in put ? lines.Parts : Enumerable.Reverse(lines.Parts))
            {
                Replay(lines.Axis, part, put);
            }
        }

        private void Replay(Axis axis, Part part, bool put)
        {
            if ((part.Present == put) || !(put ? CanPut(axis, part) : CanTake(axis, part)))
            {
                Ineffective = true;
                return;
            }

            part.Present = put;
            foreach (var line in part.Lines)
            {
                line.In = put;
            }

            if (put)
            {
                var ranges = areas.Select(RangeOf).ToArray();
                for (var i = areas.Count - 1; i >= 0; i--)
                {
                    if ((ranges[i] is { } range) && ranges.Skip(i + 1).Any(x => x?.Intersects(range) ?? false))
                    {
                        areas.RemoveAt(i);
                    }
                }
            }
        }

        public string? Differs()
        {
            var (presentRows, presentColumns) = (Present(Axis.Row), Present(Axis.Column));
            if (!presentRows.Select(static x => x.Source).SequenceEqual(Sheet.Rows))
            {
                return $"rows: [{String.Join(' ', presentRows.Select(static x => x.Source.Index))}] of {Sheet.RowCount}";
            }

            if (!presentColumns.Select(static x => x.Source).SequenceEqual(Sheet.Columns))
            {
                return $"columns: [{String.Join(' ', presentColumns.Select(static x => x.Source.Index))}] of {Sheet.ColumnCount}";
            }

            if (Ineffective || (undoStacks.Length > 1))
            {
                return null;
            }

            var expected = areas.Select(RangeOf).OfType<CellRange>().OrderBy(static x => x.Top).ThenBy(static x => x.Left).ToArray();
            var actual = Sheet.MergeAreas.OrderBy(static x => x.Top).ThenBy(static x => x.Left).ToArray();
            if (!expected.SequenceEqual(actual))
            {
                return $"merges: expected {String.Join(' ', expected)} actual {String.Join(' ', actual)}";
            }

            for (var r = 0; r < presentRows.Count; r++)
            {
                for (var c = 0; c < presentColumns.Count; c++)
                {
                    if (Sheet.IsCovered(r, c))
                    {
                        continue;
                    }

                    var key = (presentRows[r], presentColumns[c]);
                    if (!Equals(Sheet.GetValue(r, c), values.GetValueOrDefault(key)))
                    {
                        return $"value {r},{c}: expected {values.GetValueOrDefault(key)} actual {Sheet.GetValue(r, c)}";
                    }

                    if (checksLimits && (Sheet.GetSettings(r, c).MaxLength != limits.GetValueOrDefault(key)))
                    {
                        return $"settings {r},{c}: expected {limits.GetValueOrDefault(key)} actual {Sheet.GetSettings(r, c).MaxLength}";
                    }
                }
            }

            return null;
        }

        private bool IsOfStep(Axis axis, Line line) => Steps.OfType<LineStep>().Any(x => (x.Axis == axis) && x.Lines.Contains(line));

        private List<Line> All(Axis axis) => axis == Axis.Row ? rows : columns;

        private void Record(ModelStep step)
        {
            Undo.Push(step);
            Redo.Clear();
        }

        private IEnumerable<Part> Divided(Axis axis, Part part)
        {
            var present = Present(axis);
            if (!part.Present || !Array.TrueForAll(part.Lines, present.Contains) || (present.Count == part.Lines.Length))
            {
                return [part];
            }

            return part.Lines
                .Select((x, i) => (Line: x, Place: present.IndexOf(x) - i))
                .GroupBy(static x => x.Place, static x => x.Line)
                .Select(static x => new Part([.. x], true));
        }

        private bool CanTake(Axis axis, Part part) =>
            Array.TrueForAll(part.Lines, static x => x.In) && (Present(axis).Count > part.Lines.Length);

        private bool CanPut(Axis axis, Part part)
        {
            var all = All(axis);
            var place = all.Take(all.IndexOf(part.Lines[0])).Count(static x => x.In);
            return !areas.Exists(x => (RangeOf(x) is not null) && !x.Of(axis).Contains(part.Lines[0]) && IsBetween(axis, x, place, static line => line.In));
        }

        private bool IsBetween(Axis axis, Area area, int index, Func<Line, bool> counts)
        {
            var all = All(axis);
            var present = Present(axis);
            var at = index < present.Count ? all.IndexOf(present[index]) : all.Count;
            var positions = area.Of(axis).Where(counts).Select(x => all.IndexOf(x)).ToArray();
            return positions.Any(x => x < at) && positions.Any(x => x >= at);
        }

        private Line[] Insert(Axis axis, int index, int count, Line? source)
        {
            var all = All(axis);
            var present = Present(axis);
            var grown = areas.Where(x => (RangeOf(x) is not null) && IsBetween(axis, x, index, static line => line.In)).ToArray();
            var at = index < present.Count ? all.IndexOf(present[index]) : all.Count;
            ISizedLine[] added = axis == Axis.Row ? [.. Sheet.Rows.Skip(index).Take(count)] : [.. Sheet.Columns.Skip(index).Take(count)];
            Line[] lines = [.. added.Select(static x => new Line(x))];
            all.InsertRange(at, lines);
            foreach (var line in lines)
            {
                foreach (var area in grown)
                {
                    area.Of(axis).Add(line);
                }

                if (source is null)
                {
                    continue;
                }

                foreach (var across in axis == Axis.Row ? columns : rows)
                {
                    var (key, from) = axis == Axis.Row ? ((line, across), (source, across)) : ((across, line), (across, source));
                    limits[key] = limits.GetValueOrDefault(from);
                }
            }

            return lines;
        }

        private CellRange? RangeOf(Area area)
        {
            var vertical = Indexes(Axis.Row, area);
            var horizontal = Indexes(Axis.Column, area);
            return vertical.Length * horizontal.Length <= 1 ? null : new CellRange(vertical.Min(), horizontal.Min(), vertical.Max(), horizontal.Max());
        }

        private int[] Indexes(Axis axis, Area area)
        {
            var present = Present(axis);
            return [.. area.Of(axis).Where(static x => x.In).Select(x => present.IndexOf(x))];
        }

        private (Line Row, Line Column) At(int row, int column) => (Present(Axis.Row)[row], Present(Axis.Column)[column]);

        private IEnumerable<(Line Row, Line Column)> CellsIn(CellRange range)
        {
            var (presentRows, presentColumns) = (Present(Axis.Row), Present(Axis.Column));
            for (var r = range.Top; r <= range.Bottom; r++)
            {
                for (var c = range.Left; c <= range.Right; c++)
                {
                    yield return (presentRows[r], presentColumns[c]);
                }
            }
        }

        private static bool Encloses(CellRange outer, CellRange inner) =>
            (inner.Top >= outer.Top) && (inner.Bottom <= outer.Bottom) && (inner.Left >= outer.Left) && (inner.Right <= outer.Right);
    }
}
