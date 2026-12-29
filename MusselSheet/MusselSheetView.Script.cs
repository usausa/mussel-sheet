namespace MusselSheet;

using System.Globalization;
using System.Runtime.CompilerServices;

using Microsoft.JSInterop;

using MusselSheet.Internal;

public sealed partial class MusselSheetView
{
    private const int MaxDayMarks = 42;

    internal async Task ReportAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not (JSDisconnectedException or OperationCanceledException))
        {
            if (!IsDisposed)
            {
                await DispatchExceptionAsync(ex).ConfigureAwait(true);
            }

            throw;
        }
    }

    internal async Task<T> ReportAsync<T>(Task<T> task)
    {
        try
        {
            return await task.ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not (JSDisconnectedException or OperationCanceledException))
        {
            if (!IsDisposed)
            {
                await DispatchExceptionAsync(ex).ConfigureAwait(true);
            }

            throw;
        }
    }

    private string MapSignature() =>
        String.Create(CultureInfo.InvariantCulture, $"{SheetGeneration}|{Sheet.StructureVersion}|{HeaderHeight}|{HeaderWidth}|{ValidationMode}");

    private string LanguageSignature() =>
        String.Create(CultureInfo.InvariantCulture, $"{RuntimeHelpers.GetHashCode(Options)}|{RuntimeHelpers.GetHashCode(Sheet.Culture)}|{CultureInfo.CurrentUICulture.Name}|{Today}");

    private SheetMap BuildMap() => SheetMapBuilder.Build(Sheet, HeaderHeight, HeaderWidth, ValidationMode, InputContext);

    private ScriptLanguage BuildLanguage() =>
        SheetMapBuilder.Language(InputContext, CalendarInfo.From(Sheet.Culture, Options.FirstDayOfWeekFor(Sheet.Culture)));

    // Sends the map only when it changed; after a user's row change, without waiting for the render
    internal async Task SyncMapAsync()
    {
        if (controller is not { } current)
        {
            return;
        }

        try
        {
            var language = LanguageSignature();
            if (!String.Equals(sentLanguage, language, StringComparison.Ordinal))
            {
                sentLanguage = language;
                await current.InvokeVoidAsync("setLanguage", SheetScriptJson.ToElement(BuildLanguage())).ConfigureAwait(true);
                if (IsDisposed)
                {
                    return;
                }
            }

            var map = MapSignature();
            if (!String.Equals(sentMap, map, StringComparison.Ordinal))
            {
                sentMap = map;
                List<ScriptShift> shifts = [.. pendingShifts];
                pendingShifts.Clear();
                var version = ShiftLog.Version;
                await current.InvokeVoidAsync("setMap", SheetScriptJson.ToElement(BuildMap()), SheetScriptJson.ToElement(shifts), SheetGeneration, version).ConfigureAwait(true);
                ShiftLog.Applied(version);
            }
        }
        catch (JSDisconnectedException)
        {
        }
    }

    private ScriptOptionsData ScriptOptions()
    {
        var enterDirection = MoveAfterReturnDirection switch
        {
            SheetMoveDirection.Right => "right",
            SheetMoveDirection.None => "none",
            _ => "down"
        };
        var rowEnd = RowEndMode switch
        {
            SheetRowEndMode.Stop => "stop",
            SheetRowEndMode.LeaveSheet => "leave",
            _ => "next"
        };
        var skip = SkipReadOnlyMode switch
        {
            SheetSkipReadOnlyMode.None => "none",
            SheetSkipReadOnlyMode.All => "all",
            _ => "enterTab"
        };
        var fillDirection = FillDirection switch
        {
            SheetFillDirection.Vertical => "vertical",
            SheetFillDirection.Horizontal => "horizontal",
            _ => "both"
        };
        var groupEnd = (MoveGroupEndMode ?? Sheet.MoveGroupEndMode) == SheetMoveGroupEndMode.NextGroup ? "next" : "cycle";
        var (readyKeys, editingKeys) = KeysOf(Options);
        return new ScriptOptionsData(
            enterDirection,
            ReadyEnterMode == SheetReadyEnterMode.Edit ? "edit" : "move",
            TabReturnEnabled,
            rowEnd,
            skip,
            groupEnd,
            LastRowEnterMode == SheetLastRowEnterMode.AddRow ? "add" : "stop",
            CommitMode == SheetCommitMode.Wait ? "wait" : "optimistic",
            IsAuto(Width) && IsAuto(Height),
            CustomEditor is not null,
            DayMark is not null,
            AllowInsertRows,
            AllowDeleteRows,
            AllowInsertColumns,
            AllowDeleteColumns,
            AllowResizeColumns,
            AllowResizeRows,
            AllowHideColumns,
            AllowHideRows,
            MinColumnWidth,
            MinRowHeight,
            FillHandleEnabled,
            fillDirection,
            AutoCompleteEnabled,
            FrozenRowCount,
            FrozenColumnCount,
            readyKeys,
            editingKeys,
            [.. Options.Menu.Hidden],
            [.. Options.Menu.Items.Select(static x => new ScriptItem(x.Name, x.TextFor(CultureInfo.CurrentUICulture)))]);
    }

    private (Dictionary<string, string?> Ready, Dictionary<string, string?> Editing) KeysOf(MusselSheetOptions options)
    {
        if ((keyTables is not { } cached) || !ReferenceEquals(cached.Options, options))
        {
            cached = (options, KeyCombo.NormalizeAll(options.ReadyKeys), KeyCombo.NormalizeAll(options.EditingKeys));
            keyTables = cached;
        }

        return (cached.Ready, cached.Editing);
    }

    private async Task AttachAsync()
    {
        try
        {
            module ??= await Runtime.InvokeAsync<IJSObjectReference>("import", ModulePath).ConfigureAwait(true);
            if (IsDisposed)
            {
                await ReleaseModuleAsync().ConfigureAwait(true);
                return;
            }

            self ??= DotNetObjectReference.Create(new SheetScriptBridge(this));
            var options = SheetScriptJson.ToElement(ScriptOptions());
            sentMap = MapSignature();
            pendingShifts.Clear();
            sentLanguage = LanguageSignature();
            sentOptions = options.GetRawText();
            sentThresholds = null;
            var version = ShiftLog.Version;
            controller = await module.InvokeAsync<IJSObjectReference>("attach", root, self, options, SheetScriptJson.ToElement(BuildMap()), SheetScriptJson.ToElement(BuildLanguage()), SheetGeneration, version).ConfigureAwait(true);
            if (IsDisposed)
            {
                await DetachAsync().ConfigureAwait(true);
                return;
            }

            ShiftLog.Applied(version);

            clientOffset = await controller.InvokeAsync<int>("timezoneOffset").ConfigureAwait(true);
            while (!IsDisposed && pendingCalls.TryDequeue(out var call))
            {
                try
                {
                    await controller.InvokeVoidAsync(call.Identifier, call.Args).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is JSException or OperationCanceledException)
                {
                }
            }

            if (!IsDisposed)
            {
                await controller.InvokeVoidAsync("ready").ConfigureAwait(true);
            }
        }
        catch (JSDisconnectedException)
        {
        }
    }

    private async Task ReleaseModuleAsync()
    {
        var loaded = module;
        module = null;
        if (loaded is null)
        {
            return;
        }

        try
        {
            await loaded.DisposeAsync().ConfigureAwait(true);
        }
        catch (JSDisconnectedException)
        {
        }
        catch (JSException)
        {
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task DetachAsync()
    {
        if (controller is null)
        {
            return;
        }

        var current = controller;
        controller = null;
        sentThresholds = null;
        try
        {
            try
            {
                await current.InvokeVoidAsync("dispose").ConfigureAwait(true);
            }
            catch (JSException)
            {
            }

            await current.DisposeAsync().ConfigureAwait(true);
        }
        catch (JSDisconnectedException)
        {
        }
        catch (JSException)
        {
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    internal List<ScriptDayMark?> GetDayMarks(string start, int count)
    {
        List<ScriptDayMark?> marks = [];
        if ((DayMark is not { } dayMark) || !DateOnly.TryParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
        {
            return marks;
        }

        var end = Math.Min(first.DayNumber + Math.Clamp(count, 0, MaxDayMarks), DateOnly.MaxValue.DayNumber + 1);
        for (var number = first.DayNumber; number < end; number++)
        {
            var mark = dayMark(DateOnly.FromDayNumber(number));
            var color = mark?.Color?.Trim();
            marks.Add(mark is null ? null : new ScriptDayMark(String.IsNullOrEmpty(mark.Label) ? null : mark.Label, mark.Off ? true : null, (color is not null) && SheetStyles.IsSafeColor(color) ? color : null));
        }

        return marks;
    }

    private async Task InvokeScriptAsync(string identifier, params object?[] args)
    {
        if ((controller is null) || (pendingCalls.Count > 0))
        {
            pendingCalls.Enqueue((identifier, args));
            return;
        }

        try
        {
            await controller.InvokeVoidAsync(identifier, args).ConfigureAwait(true);
        }
        catch (JSDisconnectedException)
        {
        }
    }
}
