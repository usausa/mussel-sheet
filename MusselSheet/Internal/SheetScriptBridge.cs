namespace MusselSheet.Internal;

using System.Text.Json;

using Microsoft.JSInterop;

// The only object the script can call, so that these entry points stay out of the public API of the view
internal sealed class SheetScriptBridge(MusselSheetView view)
{
    [JSInvokable]
    public void OnViewportChanged(int top, int height, int left, int width)
    {
        if (!view.IsDisposed)
        {
            view.OnViewportChanged(top, height, left, width);
        }
    }

    [JSInvokable]
    public Task OnMenuItemAsync(string name, int top, int left, int bottom, int right, int row, int column, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right, ref row, ref column), () => view.OnMenuItemAsync(name, top, left, bottom, right, row, column));

    [JSInvokable]
    public Task<JsonElement> CommitAsync(int row, int column, string? text, bool optimistic, bool advance, string? item, IJSStreamReference? data, int version) =>
        RunCurrentAsync(version, data, x => ScriptShift.Follow(x, ref row, ref column), Rejected, async () =>
        {
            var value = text ?? await MusselSheetView.ReadTextAsync(data).ConfigureAwait(true);
            return SheetScriptJson.ToElement(value is null ? view.RefuseLargeText(row, column, optimistic) : await view.CommitAsync(row, column, value, optimistic, advance, item).ConfigureAwait(true));
        });

    [JSInvokable]
    public Task<JsonElement> ClearAsync(int row, int column, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref row, ref column), Rejected, async () => SheetScriptJson.ToElement(await view.ClearAsync(row, column).ConfigureAwait(true)));

    [JSInvokable]
    public Task<JsonElement> PasteAsync(int row, int column, string? text, bool optimistic, IJSStreamReference? data, int version) =>
        RunCurrentAsync(version, data, x => ScriptShift.Follow(x, ref row, ref column), Rejected, async () =>
        {
            var value = text ?? await MusselSheetView.ReadTextAsync(data).ConfigureAwait(true);
            return SheetScriptJson.ToElement(value is null ? view.RefuseLargeText(row, column, optimistic) : await view.PasteAsync(row, column, value, optimistic).ConfigureAwait(true));
        });

    [JSInvokable]
    public Task<JsonElement> CutAsync(int row, int column, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref row, ref column), Rejected, async () => SheetScriptJson.ToElement(await view.CutAsync(row, column).ConfigureAwait(true)));

    [JSInvokable]
    public Task<JsonElement> PasteRangeAsync(int top, int left, int bottom, int right, IJSStreamReference data, int version) =>
        RunCurrentAsync(version, data, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right), static () => SheetScriptJson.Null, async () => SheetScriptJson.ToElement(await view.PasteRangeAsync(top, left, bottom, right, data).ConfigureAwait(true)));

    [JSInvokable]
    public Task<JsonElement> PasteRowsAsync(int top, int left, int bottom, int right, bool below, IJSStreamReference data, int version) =>
        RunCurrentAsync(version, data, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right), static () => SheetScriptJson.Null, async () => SheetScriptJson.ToElement(await view.PasteRowsAsync(top, left, bottom, right, below, data).ConfigureAwait(true)));

    [JSInvokable]
    public Task ClearRangeAsync(int top, int left, int bottom, int right, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right), () => view.ClearRangeAsync(top, left, bottom, right));

    [JSInvokable]
    public Task CutRangeAsync(int top, int left, int bottom, int right, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right), () => view.CutRangeAsync(top, left, bottom, right));

    [JSInvokable]
    public Task<JsonElement> GetRangeTextAsync(int top, int left, int bottom, int right, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right), Canceled<JsonElement>, () => Task.FromResult(SheetScriptJson.ToElement(view.GetRangeText(top, left, bottom, right))));

    [JSInvokable]
    public Task<JsonElement> FillAsync(int top, int left, int bottom, int right, string? text, int row, int column, string? item, IJSStreamReference? data, int version) =>
        RunCurrentAsync(version, data, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right, ref row, ref column), static () => SheetScriptJson.Null, async () =>
        {
            var value = text ?? await MusselSheetView.ReadTextAsync(data).ConfigureAwait(true);
            return SheetScriptJson.ToElement(value is null ? view.RefuseLargeText(top, left, bottom, right) : await view.FillAsync(top, left, bottom, right, value, row, column, item).ConfigureAwait(true));
        });

    [JSInvokable]
    public Task<JsonElement> FillDownAsync(int top, int left, int bottom, int right, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right), static () => SheetScriptJson.Null, async () => SheetScriptJson.ToElement(await view.FillDownAsync(top, left, bottom, right).ConfigureAwait(true)));

    [JSInvokable]
    public Task<JsonElement> FillRightAsync(int top, int left, int bottom, int right, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right), static () => SheetScriptJson.Null, async () => SheetScriptJson.ToElement(await view.FillRightAsync(top, left, bottom, right).ConfigureAwait(true)));

    [JSInvokable]
    public Task<JsonElement> AutoFillAsync(int top, int left, int bottom, int right, int toTop, int toLeft, int toBottom, int toRight, bool toggle, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right) && ScriptShift.Follow(x, ref toTop, ref toLeft, ref toBottom, ref toRight), static () => SheetScriptJson.Null, async () => SheetScriptJson.ToElement(await view.AutoFillAsync(top, left, bottom, right, toTop, toLeft, toBottom, toRight, toggle).ConfigureAwait(true)));

    [JSInvokable]
    public Task<JsonElement> AutoFillDownAsync(int top, int left, int bottom, int right, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right), static () => SheetScriptJson.Null, async () => SheetScriptJson.ToElement(await view.AutoFillDownAsync(top, left, bottom, right).ConfigureAwait(true)));

    [JSInvokable]
    public Task<int[]?> FindEdgeAsync(int row, int column, string direction, int version) =>
        RunCurrentAsync(version, x => (direction == "end") || ScriptShift.Follow(x, ref row, ref column), static () => null, () => Task.FromResult<int[]?>(view.FindEdge(row, column, direction)));

    [JSInvokable]
    public Task<bool> AddRowFromScriptAsync(int row, int column, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref row, ref column), static () => false, () => view.AddRowFromScriptAsync(row, column));

    [JSInvokable]
    public Task<int[]?> ChangeStructureAsync(string action, int top, int left, int bottom, int right, int row, int column, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref top, ref left, ref bottom, ref right, ref row, ref column), static () => null, () => view.ChangeStructureAsync(action, top, left, bottom, right, row, column));

    [JSInvokable]
    public Task ResizeAsync(string axis, int first, int last, int index, int size, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, axis, ref first, ref last, ref index), () => view.ResizeAsync(AxisOf(axis), first, last, index, size));

    [JSInvokable]
    public Task FitAsync(string axis, int first, int last, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, axis, ref first, ref last), () => view.FitAsync(AxisOf(axis), first, last));

    [JSInvokable]
    public Task HideAsync(string axis, int first, int last, bool hidden, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, axis, ref first, ref last), () => view.HideAsync(AxisOf(axis), first, last, hidden));

    [JSInvokable]
    public Task<JsonElement> ToggleAsync(int row, int column, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref row, ref column), Rejected, async () => SheetScriptJson.ToElement(await view.ToggleAsync(row, column).ConfigureAwait(true)));

    [JSInvokable]
    public Task<int[]?> UndoFromScriptAsync(bool redo, int version) =>
        RunCurrentAsync(version, static _ => true, static () => null, () => view.UndoFromScriptAsync(redo));

    [JSInvokable]
    public Task OnActiveCellChangedAsync(int row, int column, int top, int left, int bottom, int right, int version) =>
        view.IsDisposed || (view.ShiftLog.Since(version) is not { } shifts) || !ScriptShift.Follow(shifts, ref top, ref left, ref bottom, ref right, ref row, ref column)
            ? Task.CompletedTask
            : view.ReportAsync(view.OnActiveCellChangedAsync(row, column, top, left, bottom, right));

    [JSInvokable]
    public Task<string> GetEditTextAsync(int row, int column, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref row, ref column), Canceled<string>, () => Task.FromResult(view.GetEditText(row, column)));

    [JSInvokable]
    public Task<string?> GetItemAsync(int row, int column, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref row, ref column), static () => null, () => Task.FromResult(view.GetItem(row, column)));

    [JSInvokable]
    public Task<string[]?> GetSuggestionsAsync(int row, int column, string text, int version)
    {
        if (view.IsDisposed)
        {
            return Task.FromCanceled<string[]?>(new CancellationToken(true));
        }

        return (view.ShiftLog.Since(version) is { } shifts) && ScriptShift.Follow(shifts, ref row, ref column) ? SuggestionsAsync(row, column, text) : Task.FromResult<string[]?>(null);
    }

    [JSInvokable]
    public Task<JsonElement> GetDayMarksAsync(string start, int count) => RunAsync(() => Task.FromResult(SheetScriptJson.ToElement(view.GetDayMarks(start, count))));

    [JSInvokable]
    public Task<bool> OpenCustomEditorAsync(int row, int column, int version) =>
        RunCurrentAsync(version, x => ScriptShift.Follow(x, ref row, ref column), static () => false, () => Task.FromResult(view.OpenCustomEditor(row, column)));

    [JSInvokable]
    public Task<JsonElement> CommitCustomEditorAsync(bool optimistic) =>
        RunAsync(async () => SheetScriptJson.ToElement(await view.CommitCustomEditorAsync(optimistic).ConfigureAwait(true)));

    [JSInvokable]
    public Task CancelCustomEditorAsync() =>
        RunAsync(() =>
        {
            view.CancelCustomEditor();
            return Task.CompletedTask;
        });

    private async Task<string[]?> SuggestionsAsync(int row, int column, string text) =>
        (await view.ReportAsync(view.GetSuggestionsAsync(row, column, text)).ConfigureAwait(true))?.ToArray();

    // Calls that arrive after the view is disposed, or wait in line until then, do nothing: those that return a value are canceled
    private Task<T> RunAsync<T>(Func<Task<T>> operation) =>
        RunAsync(null, operation);

    private Task<T> RunAsync<T>(IJSStreamReference? data, Func<Task<T>> operation) =>
        view.ReportAsync(view.RunInTurnAsync(() => view.IsDisposed ? CanceledAsync<T>(data) : operation()));

    private Task RunAsync(Func<Task> operation) =>
        view.ReportAsync(view.RunInTurnAsync(() => view.IsDisposed ? Task.CompletedTask : operation()));

    private Task<T> RunCurrentAsync<T>(int version, Func<ScriptShift[], bool> follow, Func<T> refused, Func<Task<T>> operation) =>
        RunCurrentAsync(version, null, follow, refused, operation);

    private Task<T> RunCurrentAsync<T>(int version, IJSStreamReference? data, Func<ScriptShift[], bool> follow, Func<T> refused, Func<Task<T>> operation)
    {
        view.ShiftLog.Arrive();
        return RunAsync(data, async () =>
        {
            if ((view.ShiftLog.Take(version) is { } shifts) && follow(shifts))
            {
                var result = await operation().ConfigureAwait(true);
                await SyncMovedAsync(shifts).ConfigureAwait(true);
                return result;
            }

            await ReleaseAsync(data).ConfigureAwait(true);
            await view.SyncMapAsync().ConfigureAwait(true);
            return refused();
        });
    }

    private Task RunCurrentAsync(int version, Func<ScriptShift[], bool> follow, Func<Task> operation)
    {
        view.ShiftLog.Arrive();
        return RunAsync(async () =>
        {
            if ((view.ShiftLog.Take(version) is { } shifts) && follow(shifts))
            {
                await operation().ConfigureAwait(true);
                await SyncMovedAsync(shifts).ConfigureAwait(true);
                return;
            }

            await view.SyncMapAsync().ConfigureAwait(true);
        });
    }

    private Task SyncMovedAsync(ScriptShift[] shifts) => shifts.Length > 0 ? view.SyncMapAsync() : Task.CompletedTask;

    private static Axis AxisOf(string name) => name == "row" ? Axis.Row : Axis.Column;

    private JsonElement Rejected() => SheetScriptJson.ToElement(view.Rejected);

    private static T Canceled<T>() => throw new OperationCanceledException(new CancellationToken(true));

    private static async Task<T> CanceledAsync<T>(IJSStreamReference? data)
    {
        await ReleaseAsync(data).ConfigureAwait(true);
        throw new OperationCanceledException(new CancellationToken(true));
    }

    private static async Task ReleaseAsync(IJSStreamReference? data)
    {
        if (data is not null)
        {
            await data.DisposeAsync().ConfigureAwait(true);
        }
    }
}
