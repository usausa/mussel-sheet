namespace MusselSheet.E2ETests;

using System.Text.RegularExpressions;

using static Microsoft.Playwright.Assertions;

// IME composition and clipboard events are synthesized: a real IME is checked by hand, and the OS clipboard is unused
public sealed class SheetE2ETests(AppFixture app) : IClassFixture<AppFixture>, IAsyncDisposable
{
    // Set to wasm to run every test on WebAssembly, for example against the published app
    private static readonly string? ForcedMode = Environment.GetEnvironmentVariable("MUSSELSHEET_E2E_MODE");

    private SamplePage? opened;

    public static TheoryData<string> Modes => ["server", "wasm"];

    public async ValueTask DisposeAsync()
    {
        if (opened is not null)
        {
            await opened.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TypingCommitsTheValueAndMovesDown(string mode)
    {
        var sample = await OpenAsync("cell-kinds", mode);

        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("５０");
        await sample.Keyboard.PressAsync("Enter");

        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("50");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B4");

        await sample.Keyboard.TypeAsync("1");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("1,234,567");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task EnterOnTheLastDetailRowAddsARowThatCanBeUndone(string mode)
    {
        var sample = await OpenAsync("form", mode);
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "10");

        await sample.Cell(7, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("3");
        await sample.Keyboard.PressAsync("Enter");

        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "11");
        await Expect(sample.Cell(9, 2)).ToHaveTextAsync("Total");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B9");

        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "10");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B8");
        await Expect(sample.Cell(7, 1)).ToHaveTextAsync("3");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task HoldingEnterStopsOnTheLastRowAndAPressAddsOneRow(string mode)
    {
        var sample = await OpenAsync("form", mode);
        await sample.RecordCallsAsync();

        await sample.Cell(5, 1).ClickAsync();
        for (var i = 0; i < 6; i++)
        {
            await sample.Keyboard.DownAsync("Enter");
        }

        await sample.Keyboard.UpAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B8");
        Assert.DoesNotContain("AddRowFromScriptAsync", await sample.CallsAsync());

        for (var i = 0; i < 4; i++)
        {
            await sample.Keyboard.DownAsync("Enter");
        }

        await sample.Keyboard.UpAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B9");
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "11");
        Assert.Single(await sample.CallsAsync(), static x => x == "AddRowFromScriptAsync");
    }

    [Fact]
    public async Task EnterAddsARowOnlyOnAPressThatWouldGoOnToTheNextRow()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(3, ["custom", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, root, sink, answer, callsOf } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const press = (target, key, repeat) => target.dispatchEvent(new KeyboardEvent('keydown', { key, repeat, bubbles: true, cancelable: true }));
                const count = async act => {
                    const before = callsOf('AddRowFromScriptAsync').length;
                    await act();
                    const added = callsOf('AddRowFromScriptAsync').length - before;
                    answer('AddRowFromScriptAsync', false);
                    await settle();
                    return added;
                };
                const both = async act => [await count(() => act(false)), await count(() => act(true))];
                controller.setOptions({ lastRowEnter: 'add', readyKeys: { F8: 'moveNext' } });

                const ends = {};
                for (const [enterDirection, rowEnd] of [['right', 'next'], ['right', 'stop'], ['right', 'leave'], ['down', 'stop'], ['down', 'next']]) {
                    controller.setOptions({ enterDirection, rowEnd });
                    ends[`${enterDirection} ${rowEnd}`] = [];
                    for (const row of [0, 2]) {
                        controller.moveTo(row, 1);
                        ends[`${enterDirection} ${rowEnd}`].push(await count(() => press(sink, 'Enter', false)));
                    }
                }

                controller.moveTo(2, 1);
                const ready = await both(repeat => press(sink, 'Enter', repeat));
                const assigned = await both(repeat => press(sink, 'F8', repeat));
                const typed = await both(repeat => {
                    controller.startInput('x');
                    press(sink, 'Enter', repeat);
                });

                const waiting = await count(() => {
                    press(sink, 'Enter', false);
                    press(sink, 'Enter', true);
                    press(sink, 'Enter', true);
                });
                const held = [waiting, controller.state];
                press(sink, 'Enter', false);
                press(sink, 'Enter', false);
                const queued = await count(() => {
                    answer('AddRowFromScriptAsync', false);
                    return settle();
                });

                const editor = document.createElement('div');
                editor.innerHTML = '<input>';
                root.append(editor);
                const custom = await both(async repeat => {
                    controller.moveTo(2, 0);
                    controller.openCustom();
                    answer('OpenCustomEditorAsync', true);
                    await settle();
                    controller.showCustom(editor);
                    press(editor.firstChild, 'Enter', repeat);
                    answer('CommitCustomEditorAsync', { closed: true, error: null });
                    await settle();
                });
                return JSON.stringify({ ends, ready, assigned, typed, held, queued, custom });
            }
            """);

        Assert.Equal("""{"ends":{"right next":[0,1],"right stop":[0,0],"right leave":[0,0],"down stop":[0,1],"down next":[0,1]},"ready":[1,0],"assigned":[1,0],"typed":[1,0],"held":[1,"ready"],"queued":1,"custom":[1,0]}""", result);
    }

    [Fact]
    public async Task EnterGoesToTheRowItAddedWhenTheAppMovesItsCellWhileItWaits()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(3, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, map, sink, answer } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const add = async (rows, shifts, generation) => {
                    sink.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
                    controller.setMap(map(rows), shifts, generation);
                    answer('AddRowFromScriptAsync', true);
                    await settle();
                    return [controller.row, controller.col];
                };
                controller.setOptions({ lastRowEnter: 'add' });
                controller.moveTo(2, 0);
                return JSON.stringify({
                    still: await add(4, [], 1),
                    row: await add(6, [{ axis: 'row', index: 0, count: 1 }], 1),
                    column: await add(7, [{ axis: 'col', index: 0, count: 1 }], 1),
                    replaced: await add(9, [], 2),
                });
            }
            """);

        Assert.Equal("""{"still":[3,0],"row":[5,0],"column":[6,1],"replaced":[6,1]}""", result);
    }

    [Theory]
    [InlineData("server", "Insert at row 2", 6)]
    [InlineData("server", "Delete the first row", 4)]
    [InlineData("wasm", "Insert at row 2", 6)]
    [InlineData("wasm", "Delete the first row", 4)]
    public async Task AValueCommittedAsTheAppMovesItsRowGoesToThatRow(string mode, string button, int row)
    {
        var sample = await OpenAsync("playground", mode);

        await sample.Cell(5, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("777");
        await sample.Page.EvaluateAsync(
            """
            label => {
                const sink = document.activeElement;
                [...document.querySelectorAll('button')].find(x => x.textContent.trim() === label).click();
                sink.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
            }
            """,
            button);

        await Expect(sample.Cell(row, 1)).ToHaveTextAsync("777");
        await Expect(sample.Cell(row, 0)).ToHaveTextAsync("Item 6");
        await Expect(sample.Page.Locator(".mussel-sheet-cell").Filter(new() { HasTextRegex = new Regex("^777$") })).ToHaveCountAsync(1);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ARangePastedAsTheAppInsertsARowIsSelectedWhereItWent(string mode)
    {
        var sample = await OpenAsync("playground", mode);

        await sample.Cell(5, 1).ClickAsync();
        await sample.Page.EvaluateAsync(
            """
            () => {
                const sink = document.querySelector('.mussel-sheet-sink');
                const data = new DataTransfer();
                data.setData('text/plain', ['11', '22'].join(String.fromCharCode(10)));
                [...document.querySelectorAll('button')].find(x => x.textContent.trim() === 'Insert at row 2').click();
                sink.dispatchEvent(new ClipboardEvent('paste', { clipboardData: data, bubbles: true, cancelable: true }));
            }
            """);

        await Expect(sample.Cell(6, 1)).ToHaveTextAsync("11");
        await Expect(sample.Cell(7, 1)).ToHaveTextAsync("22");
        await Expect(sample.Cell(6, 0)).ToHaveTextAsync("Item 6");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B7");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AnAutoFillAsTheAppInsertsARowSelectsTheCellsItFilled(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Cell(6, 1).ClickAsync();
        await sample.Cell(11, 1).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });
        await sample.Keyboard.PressAsync("Delete");
        await Expect(sample.Cell(11, 1)).ToHaveTextAsync(string.Empty);

        await sample.Cell(5, 1).ClickAsync();
        await sample.Page.EvaluateAsync(
            """
            () => {
                [...document.querySelectorAll('button')].find(x => x.textContent.trim() === 'Insert at row 2').click();
                document.querySelector('.mussel-sheet-fill').dispatchEvent(new MouseEvent('dblclick', { bubbles: true, cancelable: true }));
            }
            """);

        await Expect(sample.Selection).ToHaveTextAsync("Selection: B7:B13");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B7");
        await Expect(sample.Cell(12, 1)).ToHaveTextAsync("6");
        await Expect(sample.Cell(6, 0)).ToHaveTextAsync("Item 6");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AnAutoFillWithNothingToFillAsTheAppInsertsARowKeepsItsCellSelected(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Cell(5, 1).ClickAsync();
        await sample.RecordCallsAsync();

        await sample.Page.EvaluateAsync(
            """
            () => {
                [...document.querySelectorAll('button')].find(x => x.textContent.trim() === 'Insert at row 2').click();
                document.querySelector('.mussel-sheet-fill').dispatchEvent(new MouseEvent('dblclick', { bubbles: true, cancelable: true }));
            }
            """);

        await Expect(sample.Page.Locator(".mussel-sheet-layer[data-mode='ready']")).ToHaveCountAsync(1);
        await Expect(sample.Cell(6, 0)).ToHaveTextAsync("Item 6");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B7");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B7");
        Assert.Contains("AutoFillDownAsync", await sample.CallsAsync());
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ACtrlArrowAsTheAppInsertsARowGoesToTheEdgeFromItsCell(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Cell(5, 1).ClickAsync();
        await sample.RecordCallsAsync();

        await sample.Page.EvaluateAsync(
            """
            () => {
                [...document.querySelectorAll('button')].find(x => x.textContent.trim() === 'Insert at row 2').click();
                document.querySelector('.mussel-sheet-sink').dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', ctrlKey: true, bubbles: true, cancelable: true }));
            }
            """);

        await Expect(sample.Page.Locator(".mussel-sheet-layer[data-mode='ready']")).ToHaveCountAsync(1);
        await Expect(sample.Cell(6, 0)).ToHaveTextAsync("Item 6");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B3");
        Assert.Contains("FindEdgeAsync", await sample.CallsAsync());
    }

    [Fact]
    public async Task ClicksOnRowsDrawnBeforeTheirMapArrivesAreIgnored()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.Cell(1, 1).ClickAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");

        await sample.Page.EvaluateAsync("() => { const content = document.querySelector('.mussel-sheet .mussel-sheet-content'); window.drawn = content.dataset.version; content.dataset.version = 'ahead'; }");
        await sample.Cell(3, 1).ClickAsync();
        await sample.Page.EvaluateAsync("() => { document.querySelector('.mussel-sheet .mussel-sheet-content').dataset.version = window.drawn; }");
        await sample.Keyboard.PressAsync("ArrowDown");

        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B3");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task CopyAndPasteUseTheUnformattedValue(string mode)
    {
        var sample = await OpenAsync("form", mode);

        await sample.Cell(3, 3).ClickAsync();
        Assert.Equal("256000", await sample.DispatchClipboardAsync("copy", null));

        await sample.Cell(6, 2).ClickAsync();
        await sample.DispatchClipboardAsync("paste", "256000\r\n");
        await Expect(sample.Cell(6, 2)).ToHaveTextAsync("256,000");
        await Expect(sample.Log.First).ToHaveTextAsync("C7 Paste: (empty) → 256000");

        await sample.Cell(3, 1).ClickAsync();
        Assert.Equal("2", await sample.DispatchClipboardAsync("cut", null));
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync(string.Empty);
    }

    [Fact]
    public async Task ClipboardShortcutsReachTheSheetInTheReadyState()
    {
        var sample = await OpenAsync("form", "server");

        // Capture-phase listeners stop clipboard events before the sheet, so the OS clipboard is untouched
        await sample.Page.EvaluateAsync(
            """
            () => {
                window.clipboardEvents = [];
                for (const type of ['copy', 'cut', 'paste']) {
                    window.addEventListener(type, e => {
                        window.clipboardEvents.push(`${type}:${e.target.className}:${e.target.readOnly}`);
                        e.stopImmediatePropagation();
                        if (type === 'paste') {
                            e.preventDefault();
                        }
                    }, true);
                }
            }
            """);

        await sample.Cell(3, 3).ClickAsync();
        await sample.Keyboard.PressAsync("Control+c");
        await sample.Keyboard.PressAsync("Control+x");
        await sample.Keyboard.PressAsync("Control+v");
        await sample.Cell(6, 2).ClickAsync();
        await sample.Keyboard.PressAsync("Control+c");
        await sample.Keyboard.PressAsync("Control+v");

        string[] expected = ["copy:mussel-sheet-sink:true", "cut:mussel-sheet-sink:true", "paste:mussel-sheet-sink:true", "copy:mussel-sheet-sink:false", "paste:mussel-sheet-sink:false"];
        Assert.Equal(expected, await sample.Page.EvaluateAsync<string[]>("() => window.clipboardEvents"));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task SelectedRangeIsClearedAndRestoredAtOnce(string mode)
    {
        var sample = await OpenAsync("form", mode);

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Shift+ArrowRight");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B4:C6");

        await sample.Keyboard.PressAsync("Delete");
        await Expect(sample.Cell(5, 2)).ToHaveTextAsync(string.Empty);
        await Expect(sample.Cell(8, 3)).ToHaveTextAsync("0");

        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.Cell(5, 2)).ToHaveTextAsync("32,000");
        await Expect(sample.Cell(8, 3)).ToHaveTextAsync("332,000");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B4:C6");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task PastedTableIsSelectedAndEnterMovesInsideIt(string mode)
    {
        var sample = await OpenAsync("form", mode);

        await sample.Cell(6, 1).ClickAsync();
        await sample.DispatchClipboardAsync("paste", "3\t100\r\n4\t200\r\n");
        await Expect(sample.Cell(7, 2)).ToHaveTextAsync("200");
        await Expect(sample.Cell(7, 3)).ToHaveTextAsync("800");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B7:C8");

        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B8");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C7");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B7:C8");

        Assert.Equal("3\t100\r\n4\t200\r\n", await sample.DispatchClipboardAsync("copy", null));
    }

    [Fact]
    public async Task HeadersDragAndCtrlASelectRanges()
    {
        var sample = await OpenAsync("form", "server");

        await sample.ColumnHeader(2).ClickAsync();
        await Expect(sample.Selection).ToHaveTextAsync("Selection: C1:C9");
        await sample.RowHeader(4).ClickAsync();
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A5:D5");

        await sample.Cell(3, 0).DragToAsync(sample.Cell(5, 2));
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A4:C6");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A4");

        await sample.Keyboard.PressAsync("Control+a");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A1:D9");
    }

    [Fact]
    public async Task LargePasteIsStreamedToTheServer()
    {
        var sample = await OpenAsync("large-sheets", "server");

        // 1,000 rows x 49 columns (about 330KB) exceeds Interactive Server's 32KB message limit, so it is streamed
        await sample.Cell(0, 1).ClickAsync();
        var text = String.Concat(Enumerable.Range(0, 1000).Select(r => String.Join('\t', Enumerable.Range(0, 49).Select(c => (r * 1000) + c)) + "\r\n"));
        await sample.DispatchClipboardAsync("paste", text);

        await Expect(sample.Log.First).ToHaveTextAsync("AX1000 Paste: 49000 → 999048");
        await Expect(sample.Cell(1, 2)).ToHaveTextAsync("1,001");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B1:AX1000");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task CtrlEnterAndCtrlDFillTheSelection(string mode)
    {
        var sample = await OpenAsync("form", mode);

        await sample.Cell(6, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Shift+ArrowRight");
        await sample.Keyboard.TypeAsync("5");
        await sample.Keyboard.PressAsync("Control+Enter");
        await Expect(sample.Cell(7, 2)).ToHaveTextAsync("5");
        await Expect(sample.Cell(7, 3)).ToHaveTextAsync("25");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B7");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B7:C8");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Control+d");
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("2");
        await Expect(sample.Log.First).ToHaveTextAsync("B5 Fill: 5 → 2");
    }

    [Fact]
    public async Task CtrlArrowsJumpToTheEdgesOfTheData()
    {
        var sample = await OpenAsync("input-columns", "server");

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Control+ArrowDown");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B200");
        await sample.Keyboard.PressAsync("Control+Shift+ArrowUp");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B1:B200");
        await sample.Keyboard.PressAsync("Control+End");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: D200");
        await sample.Keyboard.PressAsync("Control+Home");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A1");
    }

    [Fact]
    public async Task ALongCommitReachesTheServer()
    {
        var sample = await OpenAsync("cell-kinds", "server");
        var text = new string('a', 40000);

        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("a");
        await sample.Keyboard.InsertTextAsync(text[1..]);
        await sample.Keyboard.PressAsync("Enter");

        await Expect(sample.Cell(1, 1)).ToHaveTextAsync(text);
    }

    [Fact]
    public async Task MenuCopyOfOneCellQuotesItsLineBreaks()
    {
        var sample = await OpenAsync("cell-kinds", "server");
        await sample.FakeAsyncClipboardAsync();

        await SamplePage.RightClickAsync(sample.Cell(17, 1));
        await sample.MenuItem("copy").ClickAsync();

        await sample.WaitForClipboardAsync("\"First line\nThe second line is long and wraps to the width of the cell\"");
    }

    [Fact]
    public async Task MenuCopyOfOneCellWritesTheSameTableAsTheKeys()
    {
        var sample = await OpenAsync("cell-kinds", "server");
        await sample.FakeAsyncClipboardAsync();
        await sample.Cell(17, 1).ClickAsync();
        var keys = await sample.DispatchCopyHtmlAsync();

        await SamplePage.RightClickAsync(sample.Cell(17, 1));
        await sample.MenuItem("copy").ClickAsync();
        await sample.WaitForClipboardAsync("\"First line\nThe second line is long and wraps to the width of the cell\"");

        Assert.Contains("class=\"istext\"", keys, StringComparison.Ordinal);
        Assert.Equal(keys, await sample.ClipboardHtmlAsync());
    }

    [Fact]
    public async Task ALongPasteIntoOneCellReachesTheServer()
    {
        var sample = await OpenAsync("cell-kinds", "server");
        var text = new string('a', 40000);

        await sample.Cell(17, 1).ClickAsync();
        await sample.DispatchClipboardAsync("paste", text);

        await Expect(sample.Cell(17, 1)).ToHaveTextAsync(text);
    }

    [Fact]
    public async Task OneCopiedCellWithLineBreaksPastesBackIntoOneCell()
    {
        const string text = "First line\nThe second line is long and wraps to the width of the cell";
        var sample = await OpenAsync("cell-kinds", "server");

        await sample.Cell(17, 1).ClickAsync();
        var copied = await sample.DispatchClipboardAsync("copy", null);
        Assert.Equal($"\"{text}\"", copied);
        await sample.Keyboard.PressAsync("Delete");
        await Expect(sample.Cell(17, 1)).ToHaveTextAsync(string.Empty);

        await sample.DispatchClipboardAsync("paste", copied);
        await Expect(sample.Cell(17, 1)).ToHaveTextAsync(text);
    }

    [Fact]
    public async Task AltEnterBreaksLinesAndCtrlSemicolonEntersToday()
    {
        var sample = await OpenAsync("cell-kinds", "server");

        await sample.Cell(17, 1).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.PressAsync("Alt+Enter");
        await sample.Keyboard.TypeAsync("Third line");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(17, 1)).ToHaveTextAsync("First line\nThe second line is long and wraps to the width of the cell\nThird line");

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Control+;");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(0, 1)).ToHaveTextAsync(DateTime.Now.ToString("M/d/yyyy", CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task CtrlColonEntersTheCurrentTimeAndShiftSpaceTypesASpaceWhileTyping()
    {
        var sample = await OpenAsync("cell-kinds", "server");
        await sample.Page.Clock.SetFixedTimeAsync(new DateTime(2026, 11, 30, 14, 25, 40, DateTimeKind.Local));

        await sample.Cell(5, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Control+Shift+:");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(5, 1)).ToHaveTextAsync("14:25");

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.TypeAsync("at");
        await sample.Keyboard.PressAsync("Shift+Space");
        await sample.Keyboard.PressAsync("Control+:");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(0, 1)).ToHaveTextAsync("at 14:25");
    }

    [Fact]
    public async Task CtrlSpaceWhileTypingIsLeftToTheBrowser()
    {
        var sample = await OpenAsync("form", "server");
        await sample.Page.EvaluateAsync("() => { window.keys = []; window.addEventListener('keydown', e => { if (e.ctrlKey && (e.key === ' ')) { window.keys.push(e.defaultPrevented); } }); }");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Control+Space");
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.PressAsync("Control+Space");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B4");
        await sample.Keyboard.PressAsync("Enter");

        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("7");
        bool[] prevented = [false, false];
        Assert.Equal(prevented, await sample.Page.EvaluateAsync<bool[]>("() => window.keys"));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ShiftSpaceAndCtrlSpaceSelectTheRowsAndColumnsOfTheSelectionAndKeepTheActiveCell(string mode)
    {
        var sample = await OpenAsync("form", mode);

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Shift+ArrowRight");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B4:C5");

        await sample.Keyboard.PressAsync("Control+Space");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B1:C9");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B4");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Shift+Space");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A4:D5");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B4");

        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A4:D6");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ACopyIsOutlinedThroughPastesUntilEscapeOrAChange(string mode)
    {
        var sample = await OpenAsync("form", mode);
        var outline = sample.Page.Locator(".mussel-sheet-copy-range:not([hidden])");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        var box = (await outline.BoundingBoxAsync())!;
        var first = (await sample.Cell(3, 1).BoundingBoxAsync())!;
        var last = (await sample.Cell(4, 1).BoundingBoxAsync())!;
        Assert.Equal(first.X, box.X, 2d);
        Assert.Equal(first.Y, box.Y, 2d);
        Assert.Equal(last.X + last.Width, box.X + box.Width, 2d);
        Assert.Equal(last.Y + last.Height, box.Y + box.Height, 2d);
        Assert.Equal("mussel-sheet-copy", await outline.EvaluateAsync<string>("element => getComputedStyle(element).animationName"));

        await sample.Cell(6, 1).ClickAsync();
        await sample.DispatchClipboardAsync("paste", "1");
        await Expect(sample.Cell(6, 1)).ToHaveTextAsync("1");
        await Expect(outline).ToHaveCountAsync(1);

        await sample.Keyboard.PressAsync("Escape");
        await Expect(outline).ToHaveCountAsync(0);

        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await sample.Keyboard.PressAsync("Delete");
        await Expect(outline).ToHaveCountAsync(0);

        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await sample.Keyboard.PressAsync("Control+z");
        await Expect(outline).ToHaveCountAsync(0);
        await Expect(sample.Page.Locator(".mussel-sheet-layer[data-mode='ready']")).ToHaveCountAsync(1);

        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await sample.Keyboard.TypeAsync("5");
        await Expect(outline).ToHaveCountAsync(0);
        await sample.Keyboard.PressAsync("Escape");

        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await sample.Page.EvaluateAsync("() => document.body.dispatchEvent(new ClipboardEvent('copy', { bubbles: true }))");
        await Expect(outline).ToHaveCountAsync(0);

        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await sample.Cell(2, 0).ClickAsync();
        await sample.DispatchClipboardAsync("cut", null);
        await Expect(outline).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task TheOutlineOfACopyEndsWithAFillOrAStructureChange()
    {
        var sample = await OpenAsync("form", "server");
        var outline = sample.Page.Locator(".mussel-sheet-copy-range:not([hidden])");

        await sample.Cell(3, 1).ClickAsync();
        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Control+d");
        await Expect(outline).ToHaveCountAsync(0);
        await Expect(sample.Page.Locator(".mussel-sheet-layer[data-mode='ready']")).ToHaveCountAsync(1);

        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await sample.Page.Locator(".mussel-sheet-fill").DblClickAsync();
        await Expect(outline).ToHaveCountAsync(0);
        await Expect(sample.Page.Locator(".mussel-sheet-layer[data-mode='ready']")).ToHaveCountAsync(1);

        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await SamplePage.RightClickAsync(sample.RowHeader(4));
        await sample.MenuItem("insertRowsBelow").ClickAsync();
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "11");
        await Expect(outline).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task TheOutlineOfACopyEndsWhenTheAppRemovesARow()
    {
        var sample = await OpenAsync("object-binding", "server");
        var outline = sample.Page.Locator(".mussel-sheet-copy-range:not([hidden])");

        await sample.Cell(4, 1).ClickAsync();
        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Remove the first line" }).EvaluateAsync("button => button.click()");
        await Expect(sample.Cell(3, 0)).ToHaveTextAsync("Ballpoint pen");
        await Expect(outline).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task TheOutlineOfACopyStandsStillWithReducedMotion()
    {
        var sample = await OpenAsync("form", "server");
        await sample.Page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        var outline = sample.Page.Locator(".mussel-sheet-copy-range:not([hidden])");

        await sample.Cell(3, 1).ClickAsync();
        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);

        Assert.Equal("none", await outline.EvaluateAsync<string>("element => getComputedStyle(element).animationName"));
    }

    [Fact]
    public async Task TheOutlineOfACopyAcrossTheFrozenColumnDrawsOnlyTheOuterEdges()
    {
        var sample = await OpenAsync("large-sheets", "server");
        var outlines = sample.Page.Locator(".mussel-sheet-copy-range:not([hidden])");

        await sample.Cell(1, 0).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowRight");
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outlines).ToHaveCountAsync(2);

        var edges = await outlines.EvaluateAllAsync<string[]>("elements => elements.map(element => ['top', 'left', 'bottom', 'right'].map(side => element.style.getPropertyValue(`--mussel-sheet-copy-edge-${side}`) || '2px').join(' '))");
        Assert.Equal(["2px 0px 2px 2px", "2px 2px 2px 0px"], edges.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AMenuCopyThroughTheAsyncClipboardIsOutlinedAndAMenuCutEndsTheOutline()
    {
        var sample = await OpenAsync("form", "server");
        await sample.FakeAsyncClipboardAsync();
        var outline = sample.Page.Locator(".mussel-sheet-copy-range:not([hidden])");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Shift+ArrowRight");
        await sample.Keyboard.PressAsync("Shift+F10");
        await sample.MenuItem("copy").ClickAsync();
        await sample.WaitForClipboardAsync("2\t128000\r\n5\t2400\r\n");
        await Expect(outline).ToHaveCountAsync(1);
        var box = (await outline.BoundingBoxAsync())!;
        var first = (await sample.Cell(3, 1).BoundingBoxAsync())!;
        var last = (await sample.Cell(4, 2).BoundingBoxAsync())!;
        Assert.Equal(first.X, box.X, 2d);
        Assert.Equal(first.Y, box.Y, 2d);
        Assert.Equal(last.X + last.Width, box.X + box.Width, 2d);
        Assert.Equal(last.Y + last.Height, box.Y + box.Height, 2d);

        await SamplePage.RightClickAsync(sample.Cell(5, 1));
        await sample.MenuItem("copy").ClickAsync();
        await sample.WaitForClipboardAsync("2");
        await Expect(outline).ToHaveCountAsync(1);
        box = (await outline.BoundingBoxAsync())!;
        first = (await sample.Cell(5, 1).BoundingBoxAsync())!;
        Assert.Equal(first.Y, box.Y, 2d);
        Assert.Equal(first.Height, box.Height, 2d);

        await sample.Page.EvaluateAsync("() => { window.fakeClipboard.denyWrite = true; }");
        await SamplePage.RightClickAsync(sample.Cell(4, 1));
        await sample.MenuItem("cut").ClickAsync();
        await Expect(outline).ToHaveCountAsync(0);
        await Expect(sample.Page.Locator(".mussel-sheet-layer[data-mode='ready']")).ToHaveCountAsync(1);
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("5");

        await sample.DispatchClipboardAsync("copy", null);
        await Expect(outline).ToHaveCountAsync(1);
        await SamplePage.RightClickAsync(sample.Cell(5, 1));
        await sample.MenuItem("copy").ClickAsync();
        await Expect(outline).ToHaveCountAsync(0);
        Assert.Equal("2", await sample.Page.EvaluateAsync<string>("() => window.fakeClipboard.text"));
    }

    [Fact]
    public async Task AMenuCopyOrCutThroughTheAsyncClipboardEndsTheOutlineOfAnotherSheet()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.FakeAsyncClipboardAsync();
        var outline = sample.Page.Locator(".mussel-sheet .mussel-sheet-copy-range:not([hidden])");
        var other = sample.Page.Locator(".script-harness .mussel-sheet-copy-range:not([hidden])");

        await sample.Cell(1, 1).ClickAsync();
        await sample.AttachScriptAsync(5, ["text", "text"]);
        await sample.Page.EvaluateAsync("() => document.querySelector('.mussel-sheet .mussel-sheet-sink').dispatchEvent(new ClipboardEvent('copy', { clipboardData: new DataTransfer(), bubbles: true, cancelable: true }))");
        await Expect(outline).ToHaveCountAsync(1);

        await sample.Page.EvaluateAsync(
            """
            () => {
                const { controller, answer } = window.script;
                controller.moveTo(1, 0);
                controller.menuCopy(false);
                answer('GetEditTextAsync', 'copied');
            }
            """);
        await sample.WaitForClipboardAsync("copied");
        await Expect(other).ToHaveCountAsync(1);
        await Expect(outline).ToHaveCountAsync(0);

        await sample.Keyboard.PressAsync("Shift+F10");
        await sample.Page.Locator(".mussel-sheet .mussel-sheet-menu-item[data-action='copy']").ClickAsync();
        await Expect(outline).ToHaveCountAsync(1);
        await Expect(other).ToHaveCountAsync(0);

        await sample.Page.EvaluateAsync(
            """
            () => {
                const { controller, answer } = window.script;
                controller.moveTo(2, 0);
                controller.menuCopy(true);
                answer('GetEditTextAsync', 'cut');
            }
            """);
        await sample.WaitForClipboardAsync("cut");
        await Expect(outline).ToHaveCountAsync(0);
        await Expect(other).ToHaveCountAsync(0);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TheCalendarMarksHolidaysAndDaysOffFromDayMark(string mode)
    {
        var sample = await OpenAsync("japanese-form", mode);
        var popup = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open");
        ILocator Day(string date) => popup.Locator($".mussel-sheet-cal-day[data-date='{date}']");

        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("2026/11/23");
        await sample.Keyboard.PressAsync("Enter");
        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Alt+ArrowDown");

        await Expect(Day("2026-11-03")).ToHaveAttributeAsync("title", "文化の日");
        await Expect(Day("2026-11-03")).ToHaveClassAsync(new Regex("mussel-sheet-off"));
        await Expect(Day("2026-11-03")).ToHaveCSSAsync("color", "rgb(217, 48, 37)");
        await Expect(Day("2026-11-07")).ToHaveClassAsync(new Regex("mussel-sheet-off"));
        await Expect(Day("2026-11-07")).ToHaveCSSAsync("background-color", "rgb(248, 249, 250)");
        await Expect(Day("2026-11-07")).Not.ToHaveAttributeAsync("title", new Regex("."));
        await Expect(Day("2026-11-04")).Not.ToHaveClassAsync(new Regex("mussel-sheet-off"));
        await Expect(Day("2026-11-23")).ToHaveAttributeAsync("title", "勤労感謝の日");
        await Expect(Day("2026-11-23")).ToHaveClassAsync(new Regex("mussel-sheet-selected"));
        Assert.Equal(string.Empty, await Day("2026-11-23").EvaluateAsync<string>("element => element.style.color"));
        await Expect(Day("2026-12-05")).Not.ToHaveClassAsync(new Regex("mussel-sheet-off"));

        await popup.Locator(".mussel-sheet-cal-next").ClickAsync();
        await Expect(Day("2027-01-01")).ToHaveAttributeAsync("title", "元日");
        await Expect(Day("2027-01-01")).Not.ToHaveClassAsync(new Regex("mussel-sheet-off"));
        Assert.Equal(string.Empty, await Day("2027-01-01").EvaluateAsync<string>("element => element.style.color"));
    }

    [Fact]
    public async Task AHoveredDayOfTheCalendarStandsApartFromDaysOffInBothThemes()
    {
        var sample = await OpenAsync("japanese-form", "server");
        var popup = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open");
        ILocator Day(string date) => popup.Locator($".mussel-sheet-cal-day[data-date='{date}']");
        Task<string> FillAsync(string date) =>
            Day(date).EvaluateAsync<string>("element => { const style = getComputedStyle(element); return `${style.backgroundColor} ${style.backgroundImage}`; }");
        async Task<string[]> FillsAsync()
        {
            var fills = new List<string>();
            foreach (var date in (string[])["2026-11-04", "2026-11-07"])
            {
                await popup.Locator(".mussel-sheet-cal-wd").First.HoverAsync().ConfigureAwait(true);
                fills.Add(await FillAsync(date).ConfigureAwait(true));
                await Day(date).HoverAsync().ConfigureAwait(true);
                fills.Add(await FillAsync(date).ConfigureAwait(true));
            }

            return [.. fills];
        }

        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("2026/11/23");
        await sample.Keyboard.PressAsync("Enter");
        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(Day("2026-11-07")).ToHaveClassAsync(new Regex("mussel-sheet-off"));
        var light = await FillsAsync();
        await sample.Page.EvaluateAsync("() => document.body.classList.add('mussel-dark')");
        var dark = await FillsAsync();

        Assert.Equal(4, light.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, dark.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task RowMenuInsertsAndDeletesDetailRowsThatCanBeUndone(string mode)
    {
        var sample = await OpenAsync("form", mode);

        await SamplePage.RightClickAsync(sample.RowHeader(4));
        await Expect(sample.Menu).ToBeVisibleAsync();
        await sample.MenuItem("insertRowsBelow").ClickAsync();
        await Expect(sample.Menu).ToBeHiddenAsync();
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "11");
        await Expect(sample.Log.First).ToHaveTextAsync("Insert 1 row(s) at row 6");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A6:D6");
        await Expect(sample.Cell(9, 2)).ToHaveTextAsync("Total");

        await SamplePage.RightClickAsync(sample.RowHeader(4));
        await sample.MenuItem("deleteRows").ClickAsync();
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "10");
        await Expect(sample.Log.First).ToHaveTextAsync("Delete 1 row(s) at row 5");
        await Expect(sample.Cell(8, 3)).ToHaveTextAsync("320,000");

        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.Cell(4, 0)).ToHaveTextAsync("Mouse");
        await Expect(sample.Cell(9, 3)).ToHaveTextAsync("332,000");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A5:D5");
        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "10");
        await Expect(sample.Cell(5, 0)).ToHaveTextAsync("Monitor");
    }

    [Fact]
    public async Task ShiftF10OpensTheMenuAndKeysChooseAnItem()
    {
        var sample = await OpenAsync("form", "server");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+F10");
        await Expect(sample.Menu).ToBeVisibleAsync();
        await Expect(sample.Page.Locator(".mussel-sheet-menu-item.mussel-sheet-focus")).ToHaveTextAsync("CutCtrl+X");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(sample.Menu).ToBeHiddenAsync();

        await sample.Keyboard.PressAsync("Shift+F10");
        for (var i = 0; i < 5; i++)
        {
            await sample.Keyboard.PressAsync("ArrowDown");
        }

        await Expect(sample.Page.Locator(".mussel-sheet-menu-item.mussel-sheet-focus")).ToHaveTextAsync("Insert 1 row(s) above");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Log.First).ToHaveTextAsync("Insert 1 row(s) at row 4");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B4");
        await Expect(sample.Cell(3, 1)).ToHaveAttributeAsync("data-kind", "number");
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("2");
    }

    [Fact]
    public async Task MenuCopyCutAndPasteUseTheAsyncClipboard()
    {
        var sample = await OpenAsync("form", "server");
        await sample.FakeAsyncClipboardAsync();

        await SamplePage.RightClickAsync(sample.Cell(3, 3));
        await Expect(sample.MenuItem("cut")).ToHaveAttributeAsync("aria-disabled", "true");
        await sample.MenuItem("copy").ClickAsync();
        await sample.WaitForClipboardAsync("256000");

        await SamplePage.RightClickAsync(sample.Cell(6, 2));
        await sample.MenuItem("paste").ClickAsync();
        await Expect(sample.Cell(6, 2)).ToHaveTextAsync("256,000");
        await Expect(sample.Log.First).ToHaveTextAsync("C7 Paste: (empty) → 256000");
        await sample.Page.EvaluateAsync("() => { window.fakeClipboard.text = ''; }");
        await SamplePage.RightClickAsync(sample.Cell(6, 2));
        await sample.MenuItem("cut").ClickAsync();
        await Expect(sample.Cell(6, 2)).ToHaveTextAsync(string.Empty);
        await sample.WaitForClipboardAsync("256000");

        await sample.Page.EvaluateAsync("() => { window.fakeClipboard.deny = true; }");
        await SamplePage.RightClickAsync(sample.Cell(6, 2));
        await sample.MenuItem("paste").ClickAsync();
        await Expect(sample.Page.Locator(".mussel-sheet-tip")).ToHaveTextAsync("Could not paste from the menu. Press Ctrl+V to paste.");
        await SamplePage.RightClickAsync(sample.Cell(6, 2));
        await sample.MenuItem("pasteRowsBelow").ClickAsync();
        await Expect(sample.Page.Locator(".mussel-sheet-tip")).ToHaveTextAsync("Could not paste from the menu. Insert rows, then press Ctrl+V to paste.");
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "10");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TheMenuInsertsRowsForAPasteThatOneUndoTakesBack(string mode)
    {
        var sample = await OpenAsync("form", mode);
        await sample.FakeAsyncClipboardAsync();
        var outline = sample.Page.Locator(".mussel-sheet-copy-range:not([hidden])");

        await sample.Cell(3, 0).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Shift+ArrowRight");
        await sample.Keyboard.PressAsync("Shift+ArrowRight");
        await sample.Keyboard.PressAsync("Shift+F10");
        await sample.MenuItem("copy").ClickAsync();
        await sample.WaitForClipboardAsync("Notebook PC\t2\t128000\r\nMouse\t5\t2400\r\n");
        await Expect(outline).ToHaveCountAsync(1);

        await SamplePage.RightClickAsync(sample.Cell(5, 0));
        await sample.MenuItem("pasteRowsAbove").ClickAsync();
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "12");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A6:C7");
        await Expect(sample.Cell(5, 0)).ToHaveTextAsync("Notebook PC");
        await Expect(sample.Cell(6, 3)).ToHaveTextAsync("12,000");
        await Expect(sample.Cell(7, 0)).ToHaveTextAsync("Monitor");
        await Expect(sample.Cell(10, 3)).ToHaveTextAsync("600,000");
        await Expect(outline).ToHaveCountAsync(0);

        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "10");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A6");
        await Expect(sample.Cell(5, 0)).ToHaveTextAsync("Monitor");
        await Expect(sample.Cell(8, 3)).ToHaveTextAsync("332,000");

        await sample.Page.EvaluateAsync("() => { window.fakeClipboard.text = '9'; }");
        await sample.Cell(4, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Shift+F10");
        await sample.MenuItem("pasteRowsBelow").ClickAsync();
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "12");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B7:B8");
        await Expect(sample.Cell(5, 1)).ToHaveTextAsync("2");
        await Expect(sample.Cell(6, 1)).ToHaveTextAsync("9");
        await Expect(sample.Cell(7, 1)).ToHaveTextAsync("9");
    }

    [Fact]
    public async Task ColumnMenuInsertsAColumnThatCanBeUndone()
    {
        var sample = await OpenAsync("large-sheets", "server");
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-colcount", "51");

        await SamplePage.RightClickAsync(sample.ColumnHeader(2));
        await sample.MenuItem("insertColumnsRight").ClickAsync();
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-colcount", "52");
        await Expect(sample.Cell(0, 3)).ToHaveTextAsync(string.Empty);
        await Expect(sample.Cell(0, 3)).ToHaveAttributeAsync("data-kind", "number");
        await Expect(sample.Cell(0, 4)).ToHaveTextAsync("3");

        // Ctrl+Z undoes the insert and keeps the column selected
        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-colcount", "51");
        await Expect(sample.Cell(0, 3)).ToHaveTextAsync("3");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: C1:C1000");
    }

    [Fact]
    public async Task CallsThatFailLeaveNoUnhandledRejections()
    {
        var sample = await OpenAsync("large-sheets", "server");
        await sample.RejectCallsAsync("CommitAsync", "OnViewportChanged");

        await sample.Cell(1, 1).ClickAsync();
        await sample.Page.Keyboard.TypeAsync("7");
        await sample.Page.Keyboard.PressAsync("Enter");
        await sample.ScrollSheetAsync(0, 300);

        Assert.Equal(0, await sample.UnhandledRejectionsAsync(2));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task FrozenRowAndColumnStayInPlaceWhileScrolling(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);

        var a1 = await SamplePage.RectAsync(sample.Cell(0, 0));
        await sample.ScrollSheetAsync(400, 300);
        await Expect(sample.Cell(30, 0)).ToBeAttachedAsync();
        Assert.Equal(a1, await SamplePage.RectAsync(sample.Cell(0, 0)));
        Assert.Equal(a1[0], (await SamplePage.RectAsync(sample.Cell(30, 0)))[0]);
        Assert.Equal(a1[1], (await SamplePage.RectAsync(sample.Cell(0, 9)))[1]);

        await sample.ScrollSheetAsync(0, 300);
        await sample.Cell(0, 1).ClickAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B1");
        Assert.Equal(300, await sample.SheetScrollTopAsync());
        var b1 = await SamplePage.RectAsync(sample.Cell(0, 1));
        var frame = await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-active"));
        Assert.Equal(b1[1] - 1, frame[1]);

        await sample.Keyboard.TypeAsync("5");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(0, 1)).ToHaveTextAsync("5");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");
        Assert.Equal(b1[1] + b1[3], (await SamplePage.RectAsync(sample.Cell(1, 1)))[1]);
        Assert.Equal(b1[3], (await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-row[data-r='0']")))[3]);

        await sample.Cell(4, 0).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A2:B5");
        await Expect(sample.Page.Locator(".mussel-sheet-pane-l > .mussel-sheet-selection")).ToBeVisibleAsync();

        await sample.ScrollSheetAsync(300, 500);
        await sample.Keyboard.PressAsync("Control+Home");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");
        Assert.Equal(0, await sample.SheetScrollTopAsync());
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task LargeSheetVirtualizesRowsAndColumns(string mode)
    {
        var sample = await OpenAsync("large-sheets?rows=10000", mode);

        Assert.True(await sample.Page.Locator(".mussel-sheet-row[data-r='0'] .mussel-sheet-cell").CountAsync() < 50);

        // Row 9001 is at 24 x 9000 + 16 x 180 (every 50th row is 40px), column AT at 120 + 100 x 44
        var a1 = await SamplePage.RectAsync(sample.Cell(0, 0));
        var header = await SamplePage.RectAsync(sample.ColumnHeader(1));
        await sample.ScrollSheetAsync(4160, 218680);
        await Expect(sample.Cell(9000, 45)).ToBeAttachedAsync();
        Assert.Equal(a1, await SamplePage.RectAsync(sample.Cell(0, 0)));
        Assert.Equal(header[1], (await SamplePage.RectAsync(sample.ColumnHeader(45)))[1]);

        await sample.Cell(9000, 45).ClickAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: AT9001");
        await sample.Keyboard.TypeAsync("12345");
        var cell = await SamplePage.RectAsync(sample.Cell(9000, 45));
        var frame = await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-active"));
        var sink = await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-sink"));
        int[] corner = [cell[0] - 1, cell[1] - 1];
        Assert.Equal(corner, frame[..2]);
        Assert.Equal(cell[..2], sink[..2]);
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(9000, 45)).ToHaveTextAsync("12,345");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: AT9002");
        await sample.ScrollSheetAsync(4200, 218800);
        cell = await SamplePage.RectAsync(sample.Cell(9001, 45));
        frame = await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-active"));
        corner = [cell[0] - 1, cell[1] - 1];
        Assert.Equal(corner, frame[..2]);

        await sample.FakeAsyncClipboardAsync();
        await sample.Keyboard.PressAsync("Shift+Home");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A9002:AT9002");
        await sample.DispatchClipboardAsync("copy", null);
        var expected = String.Join('\t', ["Row 9002", .. Enumerable.Range(1, 45).Select(c => (9002 * c).ToString(CultureInfo.InvariantCulture))]) + "\r\n";
        await sample.WaitForClipboardAsync(expected);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task MergedCellsActAsOneCell(string mode)
    {
        var sample = await OpenAsync("merged-cells", mode);

        await sample.Cell(1, 1).ClickAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");
        var anchor = await SamplePage.RectAsync(sample.Cell(1, 1));
        var frame = await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-active"));
        Assert.Equal(anchor[2] + 1, frame[2]);

        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B3");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B5");

        await sample.Cell(6, 2).ClickAsync();
        await sample.Keyboard.PressAsync("ArrowDown");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A8");
        await sample.Keyboard.PressAsync("ArrowDown");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A9");
        await sample.Keyboard.PressAsync("ArrowRight");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B9");

        await sample.Keyboard.PressAsync("Shift+ArrowUp");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A8:D11");

        await sample.Cell(0, 0).ClickAsync(new() { Position = new() { X = 400, Y = 10 } });
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A1");

        await sample.Cell(8, 1).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.PressAsync("Alt+Enter");
        await sample.Keyboard.TypeAsync("Added");
        Assert.Equal((await SamplePage.RectAsync(sample.Cell(8, 1)))[3] - 1, (await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-sink")))[3]);
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(8, 1)).ToHaveTextAsync("Delivery: one week after the order\nValid for 30 days\nAdded");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task InputAssistFeaturesWork(string mode)
    {
        var sample = await OpenAsync("input-assist", mode);

        await sample.Cell(1, 1).ClickAsync();
        await Expect(sample.Note).ToBeVisibleAsync();
        await Expect(sample.Note).ToContainTextAsync("The year can be omitted");
        var cell = await SamplePage.RectAsync(sample.Cell(1, 1));
        Assert.True((await SamplePage.RectAsync(sample.Note))[1] >= cell[1] + cell[3]);

        await sample.Keyboard.TypeAsync("1105");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync($"11/5/{DateTime.Now.Year}");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: D2");
        await Expect(sample.Note).ToContainTextAsync("Alt+Down opens the list");
        await sample.Keyboard.PressAsync("Tab");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B3");
        await sample.Keyboard.PressAsync("Tab");
        await sample.Keyboard.PressAsync("Tab");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");

        await sample.Cell(4, 3).ClickAsync();
        await sample.Keyboard.PressAsync("Tab");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A6");

        await Expect(sample.Changed).ToHaveTextAsync("Changed cells: B2");
        await Expect(sample.Page.Locator(".mussel-sheet-changed")).ToHaveCountAsync(1);
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Mark as saved" }).ClickAsync();
        await Expect(sample.Changed).ToHaveTextAsync("Changed cells: none");
        await Expect(sample.Page.Locator(".mussel-sheet-changed")).ToHaveCountAsync(0);
        await Expect(sample.Note).ToBeHiddenAsync();
    }

    [Fact]
    public async Task AnInputMessageGoesWhereThereIsMoreRoomAndStaysClearOfTheFrozenRows()
    {
        var sample = await OpenWithMessagesAsync();
        await ChooseAsync(sample, "Height", "240px");
        await ChooseAsync(sample, "FrozenRows", "3");
        await Expect(sample.Page.Locator(".mussel-sheet-top .mussel-sheet-row")).ToHaveCountAsync(3);
        await sample.Page.AddStyleTagAsync(new() { Content = ":where(.mussel-sheet) * { box-sizing: content-box; }" });
        await sample.Cell(3, 1).ClickAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B4");

        var result = await sample.Page.EvaluateAsync<string[]>(
            """
            () => {
                const root = document.querySelector('.mussel-sheet');
                const [view, note, frozen] = ['viewport', 'note', 'top'].map(x => root.querySelector(`.mussel-sheet-${x}`));
                const press = key => document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
                const place = () => {
                    const active = root.querySelector('.mussel-sheet-active');
                    const [cell, message, area] = [active, note, view].map(x => x.getBoundingClientRect());
                    const inFrozen = !!active.closest('.mussel-sheet-pane-ts, .mussel-sheet-pane-t');
                    const top = inFrozen ? area.top + 24 : frozen.getBoundingClientRect().bottom;
                    const short = note.scrollHeight > note.clientHeight && getComputedStyle(note).overflowY === 'hidden';
                    const side = message.top >= cell.bottom ? 'below' : message.bottom <= cell.top && message.top >= top - 0.5 ? 'above' : 'covered';
                    return side + (short || message.bottom > area.top + view.clientHeight ? ', cut' : '');
                };
                const walk = (key, count) => Array.from({ length: count }, () => {
                    press(key);
                    return place();
                });
                const resize = height => view.style.height = `${height}px`;
                const result = { down: walk('ArrowDown', 6), up: walk('ArrowUp', 6) };
                resize(420);
                result.wide = walk('ArrowDown', 8);
                walk('ArrowUp', 9);
                resize(130);
                view.scrollTop = 200;
                result.frozen = [...walk('ArrowUp', 1), ...walk('ArrowDown', 1), view.scrollTop > 0];
                resize(160);
                result.low = walk('ArrowDown', 4);
                resize(100);
                result.narrow = walk('ArrowDown', 2);
                return Object.entries(result).map(([name, places]) => `${name}: ${places.join(' | ')}`);
            }
            """);

        string[] expected =
        [
            "down: below | below, cut | above, cut | above | above | above",
            "up: above | above, cut | below, cut | below | below | below",
            "wide: below | below | below | below | below | below | below | below",
            "frozen: below, cut | above, cut | true",
            "low: below, cut | above, cut | above, cut | above, cut",
            "narrow: below, cut | below, cut"
        ];
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task MessagesStayInsideTheRightEdgeAndClearOfTheFrozenColumns()
    {
        const string note = ".mussel-sheet-note";
        var sample = await OpenWithMessagesAsync();

        await sample.Cell(1, 4).ClickAsync();
        await WaitForPlaceAsync(note, "at the cell");

        await ChooseAsync(sample, "Height", "240px");
        await Expect(sample.Page.Locator(".mussel-sheet")).ToHaveCSSAsync("height", "240px");
        await sample.Cell(1, 4).ClickAsync();
        await WaitForPlaceAsync(note, "at the right edge");
        await sample.Keyboard.TypeAsync("abc");
        await sample.Keyboard.PressAsync("Enter");
        await WaitForPlaceAsync(".mussel-sheet-tip", "at the right edge");
        await sample.Keyboard.PressAsync("Escape");
        await sample.Cell(1, 1).ClickAsync();
        await WaitForPlaceAsync(note, "at the cell");

        await ChooseAsync(sample, "FrozenColumns", "2");
        await Expect(sample.Page.Locator(".mussel-sheet-pane-l .mussel-sheet-active")).ToHaveCountAsync(1);
        await sample.Page.EvaluateAsync("() => { document.querySelector('.mussel-sheet').style.width = '400px'; }");
        await sample.Cell(1, 3).ClickAsync();
        await WaitForPlaceAsync(note, "beside the frozen columns");
        await sample.Cell(1, 1).ClickAsync();
        await WaitForPlaceAsync(note, "at the right edge");

        Task WaitForPlaceAsync(string selector, string place) =>
            sample.Page.WaitForFunctionAsync(
                """
                ([selector, place]) => {
                    const rect = name => document.querySelector(name).getBoundingClientRect();
                    const message = rect(selector);
                    const right = rect('.mussel-sheet-viewport').left + document.querySelector('.mussel-sheet-viewport').clientWidth;
                    const near = (a, b) => Math.abs(a - b) <= 1;
                    const at = near(message.left, rect('.mussel-sheet-active').left) ? 'at the cell'
                        : near(message.right, right) ? 'at the right edge'
                        : near(message.left, rect(".mussel-sheet-row[data-r='1'] .mussel-sheet-cell[data-c='1']").right) ? 'beside the frozen columns' : '';
                    return at === place;
                }
                """,
                new[] { selector, place },
                new() { Timeout = 5000 });
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task EnterAndTabPassOverTheNotesWhileArrowsAndClicksStopThere(string mode)
    {
        var sample = await OpenAsync("input-assist", mode);

        await sample.Cell(2, 3).ClickAsync();
        await sample.Keyboard.TypeAsync("123456");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");
        await Expect(sample.Cell(2, 3)).ToHaveTextAsync("123456");

        await sample.Cell(4, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Tab");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A6");
        await sample.Keyboard.PressAsync("Shift+Tab");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B5");
        await sample.Keyboard.TypeAsync("Taxi");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A6");

        await sample.Keyboard.PressAsync("ArrowUp");
        await sample.Keyboard.PressAsync("ArrowRight");
        await sample.Keyboard.PressAsync("ArrowRight");
        await sample.Keyboard.PressAsync("ArrowRight");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: D5");

        await sample.Cell(5, 3).ClickAsync();
        await sample.Keyboard.TypeAsync("Receipt");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(5, 3)).ToHaveTextAsync("Receipt");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A7");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task EnterAndTabFollowTheMoveOrderAndGoBackTheSameWay(string mode)
    {
        var sample = await OpenAsync("input-assist", mode);
        string[] path = ["A5", "C5", "B5", "A6", "C6", "B6", "A7"];

        foreach (var key in new[] { "Tab", "Enter" })
        {
            await sample.Cell(4, 0).ClickAsync();
            foreach (var cell in path.Skip(1))
            {
                await sample.Keyboard.PressAsync(key);
                await Expect(sample.ActiveCell).ToHaveTextAsync($"Active cell: {cell}");
            }

            foreach (var cell in path.Reverse().Skip(1))
            {
                await sample.Keyboard.PressAsync($"Shift+{key}");
                await Expect(sample.ActiveCell).ToHaveTextAsync($"Active cell: {cell}");
            }

            await sample.Cell(1, 5).ClickAsync();
            foreach (var (press, cell) in new[] { (key, "F3"), (key, "F2"), ($"Shift+{key}", "F3"), ($"Shift+{key}", "F2") })
            {
                await sample.Keyboard.PressAsync(press);
                await Expect(sample.ActiveCell).ToHaveTextAsync($"Active cell: {cell}");
            }
        }

        await sample.Cell(4, 0).ClickAsync();
        await sample.Keyboard.TypeAsync("1105");
        await sample.Keyboard.PressAsync("Tab");
        await sample.Keyboard.TypeAsync("1200");
        await sample.Keyboard.PressAsync("Tab");
        await sample.Keyboard.TypeAsync("Taxi");
        await sample.Keyboard.PressAsync("Enter");
        await sample.Keyboard.TypeAsync("1106");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(4, 0)).ToHaveTextAsync($"11/5/{DateTime.Now.Year}");
        await Expect(sample.Cell(4, 2)).ToHaveTextAsync("1,200");
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("Taxi");
        await Expect(sample.Cell(5, 0)).ToHaveTextAsync($"11/6/{DateTime.Now.Year}");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C6");
    }

    [Fact]
    public async Task ACompositionStartedRightAfterEnterStaysInTheNextCellOfTheMoveOrder()
    {
        var sample = await OpenAsync("input-assist", "server");
        var sink = sample.Page.Locator(".mussel-sheet-sink");
        var cdp = await sample.Page.Context.NewCDPSessionAsync(sample.Page);

        await sample.Cell(4, 2).ClickAsync();
        await cdp.SendAsync("Input.imeSetComposition", new Dictionary<string, object> { ["text"] = "１２", ["selectionStart"] = 2, ["selectionEnd"] = 2 });
        await cdp.SendAsync("Input.insertText", new Dictionary<string, object> { ["text"] = "１２" });
        await sample.Page.WaitForTimeoutAsync(200);
        await sample.Keyboard.PressAsync("Enter");
        await cdp.SendAsync("Input.imeSetComposition", new Dictionary<string, object> { ["text"] = "にほん", ["selectionStart"] = 3, ["selectionEnd"] = 3 });
        await Expect(sample.Cell(4, 2)).ToHaveTextAsync("12");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B5");
        await Expect(sink).ToHaveValueAsync("にほん");

        await cdp.SendAsync("Input.insertText", new Dictionary<string, object> { ["text"] = "日本" });
        await sample.Page.WaitForTimeoutAsync(200);
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("日本");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A6");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TypingTheLastDigitMovesOnWhileACompositionAPasteAndEditingWaitForEnter(string mode)
    {
        var sample = await OpenAsync("japanese-form", mode);
        var sink = sample.Page.Locator(".mussel-sheet-sink");
        var cdp = await sample.Page.Context.NewCDPSessionAsync(sample.Page);

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("1000002");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: E2");
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("100-0002");

        await sample.Cell(8, 3).ClickAsync();
        await sample.Keyboard.TypeAsync("12");
        await Expect(sink).ToHaveValueAsync("12");
        await sample.Keyboard.TypeAsync("0");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: E9");
        await Expect(sample.Cell(8, 3)).ToHaveTextAsync("120");
        await Expect(sample.Cell(8, 5)).ToHaveTextAsync("54,000");

        await sample.Cell(9, 3).ClickAsync();
        await cdp.SendAsync("Input.imeSetComposition", new Dictionary<string, object> { ["text"] = "１２３", ["selectionStart"] = 3, ["selectionEnd"] = 3 });
        await cdp.SendAsync("Input.insertText", new Dictionary<string, object> { ["text"] = "１２３" });
        await sample.Page.WaitForTimeoutAsync(200);
        await Expect(sink).ToHaveValueAsync("１２３");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: D10");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(9, 3)).ToHaveTextAsync("123");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: D11");

        await sample.Keyboard.TypeAsync("1");
        await sample.DispatchClipboardAsync("paste", "23");
        await Expect(sink).ToHaveValueAsync("123");
        await sample.Keyboard.PressAsync("Escape");

        await sample.Cell(8, 3).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.PressAsync("Backspace");
        await sample.Keyboard.TypeAsync("5");
        await sample.Page.WaitForTimeoutAsync(200);
        await Expect(sink).ToHaveValueAsync("125");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: D9");
        await sample.Keyboard.TypeAsync("4");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Page.Locator(".mussel-sheet-tip")).ToHaveTextAsync("Enter 3 digits or fewer.");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task EnterWalksThroughEachTwoRowRecordAndMovesOnToTheNextRecord(string mode)
    {
        var sample = await OpenAsync("two-row-details", mode);

        await sample.Cell(2, 1).ClickAsync();
        foreach (var expected in new[] { "B4", "C3", "C4", "B5", "B6", "C5", "C6", "B7" })
        {
            await sample.Keyboard.PressAsync("Enter");
            await Expect(sample.ActiveCell).ToHaveTextAsync($"Active cell: {expected}");
        }

        foreach (var expected in new[] { "C6", "C5", "B6", "B5", "C4" })
        {
            await sample.Keyboard.PressAsync("Shift+Enter");
            await Expect(sample.ActiveCell).ToHaveTextAsync($"Active cell: {expected}");
        }

        foreach (var expected in new[] { "B5", "C5", "B6" })
        {
            await sample.Keyboard.PressAsync("Tab");
            await Expect(sample.ActiveCell).ToHaveTextAsync($"Active cell: {expected}");
        }

        await sample.Cell(11, 2).ClickAsync();
        await sample.Keyboard.TypeAsync("300");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(11, 2)).ToHaveTextAsync("300");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C12");
        await sample.Keyboard.PressAsync("Tab");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C12");
        await sample.Keyboard.PressAsync("ArrowUp");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C11");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task EnterGoesDownTheLeftColumnOfTheJapaneseFormAndThenDownTheRightColumn(string mode)
    {
        var sample = await OpenAsync("japanese-form", mode);

        await sample.Cell(1, 1).ClickAsync();
        foreach (var expected in new[] { "B3", "B4", "E2", "E3", "E4", "B5", "B6" })
        {
            await sample.Keyboard.PressAsync("Enter");
            await Expect(sample.ActiveCell).ToHaveTextAsync($"Active cell: {expected}");
        }

        foreach (var expected in new[] { "B5", "E4", "E3", "E2", "B4", "B3", "B2" })
        {
            await sample.Keyboard.PressAsync("Shift+Enter");
            await Expect(sample.ActiveCell).ToHaveTextAsync($"Active cell: {expected}");
        }

        await sample.Cell(4, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+Tab");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: E4");
        await sample.Cell(1, 4).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B4");
        await sample.Keyboard.PressAsync("Tab");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: E2");
    }

    [Fact]
    public async Task ActiveFrameIsDrawnOverTheHeaderLines()
    {
        var sample = await OpenAsync("form", "server");

        await sample.Cell(0, 1).ClickAsync();
        var frame = await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-active"));
        Assert.Equal([frame[0], frame[1], frame[2], 1], await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-pane-ts > .mussel-sheet-cap")));

        await sample.Cell(3, 0).ClickAsync();
        frame = await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-active"));
        Assert.Equal([frame[0], frame[1], 1, frame[3]], await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-pane-l > .mussel-sheet-cap")));

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("abc");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Page.Locator(".mussel-sheet-sink.mussel-sheet-invalid")).ToBeVisibleAsync();
        frame = await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-active"));
        Assert.Equal([frame[0] + 1, frame[1] + 1, frame[2] - 2, frame[3] - 2], await SamplePage.RectAsync(sample.Page.Locator(".mussel-sheet-sink")));
        await Expect(sample.Page.Locator(".mussel-sheet-pane-ts > .mussel-sheet-cap")).ToHaveClassAsync("mussel-sheet-cap mussel-sheet-invalid");
    }

    [Fact]
    public async Task RegisteredKeysAndMenuItemsWork()
    {
        var sample = await OpenAsync("customization", "server");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("F4");
        await Expect(sample.Page.Locator(".mussel-sheet-sink.mussel-sheet-editing")).ToBeVisibleAsync();
        await sample.Keyboard.PressAsync("Escape");

        await SamplePage.RightClickAsync(sample.Cell(4, 2));
        var item = sample.Page.Locator(".mussel-sheet-menu-item[data-name='log-selection']");
        await Expect(item).ToHaveTextAsync("Log the selection");
        await item.ClickAsync();
        await Expect(sample.Log.First).ToHaveTextAsync("Menu item log-selection: C5");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task JapaneseFormReadsJapaneseInput(string mode)
    {
        var sample = await OpenAsync("japanese-form", mode);

        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("令和8年11月5日");
        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("R7.11.5");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("令和7年11月5日");

        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("12月25日");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync($"{DateTime.Now.Year}/12/25");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("1000002");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("100-0002");

        await sample.Cell(4, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("ひらがな");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("ヒラガナ");

        await Expect(sample.Cell(13, 5)).ToHaveTextAsync("10,500");
        await Expect(sample.Cell(14, 5)).ToHaveTextAsync("1,050");
        await Expect(sample.Cell(15, 5)).ToHaveTextAsync("11,550");
        await sample.Cell(8, 3).ClickAsync();
        await sample.Keyboard.TypeAsync("20");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(15, 5)).ToHaveTextAsync("16,500");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task JapaneseFormCreatesAPdf(string mode)
    {
        var sample = await OpenAsync("japanese-form", mode);

        await sample.Cell(8, 3).ClickAsync();
        await sample.Keyboard.TypeAsync("20");

        // Focus moves to the button, so the typed value is committed before the PDF is made
        var sent = sample.Page.WaitForRequestAsync("**/api/reports/invoice");
        var download = await sample.Page.RunAndWaitForDownloadAsync(() => sample.Page.GetByRole(AriaRole.Button, new() { Name = "PDF を作成" }).ClickAsync());
        var json = (await sent.ConfigureAwait(true)).PostData;

        Assert.Equal("請求書.pdf", download.SuggestedFilename);
        Assert.Contains("\"Quantity\":\"20\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Total\":\"16,500\"", json, StringComparison.Ordinal);
        Assert.Contains("\"InvoiceDate\":\"\\u4EE4\\u548C8\\u5E7411\\u67085\\u65E5\"", json, StringComparison.OrdinalIgnoreCase);

        var pdf = await File.ReadAllBytesAsync(await download.PathAsync(), TestContext.Current.CancellationToken);
        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
        await Expect(sample.Log.First).ToHaveTextAsync("PDF を作成しました");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task LocalizationSwitchesTheLanguage(string mode)
    {
        var sample = await OpenAsync("localization", mode);
        var culture = sample.Page.Locator(".sample-culture");

        await Expect(culture).ToContainTextAsync("Culture: en-US / UI culture: en-US / Sheet.Culture: en-US");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("11/5/2026");
        await SamplePage.RightClickAsync(sample.Cell(1, 1));
        await Expect(sample.MenuItem("copy")).ToContainTextAsync("Copy");
        await sample.Keyboard.PressAsync("Escape");

        await sample.Page.GetByRole(AriaRole.Link, new() { Name = "日本語" }).ClickAsync();
        await Expect(culture).ToContainTextAsync("Culture: ja-JP / UI culture: ja-JP / Sheet.Culture: ja-JP");
        await sample.WaitForSheetAsync();
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("2026/11/05");
        await SamplePage.RightClickAsync(sample.Cell(1, 1));
        await Expect(sample.MenuItem("copy")).ToContainTextAsync("コピー");
        await sample.Keyboard.PressAsync("Escape");

        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("abc");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Page.Locator(".mussel-sheet-tip")).ToHaveTextAsync("数値を入力してください");
        await sample.Keyboard.PressAsync("Escape");

        await sample.Page.GetByRole(AriaRole.Link, new() { Name = "English" }).ClickAsync();
        await Expect(culture).ToContainTextAsync("Culture: en-US");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("11/5/2026");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task MonthNamesAndTimeFormsAreReadInEitherLanguage(string mode)
    {
        var sample = await OpenAsync("localization", mode);
        var tip = sample.Page.Locator(".mussel-sheet-tip");

        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("5 Nov 2025");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("11/5/2025");
        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("3:30 PM");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("15:30");

        await sample.Page.GetByRole(AriaRole.Link, new() { Name = "日本語" }).ClickAsync();
        await Expect(sample.Page.Locator(".sample-culture")).ToContainTextAsync("Culture: ja-JP");
        await sample.WaitForSheetAsync();
        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("Nov 6, 2025");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("2025/11/06");
        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("12時30分");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("12:30");

        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("31 Feb 2025");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(tip).ToHaveTextAsync("日付を yyyy/MM/dd の形で入力してください");
        await sample.Keyboard.PressAsync("Escape");
        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("13:30 PM");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(tip).ToHaveTextAsync("時刻を HH:mm の形で入力してください");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("2025/11/06");
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("12:30");
    }

    [Fact]
    public async Task SheetDesignRoundTrips()
    {
        var sample = await OpenAsync("save-and-load", "server");
        var model = sample.Page.Locator(".sample-model");
        var rebuild = sample.Page.GetByRole(AriaRole.Button, new() { Name = "Load from the JSON" });

        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Save the design as JSON" }).ClickAsync();
        await Expect(model).ToContainTextAsync("\"kind\": \"number\"");
        await Expect(model).ToContainTextAsync("\"validator\": \"QuantityLimit\"");
        await Expect(model).ToContainTextAsync("\"function\": \"Amount\"");
        await Expect(model).ToContainTextAsync("\"frozenRows\": 3");

        await sample.RecordCallsAsync();
        await rebuild.ClickAsync();
        await sample.WaitForCallAsync("OnActiveCellChangedAsync");
        await Expect(sample.Page.Locator(".mussel-sheet-top .mussel-sheet-row")).ToHaveCountAsync(3);
        await Expect(sample.Cell(3, 0)).ToHaveTextAsync(string.Empty);
        await Expect(sample.Cell(2, 0)).ToHaveTextAsync("Item");
        await Expect(sample.Cell(6, 3)).ToHaveTextAsync("$0");
        await Expect(sample.Cell(6, 3)).ToHaveAttributeAsync("data-ro", "1");
        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("3");
        await sample.Keyboard.PressAsync("Tab");
        await sample.Keyboard.TypeAsync("150");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(3, 3)).ToHaveTextAsync("450");
        await Expect(sample.Cell(6, 3)).ToHaveTextAsync("$450");

        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Save with the values" }).ClickAsync();
        await Expect(model).ToContainTextAsync("\"type\": \"number\"");
        await rebuild.ClickAsync();
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("3");
        await Expect(sample.Cell(6, 3)).ToHaveTextAsync("$450");
    }

    [Fact]
    public async Task ThemeVariablesChangeTheColors()
    {
        var sample = await OpenAsync("form", "server");
        var cell = sample.Cell(3, 0);
        await Expect(cell).ToHaveCSSAsync("color", "rgb(31, 35, 40)");
        await Expect(cell).ToHaveCSSAsync("background-color", "rgb(255, 255, 255)");

        await sample.Page.AddStyleTagAsync(new() { Content = "body { --mussel-primary-text: rgb(1, 2, 3); } .mussel-sheet { --mussel-sheet-cell-bg: rgb(4, 5, 6); }" });
        await Expect(cell).ToHaveCSSAsync("color", "rgb(1, 2, 3)");
        await Expect(cell).ToHaveCSSAsync("background-color", "rgb(4, 5, 6)");
    }

    [Fact]
    public async Task TheDarkClassOnAContainerSwitchesToTheDarkValues()
    {
        var sample = await OpenAsync("form", "server");
        var cell = sample.Cell(3, 0);
        await sample.Page.AddStyleTagAsync(new() { Content = ":root { --mussel-primary-text: rgb(1, 2, 3); }" });
        await sample.Page.EvaluateAsync("document.body.classList.add('mussel-dark')");
        await Expect(cell).ToHaveCSSAsync("color", "rgb(240, 239, 236)");
        await Expect(cell).ToHaveCSSAsync("background-color", "rgb(31, 31, 29)");
        await Expect(sample.Page.Locator(".mussel-sheet").First).ToHaveCSSAsync("color-scheme", "dark");

        await sample.Page.AddStyleTagAsync(new() { Content = ".mussel-dark .mussel-sheet { --mussel-sheet-cell-bg: rgb(4, 5, 6); }" });
        await Expect(cell).ToHaveCSSAsync("background-color", "rgb(4, 5, 6)");
    }

    [Fact]
    public async Task ActiveTextAndUnfocusedSelectionFollowTheTheme()
    {
        var sample = await OpenAsync("theme", "server");
        var selection = sample.Page.Locator(".mussel-sheet-selection").First;
        var selected = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-cal-day.mussel-sheet-selected");
        var mark = "() => getComputedStyle(document.querySelector('.mussel-sheet-cb.mussel-sheet-on'), '::after').borderRightColor";

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Page.EvaluateAsync("document.activeElement.blur()");
        Assert.Equal("rgb(255, 255, 255)", await sample.Page.EvaluateAsync<string>(mark));
        await Expect(selection).ToHaveCSSAsync("background-color", "rgba(110, 119, 129, 0.12)");

        await sample.Page.EvaluateAsync("document.body.classList.add('mussel-dark')");
        Assert.Equal("rgb(31, 31, 29)", await sample.Page.EvaluateAsync<string>(mark));
        await Expect(selection).ToHaveCSSAsync("background-color", "rgba(142, 140, 134, 0.16)");

        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(selected).ToHaveCSSAsync("color", "rgb(31, 31, 29)");
    }

    [Fact]
    public async Task ComputedCellsWork()
    {
        var sample = await OpenAsync("computed-cells", "server");

        await Expect(sample.Cell(3, 3)).ToHaveTextAsync("1,200");
        await Expect(sample.Cell(6, 3)).ToHaveTextAsync("2,800");
        await Expect(sample.Cell(7, 3)).ToHaveTextAsync("3,080");
        await Expect(sample.Cell(1, 3)).ToHaveTextAsync("2");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("100");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(3, 3)).ToHaveTextAsync("12,000");
        await Expect(sample.Cell(7, 3)).ToHaveTextAsync("14,960");

        await sample.Cell(0, 3).ClickAsync();
        await sample.Keyboard.TypeAsync("2");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(4, 3)).ToHaveTextAsync("3,200");
        await Expect(sample.Cell(7, 3)).ToHaveTextAsync("29,920");

        await sample.Cell(5, 0).ClickAsync();
        await sample.Keyboard.TypeAsync("Eraser");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(1, 3)).ToHaveTextAsync("3");
        await Expect(sample.Cell(3, 3)).ToHaveAttributeAsync("data-ro", "1");
    }

    [Fact]
    public async Task EnterOnReadOnlyCellDoesNotAddRows()
    {
        var sample = await OpenAsync("computed-cells", "server");

        await sample.Cell(3, 3).ClickAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: D4");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: D4");

        await sample.Cell(5, 2).ClickAsync();
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C7");
        await Expect(sample.Cell(7, 2)).ToHaveTextAsync("Subtotal");
        await Expect(sample.Log).ToHaveCountAsync(1);
        await Expect(sample.Log.First).ToHaveTextAsync("Insert 1 row(s) at row 7");
    }

    [Fact]
    public async Task CellCallbacksWork()
    {
        var sample = await OpenAsync("callbacks", "server");

        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("$12,800");
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("Approved");
        await Expect(sample.Cell(4, 1)).ToHaveCSSAsync("color", "rgb(198, 40, 40)");

        // Amount is rounded and code upper-cased before the rule is checked (JS only checks the type)
        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("1234.5");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("$1,235");
        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("ab-12");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("AB-12");

        await sample.Cell(7, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("3");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(7, 1)).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(sample.Log.First).ToHaveTextAsync("B8 Input: 4 → 3 (error: Enter an even number.)");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ACorrectionBackToTheShownTextKeepsShowingIt(string mode)
    {
        var sample = await OpenAsync("callbacks", mode);

        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("ab-001");
        await sample.Keyboard.PressAsync("Enter");
        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("12800.4");
        await sample.Keyboard.PressAsync("Enter");
        await sample.Cell(7, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("6");
        await sample.Keyboard.PressAsync("Enter");

        await Expect(sample.Log.First).ToHaveTextAsync("B8 Input: 4 → 6");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("AB-001");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("$12,800");
    }

    [Fact]
    public async Task FormatDecorationsWork()
    {
        var sample = await OpenAsync("formatting", "server");

        await Expect(sample.Cell(0, 0)).ToHaveCSSAsync("font-size", "20px");
        await Expect(sample.Cell(6, 0)).ToHaveCSSAsync("text-decoration-line", "line-through");
        await Expect(sample.Cell(8, 1)).ToHaveCSSAsync("font-style", "italic");
        await Expect(sample.Cell(4, 0)).ToHaveCSSAsync("padding-left", "17px");

        var sink = sample.Page.Locator(".mussel-sheet-sink");
        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("Trip");
        await Expect(sink).ToHaveCSSAsync("font-size", "16px");
        await Expect(sink).ToHaveCSSAsync("font-weight", "600");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(sink).ToHaveCSSAsync("font-size", "13px");
    }

    [Fact]
    public async Task FillHandleWorks()
    {
        var sample = await OpenAsync("fill-handle", "server");
        var handle = sample.Page.Locator(".mussel-sheet-fill");

        await sample.Cell(1, 1).ClickAsync();
        await handle.DblClickAsync();
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("11/4/2026");
        await Expect(sample.Cell(11, 1)).ToHaveTextAsync("11/13/2026");

        await sample.Cell(1, 2).ClickAsync();
        await handle.HoverAsync();
        await sample.Page.Mouse.DownAsync();
        await sample.Cell(3, 2).HoverAsync();
        await sample.Page.Mouse.UpAsync();
        await Expect(sample.Cell(2, 2)).ToHaveTextAsync("Round 2");
        await Expect(sample.Cell(3, 2)).ToHaveTextAsync("Round 3");

        await sample.Cell(1, 4).ClickAsync();
        await sample.Cell(2, 4).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });
        await handle.HoverAsync();
        await sample.Page.Mouse.DownAsync();
        await sample.Cell(4, 4).HoverAsync();
        await sample.Page.Mouse.UpAsync();
        await Expect(sample.Cell(3, 4)).ToHaveTextAsync("30");
        await Expect(sample.Cell(4, 4)).ToHaveTextAsync("40");
        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.Cell(4, 4)).ToHaveTextAsync(string.Empty);
    }

    [Fact]
    public async Task TheAppGoesOnWithTheDaysOfAFill()
    {
        var sample = await OpenAsync("fill-handle", "server");
        var handle = sample.Page.Locator(".mussel-sheet-fill");

        await sample.Cell(1, 6).ClickAsync();
        await handle.HoverAsync();
        await sample.Page.Mouse.DownAsync();
        await sample.Cell(4, 6).HoverAsync();
        await sample.Page.Mouse.UpAsync();

        await Expect(sample.Cell(2, 6)).ToHaveTextAsync("Wed");
        await Expect(sample.Cell(3, 6)).ToHaveTextAsync("Thu");
        await Expect(sample.Cell(4, 6)).ToHaveTextAsync("Fri");
    }

    [Fact]
    public async Task AFillReleasedWhileAnUndoWaitsIsDropped()
    {
        var sample = await OpenAsync("fill-handle", "server");
        var handle = sample.Page.Locator(".mussel-sheet-fill");
        await sample.Cell(1, 5).ClickAsync();
        await sample.Keyboard.TypeAsync("Jones");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(1, 5)).ToHaveTextAsync("Jones");
        await sample.HoldCommitsAsync("UndoFromScriptAsync");
        await sample.RecordCallsAsync();

        await sample.Cell(1, 2).ClickAsync();
        await handle.HoverAsync();
        await sample.Page.Mouse.DownAsync();
        await sample.Cell(3, 2).HoverAsync();
        await sample.Keyboard.PressAsync("Control+z");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Page.Mouse.UpAsync();
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Cell(1, 5)).ToHaveTextAsync("Smith");
        await Expect(sample.Page.Locator(".mussel-sheet-layer[data-mode='ready']")).ToHaveCountAsync(1);
        Assert.DoesNotContain("AutoFillAsync", await sample.CallsAsync());
        await Expect(sample.Cell(2, 2)).ToHaveTextAsync(string.Empty);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task CellsDraggedWhileTheWheelScrollsTheSheetAreSelectedUpToThePointer(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);
        var from = await SamplePage.RectAsync(sample.Cell(2, 1));
        var to = await SamplePage.RectAsync(sample.Cell(6, 1));
        var x = to[0] + (to[2] / 2f);
        var y = to[1] + (to[3] / 2f);

        await sample.Page.Mouse.MoveAsync(from[0] + (from[2] / 2f), from[1] + (from[3] / 2f));
        await sample.Page.Mouse.DownAsync();
        await sample.Page.Mouse.MoveAsync(x, y, new() { Steps = 8 });
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B3:B7");

        await sample.Page.Mouse.WheelAsync(0, 200);
        await sample.Page.WaitForFunctionAsync("() => document.querySelector('.mussel-sheet-viewport').scrollTop >= 199.5");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B3:B15");

        await sample.Page.Mouse.UpAsync();
        Assert.True(await CoversAsync(sample, ".mussel-sheet-selection", x, y));
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B3:B15");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AFillDraggedWhileTheWheelScrollsTheSheetReachesThePointer(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);
        var to = await SamplePage.RectAsync(sample.Cell(6, 1));
        var x = to[0] + (to[2] / 2f);
        var y = to[1] + (to[3] / 2f);

        await sample.Cell(2, 1).ClickAsync();
        await sample.Page.Locator(".mussel-sheet-fill").HoverAsync();
        await sample.Page.Mouse.DownAsync();
        await sample.Page.Mouse.MoveAsync(x, y, new() { Steps = 8 });
        Assert.True(await CoversAsync(sample, ".mussel-sheet-fill-range", x, y));

        await sample.Page.Mouse.WheelAsync(0, 200);
        await sample.Page.WaitForFunctionAsync("() => document.querySelector('.mussel-sheet-viewport').scrollTop >= 199.5");
        await sample.Page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        Assert.True(await CoversAsync(sample, ".mussel-sheet-fill-range", x, y));

        await sample.Page.Mouse.UpAsync();
        await Expect(sample.Cell(14, 1)).ToHaveTextAsync("3");
        await Expect(sample.Cell(15, 1)).ToHaveTextAsync("16");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AFillDraggedAsTheAppInsertsARowStartsFromItsCell(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Cell(4, 1).ClickAsync();
        await sample.Cell(11, 1).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });
        await sample.Keyboard.PressAsync("Delete");
        await Expect(sample.Cell(11, 1)).ToHaveTextAsync(string.Empty);

        await DragFillAsync(sample, 3, 6);
        await sample.PressButtonAsync("Insert at row 2");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B5");
        await sample.Page.WaitForFunctionAsync(
            """
            () => {
                const top = selector => Math.round(document.querySelector(selector).getBoundingClientRect().top);
                return top('.mussel-sheet-fill-range:not([hidden])') === top(".mussel-sheet-row[data-r='4'] .mussel-sheet-cell[data-c='1']") - 1;
            }
            """,
            null,
            new() { Timeout = 5000 });
        await sample.Page.Mouse.UpAsync();

        await Expect(sample.Cell(6, 1)).ToHaveTextAsync("4");
        await Expect(sample.Cell(5, 1)).ToHaveTextAsync("4");
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("4");
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("3");
        await Expect(sample.Cell(7, 1)).ToHaveTextAsync(string.Empty);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AFillDraggedFromACellTheAppRemovesFillsNothing(string mode)
    {
        var sample = await OpenAsync("playground", mode);

        await DragFillAsync(sample, 0, 2);
        await Expect(sample.FillRange).ToHaveCountAsync(1);
        await sample.PressButtonAsync("Delete the first row");
        await Expect(sample.FillRange).ToHaveCountAsync(0);
        await sample.Page.Mouse.UpAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.PressAsync("ArrowDown");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");
        await Expect(sample.Cell(0, 1)).ToHaveTextAsync("2");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("3");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("4");
    }

    [Theory]
    [InlineData("both", "3,1 1,3", 1)]
    [InlineData("vertical", "3,1 2,1", 1)]
    [InlineData("horizontal", "1,2 1,3", 0)]
    public async Task TheFillHandleGoesOnlyInTheAllowedDirection(string direction, string expected, int doubleClicks)
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(8, ["text", "text", "text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            direction => {
                const { root, controller, callsOf } = window.script;
                controller.setOptions({ fillDirection: direction });
                controller.select({ r: 1, c: 1 }, { r: 1, c: 1 });
                const box = controller.content.getBoundingClientRect();
                const at = (r, c) => ({ clientX: box.left + 40 + c * 100 + 50, clientY: box.top + 24 + r * 24 + 12 });
                const targets = [[3, 2], [2, 3]].map(([r, c]) => {
                    controller.handle.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0, buttons: 1 }));
                    window.dispatchEvent(new MouseEvent('mousemove', { buttons: 1, ...at(r, c) }));
                    const target = controller.drag.target;
                    controller.endDrag();
                    return `${target.bottom},${target.right}`;
                });
                controller.handle.dispatchEvent(new MouseEvent('dblclick', { bubbles: true, cancelable: true }));
                return `${targets.join(' ')}|${callsOf('AutoFillDownAsync').length}`;
            }
            """,
            direction);

        Assert.Equal($"{expected}|{doubleClicks}", result);
    }

    [Fact]
    public async Task TheActiveCellLeavesTheRowsAndColumnsThatTheAppHides()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["custom", "text", "text"], "wait");

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { root, controller, map, sink, answer, callsOf } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const press = key => sink.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
                const hide = (rows, cols = []) => controller.setMap({
                    ...map(5),
                    customRowHeights: rows.flatMap(r => [r, 0]),
                    columnWidths: [0, 1, 2].map(c => cols.includes(c) ? 0 : 100),
                    hiddenRows: rows.flatMap(r => [r, r]),
                    hiddenColumns: cols.flatMap(c => [c, c]),
                });
                const at = () => `${controller.row},${controller.col}`;
                const range = () => {
                    const { top, left, bottom, right } = controller.selectionRange();
                    return `${top},${left},${bottom},${right}`;
                };
                const run = async (row, col, act) => {
                    hide([]);
                    controller.moveTo(row, col);
                    await act();
                    return `${at()} ${controller.state}`;
                };
                const result = {
                    row: await run(1, 1, () => hide([1, 2])),
                    last: await run(4, 1, () => hide([3, 4])),
                    column: await run(1, 2, () => hide([], [2])),
                    all: await run(1, 1, () => { hide([0, 1, 2, 3, 4]); hide([0]); }),
                    inserted: await run(1, 1, () => {
                        controller.setMap({ ...map(6), customRowHeights: [0, 1, 2, 3, 4, 5].flatMap(r => [r, 0]) }, [{ axis: 'row', index: 0, count: 1 }]);
                        hide([]);
                    }),
                };

                hide([]);
                controller.select({ r: 1, c: 1 }, { r: 3, c: 2 });
                hide([1]);
                result.selected = `${at()} ${range()}`;
                hide([1, 2, 3]);
                result.lost = `${at()} ${range()}`;

                result.typed = await run(1, 1, () => {
                    controller.startInput('x');
                    hide([1]);
                });
                result.sent = callsOf('CommitAsync').length;

                result.waiting = await run(1, 1, async () => {
                    controller.startInput('x');
                    press('Enter');
                    hide([1, 2]);
                    press('ArrowRight');
                    answer('CommitAsync', { ok: true });
                    await settle();
                });

                result.custom = await run(1, 0, async () => {
                    controller.openCustom();
                    hide([1]);
                    answer('OpenCustomEditorAsync', false);
                    await settle();
                });
                result.canceled = await run(1, 0, async () => {
                    controller.openCustom();
                    answer('OpenCustomEditorAsync', true);
                    await settle();
                    controller.showCustom(root.appendChild(document.createElement('div')));
                    hide([1]);
                    controller.cancelCustom();
                });
                return JSON.stringify(result);
            }
            """);

        Assert.Equal("""{"row":"3,1 ready","last":"2,1 ready","column":"1,1 ready","all":"1,1 ready","inserted":"2,1 ready","selected":"2,1 1,1,3,2","lost":"4,1 4,1,4,1","typed":"2,1 ready","sent":0,"waiting":"3,2 ready","custom":"2,0 ready","canceled":"2,0 ready"}""", result);
    }

    [Fact]
    public async Task HidingRowsAndColumnsAsksForTheSelectedOnesAndTheKeysAfterItWait()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text", "text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { root, controller, map, sink, answer, callsOf } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const press = key => sink.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
                const hidden = { ...map(5), customRowHeights: [2, 0], hiddenRows: [2, 2], columnWidths: [100, 0, 100], hiddenColumns: [1, 1] };
                const calls = () => callsOf('HideAsync').map(x => x.slice(0, 4).join(' '));
                const sent = async act => {
                    const before = calls().length;
                    act();
                    const added = calls().slice(before).join('|');
                    answer('HideAsync', null);
                    await settle();
                    return added;
                };
                const readyKeys = { F6: 'hideRows', F7: 'unhideRows', F8: 'hideColumns', F9: 'unhideColumns' };
                const keys = async () => {
                    const results = [];
                    for (const key of Object.keys(readyKeys)) {
                        results.push(await sent(() => press(key)));
                    }
                    return results;
                };

                controller.setOptions({ readyKeys });
                controller.setMap(hidden);
                controller.select({ r: 1, c: 0 }, { r: 3, c: 2 });
                const off = await keys();
                controller.setOptions({ allowHideRows: true, allowHideColumns: true });
                const on = await keys();
                controller.select({ r: 0, c: 0 }, { r: 4, c: 0 });
                const every = await keys();
                controller.select({ r: 3, c: 2 }, { r: 3, c: 2 });
                const none = await keys();

                controller.setMap(map(5));
                controller.moveTo(1, 0);
                press('F6');
                const held = controller.state;
                press('ArrowRight');
                press('ArrowDown');
                controller.setMap({ ...map(5), customRowHeights: [1, 0], hiddenRows: [1, 1] });
                answer('HideAsync', null);
                await settle();
                const queued = [held, controller.state, `${controller.row},${controller.col}`];

                press('F6');
                controller.setMap({ ...map(5), customRowHeights: [1, 0, 3, 0], hiddenRows: [1, 1, 3, 3] });
                answer('HideAsync', null);
                await settle();
                queued.push(`${controller.row},${controller.col}`);

                controller.setOptions({ editingKeys: { F6: 'hideRows' } });
                controller.startInput('x');
                press('F6');
                const typing = [controller.state, calls().length];
                return JSON.stringify({ off, on, every, none, queued, typing, total: calls().length });
            }
            """);

        Assert.Equal("""{"off":["","","",""],"on":["row 1 3 true","row 1 3 false","","col 0 2 false"],"every":["","row 0 4 false","col 0 0 true",""],"none":["row 3 3 true","","col 2 2 true",""],"queued":["committing","ready","3,1","4,1"],"typing":["input",9],"total":9}""", result);
    }

    [Fact]
    public async Task TheSelectionGoesOverHiddenRowsAndColumnsAndIsDrawnOnlyWhereTheyShow()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(7, ["text", "text", "text", "text", "text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, map, sink, answer } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const press = (key, { shift = false, ctrl = false } = {}) => sink.dispatchEvent(new KeyboardEvent('keydown', { key, shiftKey: shift, ctrlKey: ctrl, bubbles: true, cancelable: true }));
                const hide = (rows, cols = [], other = {}) => controller.setMap({
                    ...map(7),
                    customRowHeights: rows.flatMap(r => [r, 0]),
                    columnWidths: [0, 1, 2, 3, 4, 5].map(c => cols.includes(c) ? 0 : 100),
                    hiddenRows: rows.flatMap(r => [r, r]),
                    hiddenColumns: cols.flatMap(c => [c, c]),
                    ...other,
                });
                const cell = (r, c) => ({ r, c });
                const text = ({ top, left, bottom, right }) => `${top},${left},${bottom},${right}`;
                const range = () => text(controller.selectionRange());
                const at = () => `${controller.row},${controller.col}`;
                const shown = elements => Object.keys(elements).filter(x => !elements[x].hidden).join(' ');
                const extend = (from, to, key) => {
                    controller.select(from, to);
                    press(key, { shift: true });
                    return range();
                };
                const result = {};

                hide([0], [0]);
                controller.moveTo(3, 2);
                press('Home', { ctrl: true });
                result.home = at();
                result.caps = [controller.capTop.hidden, controller.capLeft.hidden];

                hide([1]);
                controller.moveTo(5, 3);
                controller.select(cell(1, 1), cell(1, 1));
                result.selected = [`${at()} ${range()}`];
                controller.select(cell(1, 1), cell(3, 1));
                result.selected.push(`${at()} ${range()}`);

                hide([]);
                result.edges = [];
                for (const [to, key, edge] of [[cell(2, 1), 'ArrowRight', [0, 2]], [cell(1, 2), 'ArrowDown', [4, 0]]]) {
                    controller.select(cell(1, 1), to);
                    press(key, { shift: true, ctrl: true });
                    answer('FindEdgeAsync', edge);
                    await settle();
                    result.edges.push(range());
                }

                hide([1, 4], [1, 4], { merges: [2, 2, 3, 3] });
                result.merge = ['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].map(key => extend(cell(2, 2), cell(2, 2), key));
                hide([3], [0, 5]);
                result.ends = ['Home', 'End'].map(key => extend(cell(5, 2), cell(5, 2), key));
                result.back = extend(cell(1, 1), cell(3, 1), 'ArrowUp');

                controller.setOptions({ frozenRows: 2 });
                hide([0, 1]);
                controller.select(cell(0, 0), cell(3, 0));
                controller.placeFillRange({ top: 0, left: 0, bottom: 4, right: 0 });
                result.drawn = [shown(controller.selections), shown(controller.fillRanges)];
                controller.placeFillRange(null);
                hide([]);
                controller.copied = { top: 3, left: 0, bottom: 3, right: 1 };
                hide([3]);
                result.copied = shown(controller.copyRanges);
                controller.copied = null;
                controller.decorLayers.t = controller.layer.appendChild(document.createElement('div'));
                hide([2]);
                controller.select(cell(1, 0), cell(2, 0));
                result.handle = controller.handle.parentElement === controller.decorLayers.t;

                controller.setOptions({ frozenRows: 0 });
                hide([2], [], { merges: [2, 2, 3, 3] });
                controller.select(cell(2, 2), cell(5, 3));
                result.hole = controller.selections.main.style.clipPath !== '';

                hide([0], [0], { headerHeight: 0, rowHeaderWidth: 0 });
                controller.moveTo(1, 1);
                result.inside = ['mussel-sheet-edge-t', 'mussel-sheet-edge-l'].map(x => sink.classList.contains(x));
                return JSON.stringify(result);
            }
            """);

        Assert.Equal("""{"home":"1,1","caps":[false,false],"selected":["2,1 2,1,2,1","2,1 1,1,3,1"],"edges":["1,1,2,2","1,1,4,2"],"merge":["0,2,3,3","2,2,5,3","2,0,3,3","2,2,3,5"],"ends":["5,1,5,2","5,2,5,4"],"back":"1,1,1,1","drawn":["main","main"],"copied":"","handle":true,"hole":true,"inside":[true,true]}""", result);
    }

    [Fact]
    public async Task KeysNextToHiddenRowsAndColumnsKeepTheRowTheColumnAndTheSelection()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(6, ["text", "text", "text", "text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            () => {
                const { controller, map, sink } = window.script;
                const press = (key, shiftKey = false) => sink.dispatchEvent(new KeyboardEvent('keydown', { key, shiftKey, bubbles: true, cancelable: true }));
                const hide = (rows, cols, merges = []) => controller.setMap({
                    ...map(6),
                    customRowHeights: rows.flatMap(r => [r, 0]),
                    columnWidths: [0, 1, 2, 3, 4].map(c => cols.includes(c) ? 0 : 100),
                    hiddenRows: rows.flatMap(r => [r, r]),
                    hiddenColumns: cols.flatMap(c => [c, c]),
                    merges,
                });
                const at = () => `${controller.row},${controller.col}`;
                const range = () => {
                    const { top, left, bottom, right } = controller.selectionRange();
                    return `${top},${left},${bottom},${right}`;
                };
                const extend = (kind, index, keys) => keys.map(key => {
                    controller.selectHeader({ kind, index }, false);
                    press(key, true);
                    return range();
                });
                const result = {};

                hide([], [0], [1, 0, 4, 0]);
                controller.moveTo(4, 3);
                press('Home');
                result.home = at();

                result.tab = [[[1], [1, 0, 2, 0], 1], [[1], [1, 1, 2, 1], 2]].map(([rows, merge, row]) => {
                    hide(rows, [], merge);
                    controller.moveTo(row, 0);
                    press('Tab');
                    press('Tab');
                    press('Enter');
                    return at();
                });

                hide([4, 5], [3, 4]);
                result.column = extend('column', 1, ['ArrowDown', 'PageDown', 'ArrowUp', 'ArrowRight']);
                result.row = extend('row', 1, ['ArrowRight', 'End', 'ArrowLeft', 'ArrowDown']);
                hide([0], [0]);
                controller.select({ r: 5, c: 4 }, { r: 0, c: 0 });
                result.start = ['ArrowUp', 'ArrowLeft', 'PageUp', 'Home'].map(key => {
                    press(key, true);
                    return range();
                });
                return JSON.stringify(result);
            }
            """);

        Assert.Equal("""{"home":"4,1","tab":["3,0","3,0"],"column":["0,1,5,1","0,1,5,1","0,1,2,1","0,1,5,2"],"row":["1,0,1,4","1,0,1,4","1,0,1,1","1,0,2,4"],"start":["0,0,5,4","0,0,5,4","0,0,5,4","0,0,5,4"]}""", result);
    }

    [Fact]
    public async Task HidingEveryRowEndsADragAndHidesTheMarks()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            () => {
                const { controller, map, callsOf } = window.script;
                const hide = rows => controller.setMap({ ...map(5), customRowHeights: rows.flatMap(r => [r, 0]), hiddenRows: rows.flatMap(r => [r, r]) });
                const every = [0, 1, 2, 3, 4];
                const box = controller.content.getBoundingClientRect();
                const mouse = (type, y) => window.dispatchEvent(new MouseEvent(type, { buttons: 1, clientX: box.left + 60, clientY: box.top + y }));
                const shown = elements => Object.values(elements).filter(x => !x.hidden).length;
                const result = {};

                controller.select({ r: 0, c: 0 }, { r: 2, c: 1 });
                controller.copied = { top: 0, left: 0, bottom: 2, right: 1 };
                controller.placeCopyRange();
                result.before = [shown(controller.selections), shown(controller.copyRanges)];
                hide(every);
                result.after = [shown(controller.selections), shown(controller.copyRanges), controller.handle.hidden];
                hide([]);
                result.back = [shown(controller.selections), shown(controller.copyRanges)];

                controller.moveTo(1, 0);
                controller.handle.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0, buttons: 1 }));
                mouse('mousemove', 24 + 24 * 3 + 12);
                hide(every);
                result.fill = [controller.drag, shown(controller.fillRanges)];
                mouse('mousemove', 24 + 24 * 4 + 12);
                mouse('mouseup', 24 + 24 * 4 + 12);
                result.fills = callsOf('AutoFillAsync').length;

                hide([]);
                controller.startDrag('cells');
                hide(every);
                mouse('mousemove', 24 + 12);
                hide([]);
                const { top, left, bottom, right } = controller.selectionRange();
                result.cells = [controller.drag, `${top},${left},${bottom},${right}`];
                return JSON.stringify(result);
            }
            """);

        Assert.Equal("""{"before":[1,1],"after":[0,0,true],"back":[1,1],"fill":[null,0],"fills":0,"cells":[null,"1,0,1,0"]}""", result);
    }

    [Fact]
    public async Task HidingTheRowWhoseEdgeIsDraggedEndsTheDrag()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            () => {
                const { controller, map, callsOf } = window.script;
                const drag = (axis, other) => {
                    controller.setMap(map(5));
                    controller.onEdgeDown({ axis, index: 1 }, { clientX: 100, clientY: 100 });
                    controller.drag.x = 130;
                    controller.drag.y = 130;
                    controller.dragSize();
                    const during = [controller.map.rowTops[2], controller.map.colLefts[2]];
                    controller.setMap({ ...map(5), ...other });
                    return [during, [controller.map.rowTops[2], controller.map.colLefts[2]], controller.drag, controller.sizeStyle.textContent];
                };
                return JSON.stringify([
                    drag('row', { customRowHeights: [1, 0], hiddenRows: [1, 1] }),
                    drag('col', { columnWidths: [100, 0], hiddenColumns: [1, 1] }),
                    drag('row', { customRowHeights: [3, 0], hiddenRows: [3, 3] }).slice(0, 2),
                    callsOf('ResizeAsync').length,
                ]);
            }
            """);

        Assert.Equal("""[[[78,200],[24,200],null,""],[[48,230],[48,100],null,""],[[78,200],[78,200]],0]""", result);
    }

    [Fact]
    public async Task DraggingAcrossHiddenRowsSelectsAndFillsThem()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(6, ["text", "text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            () => {
                const { controller, map } = window.script;
                controller.setMap({ ...map(6), customRowHeights: [2, 0, 3, 0], hiddenRows: [2, 3], columnWidths: [100, 0, 100], hiddenColumns: [1, 1] });
                controller.moveTo(1, 0);
                const box = controller.content.getBoundingClientRect();
                const drag = () => {
                    controller.handle.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0, buttons: 1 }));
                    const targets = [[40 + 50, 24 + 24 * 2 + 12], [40 + 150, 24 + 24 + 12]].map(([x, y]) => {
                        window.dispatchEvent(new MouseEvent('mousemove', { buttons: 1, clientX: box.left + x, clientY: box.top + y }));
                        const { top, left, bottom, right } = controller.drag.target;
                        return `${top},${left},${bottom},${right}`;
                    });
                    controller.endDrag();
                    return targets;
                };
                const result = { fill: drag() };

                controller.setMap({ ...map(6), customRowHeights: [5, 0], hiddenRows: [5, 5], columnWidths: [100, 100, 0], hiddenColumns: [2, 2] });
                const past = { clientX: box.left + 1000, clientY: box.top + 1000 };
                controller.startDrag('cells');
                window.dispatchEvent(new MouseEvent('mousemove', { buttons: 1, ...past }));
                controller.endDrag();
                const { top, left, bottom, right } = controller.selectionRange();
                result.cells = `${top},${left},${bottom},${right}`;

                controller.moveTo(1, 1);
                controller.handle.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0, buttons: 1 }));
                window.dispatchEvent(new MouseEvent('mousemove', { buttons: 1, clientX: box.left + 40 + 150, clientY: past.clientY }));
                result.past = controller.drag.target.bottom;
                controller.endDrag();
                return JSON.stringify(result);
            }
            """);

        Assert.Equal("""{"fill":["1,0,4,0","1,0,1,2"],"cells":"1,0,4,1","past":4}""", result);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TheMenuHidesAndUnhidesRowsAndColumnsThatOneUndoTakesBack(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Page.GetByLabel("AllowHideColumns, AllowHideRows").CheckAsync();

        await sample.RowHeader(1).ClickAsync();
        await sample.RowHeader(2).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });
        await SamplePage.RightClickAsync(sample.RowHeader(2));
        await sample.MenuItem("hideRows").ClickAsync();
        await Expect(sample.RowHeader(1)).ToBeHiddenAsync();
        await Expect(sample.RowHeader(2)).ToBeHiddenAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A4");
        await Expect(sample.RowHeader(0)).ToHaveCSSAsync("border-bottom-style", "double");
        await sample.Keyboard.TypeAsync("typed");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(3, 0)).ToHaveTextAsync("typed");

        await sample.RowHeader(0).ClickAsync();
        await sample.RowHeader(3).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });
        await SamplePage.RightClickAsync(sample.RowHeader(3));
        await sample.MenuItem("unhideRows").ClickAsync();
        await Expect(sample.RowHeader(1)).ToBeVisibleAsync();
        await Expect(sample.RowHeader(0)).Not.ToHaveCSSAsync("border-bottom-style", "double");
        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.RowHeader(1)).ToBeHiddenAsync();
        await sample.Keyboard.PressAsync("Control+y");
        await Expect(sample.RowHeader(1)).ToBeVisibleAsync();

        await SamplePage.RightClickAsync(sample.ColumnHeader(1));
        await sample.MenuItem("hideColumns").ClickAsync();
        await Expect(sample.ColumnHeader(1)).ToBeHiddenAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C1");
        await Expect(sample.ColumnHeader(0)).ToHaveCSSAsync("border-right-style", "double");
        await sample.Keyboard.PressAsync("ArrowLeft");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A1");
        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.ColumnHeader(1)).ToBeVisibleAsync();
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TheNumberOfTheRowBelowAHiddenFirstRowStaysWhereItWas(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Page.GetByLabel("AllowHideColumns, AllowHideRows").CheckAsync();
        var before = await TextTopAsync(sample.RowHeader(1));
        await sample.RowHeader(0).ClickAsync();
        await SamplePage.RightClickAsync(sample.RowHeader(0));
        await sample.MenuItem("hideRows").ClickAsync();
        await Expect(sample.RowHeader(1)).ToHaveCSSAsync("border-top-style", "double");

        Assert.Equal(before, await TextTopAsync(sample.RowHeader(1)));

        static Task<double> TextTopAsync(ILocator header) => header.EvaluateAsync<double>(
            """
            element => {
                const text = document.createRange();
                text.selectNodeContents(element);
                return text.getBoundingClientRect().top - element.getBoundingClientRect().top;
            }
            """);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task KeysTypedAsRowsAreHiddenGoToTheCellThatShows(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Page.GetByLabel("AllowHideColumns, AllowHideRows").CheckAsync();
        await sample.HoldCommitsAsync("HideAsync");
        await sample.RowHeader(1).ClickAsync();
        await SamplePage.RightClickAsync(sample.RowHeader(1));
        await sample.MenuItem("hideRows").ClickAsync();
        await sample.Keyboard.TypeAsync("typed");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Cell(2, 0)).ToHaveTextAsync("typed");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A4");
        await Expect(sample.Cell(1, 0)).ToHaveTextAsync("Item 2");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ACopyAcrossHiddenRowsKeepsTheirValues(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Page.GetByLabel("AllowHideColumns, AllowHideRows").CheckAsync();
        await sample.RowHeader(1).ClickAsync();
        await SamplePage.RightClickAsync(sample.RowHeader(1));
        await sample.MenuItem("hideRows").ClickAsync();
        await Expect(sample.RowHeader(1)).ToBeHiddenAsync();

        await sample.Cell(0, 0).ClickAsync();
        await sample.Cell(2, 1).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });

        Assert.Equal("Item 1\t1\r\nItem 2\t2\r\nItem 3\t3\r\n", await sample.DispatchClipboardAsync("copy", null));
    }

    [Fact]
    public async Task AFillDragKeepsTheCellsThatAreLeftAndEndsWithTheSheet()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(8, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            () => {
                const { controller, map } = window.script;
                const drag = (shifts, generation) => {
                    controller.setMap(map(8), [], generation);
                    controller.select({ r: 2, c: 0 }, { r: 4, c: 1 });
                    controller.startDrag('fill');
                    controller.drag.source = controller.fillSource();
                    controller.setMap(map(8), shifts, generation);
                    const { top, left, bottom, right } = controller.drag?.source ?? {};
                    controller.endDrag();
                    return [top, left, bottom, right];
                };
                const replace = () => {
                    controller.startDrag('fill');
                    controller.drag.source = controller.fillSource();
                    controller.setMap(map(8), [], 2);
                    return controller.drag;
                };
                return JSON.stringify({
                    still: drag([], 1),
                    rows: drag([{ axis: 'row', index: 0, count: 2 }], 1),
                    columns: drag([{ axis: 'col', index: 0, count: 1 }], 1),
                    inside: drag([{ axis: 'row', index: 3, count: 1 }], 1),
                    part: drag([{ axis: 'row', index: 3, count: -4 }], 1),
                    both: drag([{ axis: 'row', index: 0, count: 1 }, { axis: 'row', index: 0, count: -3 }], 1),
                    replaced: replace(),
                });
            }
            """);

        Assert.Equal("""{"still":[2,0,4,1],"rows":[4,0,6,1],"columns":[2,1,4,2],"inside":[2,0,5,1],"part":[2,0,2,1],"both":[0,0,2,1],"replaced":null}""", result);
    }

    [Fact]
    public async Task CellsDraggedWhileThePageScrollsAreSelectedUpToThePointer()
    {
        var sample = await OpenAsync("large-sheets", "server");
        await sample.Page.EvaluateAsync("() => { const spacer = document.createElement('div'); spacer.style.width = '1px'; spacer.style.height = '3000px'; document.body.appendChild(spacer); }");
        var from = await SamplePage.RectAsync(sample.Cell(2, 1));
        var to = await SamplePage.RectAsync(sample.Cell(6, 1));
        var x = to[0] + (to[2] / 2f);
        var y = to[1] + (to[3] / 2f);

        await sample.Page.Mouse.MoveAsync(from[0] + (from[2] / 2f), from[1] + (from[3] / 2f));
        await sample.Page.Mouse.DownAsync();
        await sample.Page.Mouse.MoveAsync(x, y, new() { Steps = 8 });
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B3:B7");

        await sample.Page.EvaluateAsync("by => window.scrollBy(0, by)", 100);
        await sample.Page.WaitForFunctionAsync("by => window.scrollY >= by - 0.5", 100);
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B3:B11");

        await sample.Page.Mouse.UpAsync();
        Assert.True(await CoversAsync(sample, ".mussel-sheet-selection", x, y));
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B3:B11");
    }

    [Fact]
    public async Task ObjectBindingWorks()
    {
        var sample = await OpenAsync("object-binding", "server");
        var model = sample.Page.Locator(".sample-model");

        await Expect(sample.Cell(3, 0)).ToHaveTextAsync("Notebook");
        await Expect(sample.Cell(6, 3)).ToHaveTextAsync("2,800");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("5");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(3, 3)).ToHaveTextAsync("600");
        await Expect(sample.Cell(6, 3)).ToHaveTextAsync("2,200");
        await Expect(model).ToContainTextAsync("1. Notebook / Quantity 5 / Unit price 120 / Amount 600");

        await sample.Cell(5, 0).ClickAsync();
        await sample.Keyboard.TypeAsync("Eraser");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(model).ToContainTextAsync("Lines: 3");
        await Expect(sample.Cell(1, 3)).ToHaveTextAsync("3");

        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Add a line" }).ClickAsync();
        await Expect(sample.Cell(6, 0)).ToHaveTextAsync("Added line 1");
        await Expect(sample.Cell(7, 2)).ToHaveTextAsync("Total");
        await Expect(sample.Cell(7, 3)).ToHaveTextAsync("2,300");
    }

    [Fact]
    public async Task CustomEditorCommitsTheValue()
    {
        var sample = await OpenAsync("customization", "server");

        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("#1a73e8");
        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await sample.Page.Locator(".custom-color[title='#d93025']").ClickAsync();
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("#d93025");
        await Expect(sample.Log.First).ToHaveTextAsync("B2 Input: #1a73e8 → #d93025");

        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("★★★");
        await sample.Cell(2, 1).DblClickAsync();
        await sample.Page.Locator(".custom-choices").GetByRole(AriaRole.Button, new() { Name = "5" }).ClickAsync();
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("★★★★★");
    }

    [Fact]
    public async Task RegisteredTextReplacesTheBuiltInMessageInJapanese()
    {
        var sample = await OpenAsync("customization", "server");
        await sample.Page.GotoAsync($"{app.BaseAddress}culture/ja-JP?redirect={Uri.EscapeDataString("/customization")}");
        await sample.WaitForSheetAsync();

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.PressAsync("Control+a");
        await sample.Keyboard.PressAsync("Delete");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Page.Locator(".mussel-sheet-tip")).ToHaveTextAsync("このセルは必ず入力してください。");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task APdfThatCannotBeMadeIsLoggedOnOneLine(string mode)
    {
        var sample = await OpenAsync("japanese-form", mode);
        await sample.Page.RouteAsync("**/api/reports/invoice", static route => route.AbortAsync());

        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "PDF を作成" }).ClickAsync();

        await Expect(sample.Log.First).ToHaveTextAsync("PDF を作成できませんでした: Failed to fetch");
    }

    [Fact]
    public async Task RegisteredTextReplacesTheBuiltInMessage()
    {
        var sample = await OpenAsync("customization", "server");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.PressAsync("Control+a");
        await sample.Keyboard.PressAsync("Delete");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Page.Locator(".mussel-sheet-tip")).ToHaveTextAsync("This cell is required.");
    }

    [Fact]
    public async Task ThemePageChangesTheColors()
    {
        var sample = await OpenAsync("theme", "server");
        var cell = sample.Cell(0, 1);
        var label = sample.Cell(0, 0);
        await Expect(cell).ToHaveCSSAsync("color", "rgb(31, 35, 40)");
        await Expect(label).ToHaveCSSAsync("background-color", "rgb(238, 242, 247)");

        await sample.Page.GetByRole(AriaRole.Radio, new() { Name = "Shared variables on a container" }).CheckAsync();
        await Expect(cell).ToHaveCSSAsync("color", "rgb(27, 58, 87)");

        await sample.Page.GetByRole(AriaRole.Radio, new() { Name = "Sheet variables on the sheet" }).CheckAsync();
        await Expect(cell).ToHaveCSSAsync("color", "rgb(31, 35, 40)");
        await Expect(label).ToHaveCSSAsync("background-color", "rgb(207, 232, 214)");

        await sample.Page.GetByRole(AriaRole.Radio, new() { Name = "Dark" }).CheckAsync();
        await Expect(cell).ToHaveCSSAsync("color", "rgb(240, 239, 236)");
        await Expect(cell).ToHaveCSSAsync("background-color", "rgb(31, 31, 29)");
        await Expect(label).ToHaveCSSAsync("background-color", "rgb(44, 44, 42)");
    }

    [Fact]
    public async Task PlaygroundChangesTheSettings()
    {
        var sample = await OpenAsync("playground", "server");

        await Expect(sample.RowHeader(0)).ToBeVisibleAsync();
        await sample.Page.GetByLabel("ShowRowHeaders").UncheckAsync();
        await Expect(sample.RowHeader(0)).ToHaveCountAsync(0);

        var direction = sample.Page.Locator(".mud-input-control.mud-select").Filter(new() { HasText = "MoveAfterReturnDirection" });
        await direction.ClickAsync();
        await sample.Page.Locator(".mud-popover-open .mud-list-item").Filter(new() { HasText = "Right" }).ClickAsync();
        await Expect(direction.Locator("input").First).ToHaveValueAsync("Right");
        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C1");

        var undo = sample.Page.GetByRole(AriaRole.Button, new() { Name = "Undo" });
        await Expect(undo).ToBeEnabledAsync();
        await undo.ClickAsync();
        await Expect(sample.Cell(0, 1)).ToHaveTextAsync("1");
    }

    [Fact]
    public async Task ViewMethodsDriveTheSheet()
    {
        var sample = await OpenAsync("playground", "server");
        var sink = sample.Page.Locator(".mussel-sheet-sink");

        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "SetActiveCellAsync" }).ClickAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C2");

        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "FocusAsync" }).ClickAsync();
        await Expect(sink).ToBeFocusedAsync();

        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "BeginEditAsync" }).ClickAsync();
        await Expect(sample.Page.Locator(".mussel-sheet-sink.mussel-sheet-editing")).ToBeVisibleAsync();
        await Expect(sink).ToHaveValueAsync("200");
        await sink.FillAsync("250");
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "CommitEditAsync" }).ClickAsync();
        await Expect(sample.Cell(1, 2)).ToHaveTextAsync("250");

        await Expect(sample.Log.First).ToHaveTextAsync("C2 Input: 200 → 250");

        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "BeginEditAsync" }).ClickAsync();
        await sink.FillAsync("999");
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "CancelEditAsync" }).ClickAsync();
        await Expect(sample.Page.Locator(".mussel-sheet-sink.mussel-sheet-editing")).ToHaveCountAsync(0);
        await Expect(sink).ToBeFocusedAsync();
        await Expect(sample.Cell(1, 2)).ToHaveTextAsync("250");
        await Expect(sample.Log.First).ToHaveTextAsync("C2 Input: 200 → 250");
    }

    [Fact]
    public async Task AMoveRequestedWhileACommitWaitsIsAppliedAfterIt()
    {
        var sample = await OpenHoldingCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "SetActiveCellAsync" }).ClickAsync();
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Cell(0, 1)).ToHaveTextAsync("7");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C2");
    }

    [Fact]
    public async Task AnEditRequestedWhileACommitWaitsStartsAfterIt()
    {
        var sample = await OpenHoldingCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "SetActiveCellAsync" }).ClickAsync();
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "BeginEditAsync" }).ClickAsync();
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C2");
        await Expect(sample.Page.Locator(".mussel-sheet-sink.mussel-sheet-editing")).ToBeVisibleAsync();
        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("200");
    }

    [Fact]
    public async Task APasteRejectedAfterTheFocusLeftIsStoredWhereTheCellMoved()
    {
        var sample = await OpenRejectingAPasteAsync("Stay");

        await sample.Page.WaitForFunctionAsync("() => window.resent.length === 1");
        Assert.Equal("[3,1]", await sample.Page.EvaluateAsync<string>("() => window.resent[0]"));
        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("5");
    }

    [Fact]
    public async Task APasteRejectedAfterTheFocusLeftIsNotSentAgainToARevertCell()
    {
        var sample = await OpenRejectingAPasteAsync("Revert");

        await Expect(sample.Page.Locator(".mussel-sheet-layer[data-mode='ready']")).ToHaveCountAsync(1);
        Assert.Equal(0, await sample.Page.EvaluateAsync<int>("() => window.resent.length"));
        await Expect(sample.Cell(3, 1)).Not.ToHaveTextAsync("5");
    }

    [Fact]
    public async Task TheUndoAndRedoButtonsSelectTheRowsTheyMove()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.RowHeader(2).ClickAsync();
        await sample.RowHeader(3).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });
        await SamplePage.RightClickAsync(sample.RowHeader(3));
        await sample.MenuItem("deleteRows").ClickAsync();
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "11");

        const string settled = "() => new Promise(resolve => setTimeout(() => resolve(document.querySelector('.sample-selection').textContent), 300))";

        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Undo", Exact = true }).ClickAsync();
        await Expect(sample.Selection).ToHaveTextAsync("Selection: A3:E4");
        Assert.Equal("Selection: A3:E4", await sample.Page.EvaluateAsync<string>(settled));
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Redo", Exact = true }).ClickAsync();
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "11");

        await Expect(sample.Selection).ToHaveTextAsync("Selection: A3:E4");
        Assert.Equal("Selection: A3:E4", await sample.Page.EvaluateAsync<string>(settled));
    }

    [Fact]
    public async Task KeysTypedBeforeAnUndoOfRowsAnswersRunWhereTheUndoSelects()
    {
        var sample = await OpenAsync("playground", "wasm");
        await SamplePage.RightClickAsync(sample.RowHeader(2));
        await sample.MenuItem("deleteRows").ClickAsync();
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "12");
        await Expect(sample.Cell(7, 0)).ToHaveTextAsync("Item 9");
        await sample.Cell(7, 0).ClickAsync();
        await sample.Page.EvaluateAsync(
            """
            () => {
                const proto = DotNet.DotNetObject.prototype;
                const invoke = proto.invokeMethodAsync;
                window.heldUndos = [];
                proto.invokeMethodAsync = function (name, ...args) {
                    const result = invoke.call(this, name, ...args);
                    if (name !== 'UndoFromScriptAsync') {
                        return result;
                    }
                    return new Promise((resolve) => window.heldUndos.push(() => resolve(result)));
                };
            }
            """);

        await sample.Keyboard.PressAsync("Control+z");
        await sample.Page.WaitForFunctionAsync("() => window.heldUndos.length === 1");
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "13");
        await sample.Keyboard.TypeAsync("x");
        await sample.Keyboard.PressAsync("Enter");
        await sample.Page.EvaluateAsync("() => window.heldUndos[0]()");

        await Expect(sample.Cell(2, 0)).ToHaveTextAsync("x");
        await Expect(sample.Cell(7, 0)).ToHaveTextAsync("Item 8");
        await Expect(sample.Cell(8, 0)).ToHaveTextAsync("Item 9");
    }

    [Fact]
    public async Task TheCapsOfTheFrameHideWhenEveryRowIsGone()
    {
        var sample = await OpenAsync("playground", "wasm");
        var caps = sample.Page.Locator(".mussel-sheet-cap:not([hidden])");
        await sample.Cell(0, 0).ClickAsync();
        await Expect(caps).Not.ToHaveCountAsync(0);

        var delete = sample.Page.GetByRole(AriaRole.Button, new() { Name = "Delete the first row" });
        for (var i = 0; i < 12; i++)
        {
            await delete.ClickAsync();
        }

        await Expect(sample.Page.Locator(".mussel-sheet-row")).ToHaveCountAsync(0);
        await Expect(caps).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task KeysAndCallsWhileACommitWaitsRunInTheOrderTheyCame()
    {
        var sample = await OpenHoldingCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "SetActiveCellAsync" }).ClickAsync();
        await sample.Page.Locator(".mussel-sheet-sink").FocusAsync();
        await sample.Keyboard.TypeAsync("5");
        await sample.Keyboard.PressAsync("Enter");
        await sample.ReleaseCommitAsync(0);
        await sample.WaitForHeldCommitsAsync(2);
        await sample.ReleaseCommitAsync(1);

        await Expect(sample.Cell(1, 2)).ToHaveTextAsync("5");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("2");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C3");
    }

    [Fact]
    public async Task EditingRightAfterACommitStartsFromTheCommittedText()
    {
        var sample = await OpenAsync("playground", "wasm");
        await sample.HoldCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.PressAsync("ArrowUp");
        await sample.Keyboard.PressAsync("F2");
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Page.Locator(".mussel-sheet-sink.mussel-sheet-editing")).ToBeVisibleAsync();
        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("7");
    }

    [Fact]
    public async Task CopyingRightAfterACommitCopiesTheCommittedText()
    {
        var sample = await OpenAsync("playground", "wasm");
        await sample.FakeAsyncClipboardAsync();
        await sample.HoldCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.PressAsync("ArrowUp");
        await sample.DispatchClipboardAsync("copy", null);
        await sample.ReleaseCommitAsync(0);

        await sample.WaitForClipboardAsync("7");
    }

    [Fact]
    public async Task KeysTypedWhileACutWritesTheClipboardRunAfterTheCut()
    {
        var sample = await OpenAsync("playground", "wasm");
        await sample.FakeAsyncClipboardAsync();
        await sample.HoldCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.DispatchClipboardAsync("cut", null);
        await sample.Keyboard.TypeAsync("5");
        await sample.Keyboard.PressAsync("Enter");
        await sample.ReleaseCommitAsync(0);
        await sample.WaitForHeldCommitsAsync(2);
        await sample.ReleaseCommitAsync(1);

        await sample.WaitForClipboardAsync("2");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("5");
    }

    [Fact]
    public async Task ACutTheClipboardRefusesKeepsTheCell()
    {
        var sample = await OpenAsync("playground", "wasm");
        await sample.FakeAsyncClipboardAsync();
        await sample.HoldCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Page.EvaluateAsync("() => { window.fakeClipboard.denyWrite = true; }");
        await sample.DispatchClipboardAsync("cut", null);
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Page.Locator(".mussel-sheet-layer[data-mode='ready']")).ToBeAttachedAsync();
        await sample.Keyboard.PressAsync("ArrowUp");
        await Expect(sample.Cell(0, 1)).ToHaveTextAsync("7");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("2");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APasteOverTheLimitShowsWhy(bool range)
    {
        var sample = await OpenAsync("playground", "wasm");

        await sample.Cell(0, 0).ClickAsync();
        await sample.Page.EvaluateAsync(
            """
            range => {
                const data = new DataTransfer();
                data.setData('text/plain', 'a'.repeat(16 * 1024 * 1024 + 1) + (range ? '\tb' : ''));
                document.querySelector('.mussel-sheet-sink').dispatchEvent(new ClipboardEvent('paste', { clipboardData: data, bubbles: true, cancelable: true }));
            }
            """,
            range);

        var message = "Text over 16 MiB cannot be entered.";
        if (range)
        {
            await Expect(sample.Page.Locator(".mussel-sheet-tip")).ToHaveTextAsync(message, new() { Timeout = 30_000 });
        }
        else
        {
            await Expect(sample.Cell(0, 0)).ToHaveAttributeAsync("title", message, new() { Timeout = 30_000 });
        }

        await Expect(sample.Cell(0, 0)).ToHaveTextAsync("Item 1");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TypedTextStaysWithItsRowWhenTheAppRemovesALineAbove(string mode)
    {
        var sample = await OpenAsync("object-binding", mode);
        await Expect(sample.Cell(3, 0)).ToHaveTextAsync("Notebook");

        await sample.Cell(4, 1).ClickAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B5");
        await sample.Keyboard.TypeAsync("7");
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Remove the first line" }).EvaluateAsync("button => button.click()");
        await Expect(sample.Cell(3, 0)).ToHaveTextAsync("Ballpoint pen");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B4");
        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("7");
        await sample.Keyboard.PressAsync("Enter");

        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("7");
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync(string.Empty);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TypedTextGoesAwayWithItsRowWhenTheAppRemovesIt(string mode)
    {
        var sample = await OpenAsync("object-binding", mode);
        await Expect(sample.Cell(3, 0)).ToHaveTextAsync("Notebook");
        var next = await sample.Cell(4, 1).TextContentAsync();

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Remove the first line" }).EvaluateAsync("button => button.click()");
        await Expect(sample.Cell(3, 0)).ToHaveTextAsync("Ballpoint pen");
        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync(string.Empty);
        await sample.Keyboard.PressAsync("Enter");

        await Expect(sample.Cell(3, 1)).ToHaveTextAsync(next!);
    }

    [Fact]
    public async Task SheetKeysWhileCSharpAnswersStayWithTheSheet()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.HoldCommitsAsync("FillRightAsync");
        await sample.Page.EvaluateAsync(
            """
            () => {
                window.keys = [];
                window.addEventListener('keydown', e => {
                    if (e.ctrlKey && (e.key !== 'Control')) {
                        window.keys.push(`${e.key}:${e.defaultPrevented}`);
                    }
                });
            }
            """);

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Control+r");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.PressAsync("Control+r");
        await sample.Keyboard.PressAsync("Control+d");
        await sample.Keyboard.PressAsync("Control+:");
        await sample.Keyboard.PressAsync("Control+Space");
        await sample.Keyboard.PressAsync("Control+f");
        await sample.ReleaseCommitAsync(0);

        Assert.Equal(["r:true", "r:true", "d:true", "::true", " :true", "f:false"], await sample.Page.EvaluateAsync<string[]>("() => window.keys"));
    }

    [Fact]
    public async Task KeysTypedWhileTheEditTextIsReadAreKept()
    {
        var sample = await OpenAsync("playground", "wasm");
        await sample.HoldCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.PressAsync("ArrowUp");
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.TypeAsync("8");
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("78");
    }

    [Fact]
    public async Task RepeatedUndosSelectTheCellsOfTheLastUndo()
    {
        var sample = await OpenAsync("playground", "wasm");
        var original = await sample.Cell(0, 1).TextContentAsync() ?? string.Empty;
        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("41");
        await sample.Keyboard.PressAsync("Enter");
        await sample.Cell(4, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("42");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("42");
        await sample.HoldCommitsAsync("UndoFromScriptAsync");

        await sample.Keyboard.PressAsync("Control+z");
        await sample.Keyboard.PressAsync("Control+z");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.ReleaseCommitAsync(0);
        await sample.WaitForHeldCommitsAsync(2);
        await sample.ReleaseCommitAsync(1);

        await Expect(sample.Cell(0, 1)).ToHaveTextAsync(original);
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B1");
    }

    [Fact]
    public async Task EditingKeysTypedWhileACommitWaitsAreReplayed()
    {
        var sample = await OpenHoldingCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("12");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.TypeAsync("34");
        await sample.Keyboard.PressAsync("Backspace");
        await sample.Keyboard.PressAsync("Home");
        await sample.Keyboard.TypeAsync("5");
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("53");
    }

    [Fact]
    public async Task CtrlBackspaceTypedWhileACommitWaitsDeletesOneLetter()
    {
        var sample = await OpenHoldingCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("12");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.TypeAsync("34");
        await sample.Keyboard.PressAsync("Control+Backspace");
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("3");
    }

    [Fact]
    public async Task CtrlHomeAndCtrlEndTypedWhileACommitWaitsGoToTheEndsOfTheText()
    {
        var sample = await OpenHoldingCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("12");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.TypeAsync("34");
        await sample.Keyboard.PressAsync("Control+Home");
        await sample.Keyboard.TypeAsync("5");
        await sample.Keyboard.PressAsync("Control+Shift+End");
        await sample.Keyboard.TypeAsync("6");
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("56");
    }

    [Fact]
    public async Task F2AndTextTypedWhileACommitWaitsAddToTheNextValue()
    {
        var sample = await OpenHoldingCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("12");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.TypeAsync("9");
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("29");
    }

    [Fact]
    public async Task ArrowsReplayedWhileEditingMoveTheCaret()
    {
        var sample = await OpenHoldingCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("12");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.PressAsync("ArrowLeft");
        await sample.Keyboard.TypeAsync("9");
        await sample.ReleaseCommitAsync(0);

        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("92");
    }

    [Fact]
    public async Task ArrowsReplayedWhileEditingMoveOverASurrogatePairAtOnce()
    {
        var sample = await OpenHoldingCommitsAsync();
        await sample.Cell(1, 0).ClickAsync();
        await sample.Keyboard.TypeAsync("a\U00020BB7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.ReleaseCommitAsync(0);
        await Expect(sample.Cell(1, 0)).ToHaveTextAsync("a\U00020BB7");

        await sample.Cell(0, 0).ClickAsync();
        await sample.Keyboard.TypeAsync("12");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(2);
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.PressAsync("ArrowLeft");
        await sample.Keyboard.TypeAsync("9");
        await sample.ReleaseCommitAsync(1);

        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("a9\U00020BB7");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplayedTabAtTheRowEndLeavesTheSheet(bool typed)
    {
        var sample = await OpenHoldingCommitsAsync();
        var rowEnd = sample.Page.Locator(".mud-input-control.mud-select").Filter(new() { HasText = "RowEndMode" });
        await rowEnd.ClickAsync();
        await sample.Page.Locator(".mud-popover-open .mud-list-item").Filter(new() { HasText = "LeaveSheet" }).ClickAsync();
        await Expect(rowEnd.Locator("input").First).ToHaveValueAsync("LeaveSheet");

        await sample.Cell(0, 4).ClickAsync();
        await sample.Keyboard.TypeAsync("11/29");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        if (typed)
        {
            await sample.Keyboard.TypeAsync("11/30");
        }

        await sample.Keyboard.PressAsync("Tab");
        await sample.ReleaseCommitAsync(0);

        await sample.Page.WaitForFunctionAsync("() => !document.activeElement?.closest('.mussel-sheet')", null, new() { Timeout = 5000 });
        if (typed)
        {
            await sample.WaitForHeldCommitsAsync(2);
            await sample.ReleaseCommitAsync(1);
        }
    }

    [Fact]
    public async Task QueuedKeysDoNotCommitACustomCellBeforeItsEditorOpens()
    {
        var sample = await OpenAsync("customization", "server");
        var editor = sample.Page.Locator(".mussel-sheet-custom.mussel-sheet-open");
        await sample.HoldCommitsAsync("PasteRangeAsync");

        await sample.Cell(0, 1).ClickAsync();
        await sample.DispatchClipboardAsync("paste", "x\ty");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.PressAsync("ArrowDown");
        await sample.Keyboard.PressAsync("F2");
        await sample.Keyboard.PressAsync("Enter");
        await sample.ReleaseCommitAsync(0);

        await Expect(editor).ToBeVisibleAsync();
        await sample.Keyboard.PressAsync("Escape");
        await Expect(editor).ToHaveCountAsync(0);
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("#1a73e8");
    }

    [Fact]
    public async Task LongTextDoesNotAskForSuggestions()
    {
        var sample = await OpenAsync("cell-kinds", "server");
        await sample.RecordCallsAsync();

        await sample.Cell(15, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("a");
        await sample.WaitForCallAsync("GetSuggestionsAsync");
        await sample.CallsAsync();
        await sample.Keyboard.InsertTextAsync(new string('a', 5000));
        await sample.Page.WaitForTimeoutAsync(600);

        Assert.DoesNotContain("GetSuggestionsAsync", await sample.CallsAsync());
    }

    [Fact]
    public async Task CopyingWithoutTheAsyncClipboardDuringACommitCopiesTheShownText()
    {
        var sample = await OpenAsync("playground", "wasm");
        await sample.RemoveAsyncClipboardAsync();
        await sample.Cell(0, 2).ClickAsync();
        await sample.Keyboard.TypeAsync("5");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(0, 2)).ToHaveTextAsync("5");
        await sample.HoldCommitsAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await sample.Keyboard.PressAsync("Enter");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.PressAsync("ArrowUp");
        await sample.Keyboard.PressAsync("ArrowRight");

        Assert.Equal("5", await sample.DispatchClipboardAsync("copy", null));
        await sample.ReleaseCommitAsync(0);
    }

    [Fact]
    public async Task ColumnHeadersStopBelowAFixedPageHeader()
    {
        const int appBarHeight = 48;
        const int lastRow = 11;

        var sample = await OpenAsync("playground", "server");
        await sample.Page.SetViewportSizeAsync(1280, 240);

        await sample.Cell(0, 0).ClickAsync();
        for (var i = 0; i < lastRow; i++)
        {
            await sample.Keyboard.PressAsync("ArrowDown");
        }

        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A12");
        var header = await SamplePage.RectAsync(sample.ColumnHeader(0));
        Assert.Equal(appBarHeight, header[1]);

        for (var i = 0; i < lastRow; i++)
        {
            await sample.Keyboard.PressAsync("ArrowUp");
        }

        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A1");
        var cell = await SamplePage.RectAsync(sample.Cell(0, 0));
        Assert.True(cell[1] >= appBarHeight + header[3], $"The cell is at {cell[1]}.");
    }

    [Fact]
    public async Task FocusLeavingTheSheetCommitsTheEdit()
    {
        var sample = await OpenAsync("form", "server");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("9");
        await sample.Page.Locator(".sample-source .mud-expand-panel-header").First.ClickAsync();

        await Expect(sample.Cell(3, 1)).ToHaveTextAsync("9");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B4");
    }

    [Fact]
    public async Task FocusLeavingACustomEditorCommitsAndStaysWhereItWent()
    {
        var sample = await OpenAsync("customization", "server");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("#1a73e8");
        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await Expect(sample.Page.Locator(".custom-choices")).ToBeVisibleAsync();
        var header = sample.Page.Locator(".sample-source .mud-expand-panel-header").First;

        await header.ClickAsync();

        await Expect(sample.Page.Locator(".custom-choices")).ToHaveCountAsync(0);
        await Expect(header).ToBeFocusedAsync();
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("#1a73e8");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ListOpensWithTheKeysAndTheMouse(string mode)
    {
        var sample = await OpenAsync("cell-kinds", mode);
        var cell = sample.Cell(7, 1);
        var popup = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open");
        var items = popup.Locator(".mussel-sheet-item");
        var focused = popup.Locator(".mussel-sheet-item.mussel-sheet-focus");

        await cell.ClickAsync();
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(items).ToHaveTextAsync(["General affairs", "Sales", "Development"]);
        await Expect(focused).ToHaveTextAsync("Sales");
        await sample.Keyboard.PressAsync("ArrowDown");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(cell).ToHaveTextAsync("Development");
        await Expect(popup).ToHaveCountAsync(0);

        await cell.ClickAsync();
        await sample.Page.Locator(".mussel-sheet-drop").ClickAsync();
        await items.Nth(0).HoverAsync();
        await Expect(focused).ToHaveTextAsync("Development");
        await items.Nth(0).ClickAsync();
        await Expect(cell).ToHaveTextAsync("General affairs");

        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(popup).ToBeVisibleAsync();
        await sample.Keyboard.PressAsync("Escape");
        await Expect(popup).ToHaveCountAsync(0);
        await Expect(cell).ToHaveTextAsync("General affairs");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task CalendarPicksADate(string mode)
    {
        var sample = await OpenAsync("cell-kinds", mode);
        var cell = sample.Cell(4, 1);
        var popup = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open");
        var title = popup.Locator(".mussel-sheet-cal-title");

        await cell.ClickAsync();
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(title).ToHaveTextAsync("November 2026");
        await sample.Keyboard.PressAsync("ArrowRight");
        await sample.Keyboard.PressAsync("ArrowDown");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(cell).ToHaveTextAsync("11/10/2026");
        await Expect(popup).ToHaveCountAsync(0);

        await cell.ClickAsync();
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await sample.Keyboard.PressAsync("PageDown");
        await Expect(title).ToHaveTextAsync("December 2026");
        await popup.Locator(".mussel-sheet-cal-prev").ClickAsync();
        await popup.Locator(".mussel-sheet-cal-prev").ClickAsync();
        await Expect(title).ToHaveTextAsync("October 2026");
        await popup.Locator(".mussel-sheet-cal-next").ClickAsync();
        await popup.Locator(".mussel-sheet-cal-day[data-date='2026-11-20']").ClickAsync();
        await Expect(cell).ToHaveTextAsync("11/20/2026");

        // Days before the minimum (1/1/2026) cannot be picked
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        for (var i = 0; i < 10; i++)
        {
            await popup.Locator(".mussel-sheet-cal-prev").ClickAsync();
        }

        var early = popup.Locator(".mussel-sheet-cal-day[data-date='2025-12-31']");
        await Expect(early).ToHaveClassAsync(new Regex("mussel-sheet-disabled"));
        await early.ClickAsync();
        await Expect(popup).ToBeVisibleAsync();

        await popup.Locator(".mussel-sheet-cal-today").ClickAsync();
        await Expect(cell).ToHaveTextAsync(DateTime.Now.ToString("M/d/yyyy", CultureInfo.InvariantCulture));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task AutoCompleteSuggestsWhileTyping(string mode)
    {
        var sample = await OpenAsync("cell-kinds", mode);
        var cell = sample.Cell(15, 1);
        var sink = sample.Page.Locator(".mussel-sheet-sink");
        var items = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-item");
        var focused = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-item.mussel-sheet-focus");

        await cell.ClickAsync();
        await sample.Keyboard.TypeAsync("a");
        await Expect(items).Not.ToHaveCountAsync(0);
        await sample.Keyboard.TypeAsync("l");
        await Expect(items).ToHaveTextAsync(["Alder Logistics", "Fern Chemicals"]);
        await Expect(focused).ToHaveTextAsync("Alder Logistics");
        await Expect(sink).ToHaveValueAsync("Alder Logistics");
        await Expect(sink).ToHaveJSPropertyAsync("selectionStart", 2);
        await Expect(sink).ToHaveJSPropertyAsync("selectionEnd", 15);

        await sample.Keyboard.PressAsync("ArrowDown");
        await Expect(focused).ToHaveTextAsync("Fern Chemicals");
        await Expect(sink).ToHaveValueAsync("al");
        await sample.Keyboard.PressAsync("ArrowUp");
        await Expect(focused).ToHaveTextAsync("Alder Logistics");
        await Expect(sink).ToHaveValueAsync("Alder Logistics");
        await sample.Keyboard.PressAsync("ArrowUp");
        await Expect(focused).ToHaveCountAsync(0);
        await Expect(sink).ToHaveValueAsync("al");
        await sample.Keyboard.PressAsync("ArrowDown");
        await Expect(sink).ToHaveValueAsync("Alder Logistics");
        await sample.Keyboard.PressAsync("Backspace");
        await Expect(sink).ToHaveValueAsync("al");
        await Expect(focused).ToHaveCountAsync(0);
        await sample.Keyboard.TypeAsync("d");
        await Expect(focused).ToHaveTextAsync("Alder Logistics");
        await Expect(sink).ToHaveValueAsync("Alder Logistics");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(cell).ToHaveTextAsync("Alder Logistics");
        await Expect(items).ToHaveCountAsync(0);

        await cell.ClickAsync();
        await sample.Keyboard.TypeAsync("ce");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(cell).ToHaveTextAsync("ce");
    }

    [Fact]
    public async Task AutoCompleteClosesForTextOfWhiteSpaceThatOnlyDotNetTrims()
    {
        var sample = await OpenAsync("cell-kinds", "server");
        var cell = sample.Cell(15, 1);
        var items = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-item");

        await cell.ClickAsync();
        await sample.Keyboard.TypeAsync("a");
        await Expect(items).Not.ToHaveCountAsync(0);
        await sample.Page.Locator(".mussel-sheet-sink").SelectTextAsync();
        await sample.Keyboard.InsertTextAsync("\u0085");

        await Expect(items).ToHaveCountAsync(0);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TheColumnSuggestsItsOtherValuesAndAltDownFromTheCellListsThemAll(string mode)
    {
        var sample = await OpenAsync("input-assist", mode);
        var items = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-item");
        var cell = sample.Cell(6, 1);
        var longText = new string('x', 5000);

        foreach (var (row, description) in new[] { (4, "Train fare"), (5, "Taxi") })
        {
            await sample.Cell(row, 1).ClickAsync();
            await sample.Keyboard.TypeAsync(description);
            await sample.Keyboard.PressAsync("Enter");
            await Expect(sample.Cell(row, 1)).ToHaveTextAsync(description);
        }

        await cell.ClickAsync();
        await sample.DispatchClipboardAsync("paste", longText);
        await Expect(cell).ToHaveTextAsync(longText);
        await sample.Keyboard.TypeAsync("t");
        await Expect(items).ToHaveTextAsync(["Taxi", "Train fare"]);
        await sample.Keyboard.PressAsync("Escape");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(cell).ToHaveTextAsync(longText);

        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(items).ToHaveTextAsync(["Taxi", "Train fare"]);
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(items).ToHaveCountAsync(0);
        await sample.Keyboard.PressAsync("Shift+Home");
        await sample.Keyboard.TypeAsync("ta");
        await Expect(items).ToHaveTextAsync(["Taxi"]);
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(items).ToHaveCountAsync(0);
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(items).ToHaveTextAsync(["Taxi"]);
        await sample.Keyboard.PressAsync("Escape");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(cell).ToHaveTextAsync(longText);
    }

    [Fact]
    public async Task AltDownFromTheCellListsEveryItemOfAnAutoComplete()
    {
        var sample = await OpenAsync("japanese-form", "server");
        var items = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-item");
        var cell = sample.Cell(10, 0);

        await cell.ClickAsync();
        await sample.Keyboard.TypeAsync("ホチキスの針");
        await Expect(items).ToHaveTextAsync(["ホチキスの針"]);
        await sample.Keyboard.PressAsync("Enter");
        await Expect(cell).ToHaveTextAsync("ホチキスの針");

        await cell.ClickAsync();
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(items).ToHaveTextAsync(["コピー用紙(A4)", "コピー用紙(A3)", "ボールペン(黒)", "ボールペン(赤)", "クリアファイル", "ホチキス", "ホチキスの針", "付箋"]);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TypingCompletesAnItemNameAtOnceAndTheKeysChangeOrTakeBackTheRest(string mode)
    {
        var sample = await OpenAsync("japanese-form", mode);
        var sink = sample.Page.Locator(".mussel-sheet-sink");
        var items = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-item");
        var focused = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-item.mussel-sheet-focus");
        var cell = sample.Cell(10, 0);

        await cell.ClickAsync();
        await sample.Keyboard.TypeAsync("ボ");
        await Expect(sink).ToHaveValueAsync("ボールペン(黒)");
        await Expect(sink).ToHaveJSPropertyAsync("selectionStart", 1);
        await Expect(sink).ToHaveJSPropertyAsync("selectionEnd", 8);
        await Expect(items).ToHaveTextAsync(["ボールペン(黒)", "ボールペン(赤)"]);
        await Expect(focused).ToHaveTextAsync("ボールペン(黒)");

        await sample.Keyboard.PressAsync("ArrowDown");
        await Expect(sink).ToHaveValueAsync("ボールペン(赤)");
        await sample.Keyboard.PressAsync("ArrowUp");
        await sample.Keyboard.PressAsync("ArrowUp");
        await Expect(focused).ToHaveCountAsync(0);
        await Expect(sink).ToHaveValueAsync("ボ");
        await sample.Keyboard.PressAsync("ArrowDown");
        await Expect(sink).ToHaveValueAsync("ボールペン(黒)");

        await sample.Keyboard.PressAsync("Backspace");
        await Expect(sink).ToHaveValueAsync("ボ");
        await Expect(focused).ToHaveCountAsync(0);
        await sample.Keyboard.TypeAsync("ー");
        await Expect(sink).ToHaveValueAsync("ボールペン(黒)");
        await sample.Keyboard.PressAsync("Delete");
        await sample.Keyboard.PressAsync("Backspace");
        await sample.Page.WaitForTimeoutAsync(400);
        await Expect(sink).ToHaveValueAsync("ボ");
        await Expect(items).ToHaveTextAsync(["ボールペン(黒)", "ボールペン(赤)"]);
        await Expect(focused).ToHaveCountAsync(0);

        await sample.Keyboard.TypeAsync("ー");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(items).ToHaveCountAsync(0);
        await Expect(sink).ToHaveValueAsync("ボー");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(cell).ToHaveTextAsync(String.Empty);
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A11");

        await sample.Keyboard.TypeAsync("ホチ");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(cell).ToHaveTextAsync("ホチキス");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A12");

        await sample.Keyboard.TypeAsync("ク");
        await sample.Keyboard.PressAsync("ArrowRight");
        await Expect(sample.Cell(11, 0)).ToHaveTextAsync("クリアファイル");
    }

    [Fact]
    public async Task TheMouseOverACandidateShadesItAndEnterCommitsTheHighlightedOne()
    {
        var sample = await OpenAsync("japanese-form", "server");
        var sink = sample.Page.Locator(".mussel-sheet-sink");
        var items = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-item");
        var focused = sample.Page.Locator(".mussel-sheet-popup.mussel-sheet-open .mussel-sheet-item.mussel-sheet-focus");
        var cell = sample.Cell(10, 0);
        Task<string> ShadeAsync() => items.Nth(1).EvaluateAsync<string>("element => getComputedStyle(element).backgroundImage");

        await cell.ClickAsync();
        await sample.Keyboard.TypeAsync("ボ");
        await Expect(items).ToHaveTextAsync(["ボールペン(黒)", "ボールペン(赤)"]);
        var plain = await ShadeAsync();
        await items.Nth(1).HoverAsync();

        await Expect(focused).ToHaveTextAsync("ボールペン(黒)");
        await Expect(sink).ToHaveValueAsync("ボールペン(黒)");
        Assert.Equal("none", plain);
        Assert.NotEqual("none", await ShadeAsync());
        await sample.Keyboard.PressAsync("Enter");
        await Expect(cell).ToHaveTextAsync("ボールペン(黒)");
    }

    [Fact]
    public async Task CompletionWaitsForTheEndOfACompositionAndSkipsAPaste()
    {
        var sample = await OpenAsync("japanese-form", "server");
        var sink = sample.Page.Locator(".mussel-sheet-sink");
        var cdp = await sample.Page.Context.NewCDPSessionAsync(sample.Page);

        await sample.Cell(10, 0).ClickAsync();
        await cdp.SendAsync("Input.imeSetComposition", new Dictionary<string, object> { ["text"] = "ボ", ["selectionStart"] = 1, ["selectionEnd"] = 1 });
        await sample.Page.WaitForTimeoutAsync(400);
        await Expect(sink).ToHaveValueAsync("ボ");
        await cdp.SendAsync("Input.insertText", new Dictionary<string, object> { ["text"] = "ボ" });
        await Expect(sink).ToHaveValueAsync("ボールペン(黒)");
        await sample.Page.WaitForTimeoutAsync(200);
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(10, 0)).ToHaveTextAsync("ボールペン(黒)");

        await sample.Cell(11, 0).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await sample.DispatchClipboardAsync("paste", "ホ");
        await sample.Page.WaitForTimeoutAsync(400);
        await Expect(sink).ToHaveValueAsync("ホ");
    }

    [Theory]
    [InlineData("cancelEdit")]
    [InlineData("setActiveCell")]
    [InlineData("replaceSheet")]
    public async Task CompletionWorksAgainAfterTheAppClosesTheEditDuringAComposition(string close)
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["autocomplete"]);
        var sink = sample.Page.Locator(".script-harness .mussel-sheet-sink");
        var cdp = await sample.Page.Context.NewCDPSessionAsync(sample.Page);
        await sample.Page.EvaluateAsync(
            """
            () => {
                const { controller, map } = window.script;
                const filled = map(5);
                filled.rules[0] = { kind: 'autocomplete', disabled: false, policy: 'stay', items: [{ value: 'ボールペン(黒)', text: 'ボールペン(黒)' }, { value: 'ホチキス', text: 'ホチキス' }] };
                window.script.filled = filled;
                controller.setMap(filled, [], 1);
                controller.moveTo(1, 0);
                controller.focus();
            }
            """);

        await cdp.SendAsync("Input.imeSetComposition", new Dictionary<string, object> { ["text"] = "ぼ", ["selectionStart"] = 1, ["selectionEnd"] = 1 });
        await Expect(sink).ToHaveValueAsync("ぼ");
        await sample.Page.EvaluateAsync(
            """
            close => {
                const { controller, filled } = window.script;
                if (close === 'cancelEdit') {
                    controller.cancelEdit();
                } else if (close === 'setActiveCell') {
                    controller.setActiveCell(2, 0);
                } else {
                    controller.setMap(filled, [], 2);
                }
            }
            """,
            close);
        await sample.Keyboard.TypeAsync("ホ");

        await Expect(sink).ToHaveValueAsync("ホチキス");
    }

    [Theory]
    [InlineData("setActiveCell", 3)]
    [InlineData("cancelEdit", 1)]
    [InlineData("click", 3)]
    public async Task ACompositionCommittedWhileTheEditClosesLeavesNothingForTheNextKey(string close, int row)
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["autocomplete"]);

        var closed = await sample.Page.EvaluateAsync<string>(
            """
            async close => {
                const { controller, sink, map, root } = window.script;
                const filled = map(5);
                filled.rules[0] = { kind: 'autocomplete', disabled: false, policy: 'stay', items: [{ value: 'ボールペン(黒)', text: 'ボールペン(黒)' }, { value: 'ホチキス', text: 'ホチキス' }] };
                controller.setMap(filled, [], 1);
                controller.moveTo(1, 0);
                controller.focus();
                const native = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value');
                const composition = { open: false, committing: false, newest: '' };
                Object.defineProperty(sink, 'value', {
                    configurable: true,
                    get() {
                        return native.get.call(this);
                    },
                    set(value) {
                        if (composition.committing) {
                            composition.newest = value;
                            return;
                        }
                        const committed = native.get.call(this);
                        if (composition.open && (value !== committed)) {
                            composition.open = false;
                            composition.committing = true;
                            composition.newest = value;
                            this.dispatchEvent(new CompositionEvent('compositionend', { data: committed, bubbles: true }));
                            this.dispatchEvent(new InputEvent('input', { inputType: 'insertCompositionText', data: committed, isComposing: false, bubbles: true }));
                            composition.committing = false;
                            value = composition.newest;
                        }
                        native.set.call(this, value);
                    },
                });
                const pending = new Set();
                const clear = window.clearTimeout;
                window.clearTimeout = id => {
                    pending.delete(id);
                    clear(id);
                };
                const schedule = controller.scheduleSuggest;
                controller.scheduleSuggest = function () {
                    schedule.call(this);
                    pending.add(this.suggestTimer);
                };
                sink.dispatchEvent(new CompositionEvent('compositionstart', { data: '', bubbles: true }));
                native.set.call(sink, 'ボ');
                sink.dispatchEvent(new InputEvent('input', { inputType: 'insertCompositionText', data: 'ボ', isComposing: true, bubbles: true }));
                composition.open = true;
                if (close === 'setActiveCell') {
                    controller.setActiveCell(3, 0);
                } else if (close === 'cancelEdit') {
                    controller.cancelEdit();
                } else {
                    const line = document.createElement('div');
                    line.className = 'mussel-sheet-row';
                    line.dataset.r = '3';
                    const cell = document.createElement('div');
                    cell.className = 'mussel-sheet-cell';
                    cell.dataset.c = '0';
                    line.append(cell);
                    root.querySelector('.mussel-sheet-content').append(line);
                    cell.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0, buttons: 1 }));
                }
                await new Promise(resolve => setTimeout(resolve, 0));
                return JSON.stringify({ state: controller.state, sink: sink.value, composing: controller.composing, popup: controller.popupKind, pending: pending.size });
            }
            """,
            close);
        await sample.Keyboard.TypeAsync("x");
        var typed = await sample.Page.EvaluateAsync<string>("() => JSON.stringify([window.script.controller.state, window.script.sink.value, window.script.controller.row, window.script.controller.col])");

        Assert.Equal("""{"state":"ready","sink":"","composing":false,"popup":null,"pending":0}""", closed);
        Assert.Equal($"""["input","x",{row},0]""", typed);
    }

    [Fact]
    public async Task TheCompositionOrdersOfFirefoxAndSafariCompleteFromTheProviderAndStayAtTheLimit()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["autocomplete", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, map, answer, callsOf } = window.script;
                const filled = map(5);
                filled.rules[0] = { kind: 'autocomplete', disabled: false, policy: 'stay', suggest: true };
                filled.rules[1] = { kind: 'text', disabled: false, policy: 'stay', autoAdvance: true, maxLength: 3 };
                controller.setMap(filled, [], 1);
                const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
                const key = (name, composing) => sink.dispatchEvent(new KeyboardEvent('keydown', { key: name, keyCode: 229, isComposing: composing, bubbles: true, cancelable: true }));
                const input = (type, text, composing) => sink.dispatchEvent(new InputEvent('input', { inputType: type, data: text, isComposing: composing, bubbles: true }));
                const composition = (type, text) => sink.dispatchEvent(new CompositionEvent(type, { data: text, bubbles: true }));
                const compose = (text, order) => {
                    key('Process', false);
                    composition('compositionstart', '');
                    composition('compositionupdate', text);
                    sink.value = text;
                    input('insertCompositionText', text, true);
                    if (order === 'safari') {
                        input('deleteCompositionText', null, true);
                        input('insertFromComposition', text, true);
                        composition('compositionend', text);
                        key('Enter', false);
                        return;
                    }
                    key('Process', true);
                    input('insertCompositionText', text, true);
                    composition('compositionend', text);
                    if (order === 'firefox') {
                        input('insertCompositionText', text, false);
                    }
                };
                const result = {};
                let asked = 0;
                for (const order of ['chrome', 'firefox', 'safari']) {
                    controller.moveTo(1, 0);
                    compose('ボ', order);
                    asked++;
                    while (callsOf('GetSuggestionsAsync').length < asked) {
                        await wait(10);
                    }
                    answer('GetSuggestionsAsync', ['ボールペン(黒)', 'ボールペン(赤)']);
                    await wait(0);
                    const completed = [sink.value, sink.selectionStart, sink.selectionEnd, controller.popupIndex];
                    controller.cancelEdit();
                    controller.moveTo(1, 1);
                    compose('１２３', order);
                    result[order] = [completed, [controller.state, controller.row, controller.col, sink.value]];
                    controller.cancelEdit();
                }
                result.commits = callsOf('CommitAsync').length;
                return JSON.stringify(result);
            }
            """);

        Assert.Equal("""{"chrome":[["ボールペン(黒)",1,8,0],["input",1,1,"１２３"]],"firefox":[["ボールペン(黒)",1,8,0],["input",1,1,"１２３"]],"safari":[["ボールペン(黒)",1,8,0],["input",1,1,"１２３"]],"commits":0}""", result);
    }

    [Fact]
    public async Task TheRestOfACompletionDoesNotMoveOnWhileTypingUpToTheLimitDoes()
    {
        var sample = opened = await app.OpenBlankAsync();
        await sample.Page.AddInitScriptAsync(
            """
            (() => {
                const parse = JSON.parse;
                const visit = (value, depth) => {
                    if (depth > 6) {
                        return;
                    }
                    if (Array.isArray(value)) {
                        value.forEach(x => visit(x, depth + 1));
                    } else if (value && (Object.getPrototypeOf(value) === Object.prototype)) {
                        if (value.kind === 'autocomplete') {
                            value.maxLength = 8;
                            value.autoAdvance = true;
                        }
                        Object.values(value).forEach(x => visit(x, depth + 1));
                    }
                };
                JSON.parse = function (text, reviver) {
                    const value = parse.call(this, text, reviver);
                    visit(value, 0);
                    return value;
                };
            })();
            """);
        await sample.Page.GotoAsync($"{app.BaseAddress}render-mode/{ForcedMode ?? "server"}?redirect=%2Fjapanese-form");
        await sample.WaitForSheetAsync();
        var sink = sample.Page.Locator(".mussel-sheet-sink");

        await sample.Cell(10, 0).ClickAsync();
        await sample.Keyboard.TypeAsync("ボ");
        await Expect(sink).ToHaveValueAsync("ボールペン(黒)");
        await sample.Page.WaitForTimeoutAsync(200);
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: A11");

        await sample.Keyboard.TypeAsync("ールペン(黒)");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: D11");
        await Expect(sample.Cell(10, 0)).ToHaveTextAsync("ボールペン(黒)");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task APastePastTheLastRowAddsRowsThatOneUndoTakesBackWithTheValues(string mode)
    {
        var sample = await OpenAsync("input-columns", mode);

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Control+ArrowDown");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B200");
        await sample.DispatchClipboardAsync("paste", "1\t100\r\n2\t200\r\n3\t300");

        await Expect(sample.Cell(201, 3)).ToHaveTextAsync("900");
        await Expect(sample.Cell(199, 1)).ToHaveTextAsync("1");
        await Expect(sample.Cell(200, 2)).ToHaveTextAsync("200");
        await Expect(sample.Log.Filter(new() { HasText = "Add 2 row(s) for the paste" })).ToHaveCountAsync(1);

        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.Cell(200, 1)).ToHaveCountAsync(0);
        await Expect(sample.Cell(199, 1)).ToHaveTextAsync("4");
        await Expect(sample.Cell(199, 2)).ToHaveTextAsync("500");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B200");

        await sample.Keyboard.PressAsync("Control+y");
        await Expect(sample.Cell(199, 1)).ToHaveTextAsync("1");
        await Expect(sample.Cell(201, 3)).ToHaveTextAsync("900");
    }

    [Fact]
    public async Task CompositionStaysInTheCellUntilItIsConfirmed()
    {
        var sample = await OpenAsync("cell-kinds", "server");
        var sink = sample.Page.Locator(".mussel-sheet-sink");
        var cdp = await sample.Page.Context.NewCDPSessionAsync(sample.Page);

        await sample.Cell(0, 1).ClickAsync();
        await cdp.SendAsync("Input.imeSetComposition", new Dictionary<string, object> { ["text"] = "にほん", ["selectionStart"] = 3, ["selectionEnd"] = 3 });
        await Expect(sink).ToHaveValueAsync("にほん");
        await Expect(sample.Page.Locator(".mussel-sheet-sink.mussel-sheet-editing")).ToBeVisibleAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B1");

        await cdp.SendAsync("Input.insertText", new Dictionary<string, object> { ["text"] = "日本" });
        await Expect(sink).ToHaveValueAsync("日本");

        // An Enter right after the composition ends belongs to the IME
        await sample.Page.WaitForTimeoutAsync(200);
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(0, 1)).ToHaveTextAsync("日本");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");
    }

    [Theory]
    [InlineData("Insert at row 2", 2, false)]
    [InlineData("Insert at row 2", 2, true)]
    [InlineData("Delete the first row", 1, false)]
    [InlineData("Delete the first row", 1, true)]
    public async Task TheTextBeingTypedStaysOnItsCellWhenTheAppMovesItAcrossTheFrozenRows(string button, int row, bool composing)
    {
        var sample = await OpenAsync("playground", "server");
        await ChooseAsync(sample, "FrozenRows", "2");
        await Expect(sample.Page.Locator(".mussel-sheet-top .mussel-sheet-row")).ToHaveCountAsync(2);
        var sink = sample.Page.Locator(".mussel-sheet-sink");
        var cdp = await sample.Page.Context.NewCDPSessionAsync(sample.Page);

        await sample.Cell(3 - row, 1).ClickAsync();
        if (composing)
        {
            await cdp.SendAsync("Input.imeSetComposition", new Dictionary<string, object> { ["text"] = "12", ["selectionStart"] = 2, ["selectionEnd"] = 2 });
        }
        else
        {
            await sample.Keyboard.TypeAsync("12");
        }

        await sink.EvaluateAsync("x => { window.sinkLayer = x.parentElement; }");
        await sample.PressButtonAsync(button);
        await Expect(sample.ActiveCell).ToHaveTextAsync($"Active cell: B{row + 1}");
        if (composing)
        {
            await cdp.SendAsync("Input.imeSetComposition", new Dictionary<string, object> { ["text"] = "123", ["selectionStart"] = 3, ["selectionEnd"] = 3 });
            await Expect(sink).ToHaveValueAsync("123");

            // The input is not moved while composing
            Assert.True(await sink.EvaluateAsync<bool>("x => x.parentElement === window.sinkLayer"));
            await cdp.SendAsync("Input.insertText", new Dictionary<string, object> { ["text"] = "123" });
        }
        else
        {
            await sample.Keyboard.TypeAsync("3");
        }

        await Expect(sink).ToHaveValueAsync("123");
        await sample.Page.WaitForFunctionAsync(
            """
            row => {
                const cell = document.querySelector(`.mussel-sheet-row[data-r='${row}'] .mussel-sheet-cell[data-c='1']`).getBoundingClientRect();
                return document.elementFromPoint(cell.left + 5, cell.top + (cell.height / 2)) === document.querySelector('.mussel-sheet-sink');
            }
            """,
            row,
            new() { Timeout = 5000 });

        // An Enter right after the composition ends belongs to the IME
        await sample.Page.WaitForTimeoutAsync(200);
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(row, 1)).ToHaveTextAsync("123");
    }

    [Fact]
    public async Task PageKeysMoveByAScreen()
    {
        var sample = await OpenAsync("input-columns", "server");

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.PressAsync("PageDown");
        await Expect(sample.ActiveCell).ToHaveTextAsync(new Regex("^Active cell: B1[0-9]$"));
        await sample.Keyboard.PressAsync("PageUp");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B1");
    }

    [Fact]
    public async Task PageKeysLeaveATallMergeFromItsFarEdge()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(60, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            () => {
                const { controller, root, map, sink } = window.script;
                root.querySelector('.mussel-sheet-viewport').style.height = '144px';
                controller.setMap({ ...map(60), merges: [6, 1, 31, 1] }, [], 1);
                const press = (key, shiftKey) => sink.dispatchEvent(new KeyboardEvent('keydown', { key, shiftKey, bubbles: true, cancelable: true }));
                const move = (row, key) => {
                    controller.moveTo(row, 1);
                    press(key, false);
                    return controller.row;
                };
                const extend = (row, extent, key) => {
                    controller.select({ r: row, c: 1 }, { r: extent, c: 1 });
                    press(key, true);
                    return controller.extent.r;
                };
                return JSON.stringify({
                    plain: [move(40, 'PageDown'), move(40, 'PageUp')],
                    merge: [move(6, 'PageDown'), move(6, 'PageUp'), move(34, 'PageUp')],
                    extended: [extend(40, 41, 'PageDown'), extend(40, 41, 'PageUp')],
                    extendedMerge: [extend(6, 6, 'PageDown'), extend(40, 30, 'PageDown'), extend(40, 30, 'PageUp')],
                });
            }
            """);

        Assert.Equal("""{"plain":[44,36],"merge":[35,2,6],"extended":[45,37],"extendedMerge":[35,35,2]}""", result);
    }

    [Fact]
    public async Task KeysBeforeTheCustomEditorOpensDoNotCommit()
    {
        var sample = await OpenAsync("customization", "server");
        var editor = sample.Page.Locator(".mussel-sheet-custom.mussel-sheet-open");
        await sample.HoldCommitsAsync("OpenCustomEditorAsync");

        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.PressAsync("F2");
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Keyboard.PressAsync("Enter");
        await sample.ReleaseCommitAsync(0);
        await Expect(editor).ToBeVisibleAsync();
        await sample.Keyboard.PressAsync("Escape");

        await Expect(editor).ToHaveCountAsync(0);
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("#1a73e8");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");
    }

    [Fact]
    public async Task CustomEditorFollowsTheKeys()
    {
        var sample = await OpenAsync("customization", "server");
        var editor = sample.Page.Locator(".mussel-sheet-custom.mussel-sheet-open");

        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Alt+ArrowDown");
        await Expect(editor).ToBeVisibleAsync();
        await sample.Keyboard.PressAsync("Escape");
        await Expect(editor).ToHaveCountAsync(0);
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("#1a73e8");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");

        await sample.Keyboard.PressAsync("F2");
        await Expect(editor).ToBeVisibleAsync();
        await sample.Keyboard.PressAsync("Tab");
        await Expect(editor).ToHaveCountAsync(0);
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B3");
    }

    [Fact]
    public async Task TabAtTheRowEndLeavesTheSheetFromACustomEditorLikeFromInput()
    {
        // No sample uses LeaveSheet, so the options C# sends are changed in the browser
        var sample = opened = await app.OpenBlankAsync();
        await sample.Page.AddInitScriptAsync(
            """
            (() => {
                const parse = JSON.parse;
                JSON.parse = function (text, reviver) {
                    const value = parse.call(this, text, reviver);
                    for (const item of Array.isArray(value) ? value : []) {
                        if (item && (typeof item === 'object') && ('rowEnd' in item)) {
                            item.rowEnd = 'leave';
                        }
                    }
                    return value;
                };
            })();
            """);
        await sample.Page.GotoAsync($"{app.BaseAddress}render-mode/{ForcedMode ?? "server"}?redirect=%2Fcustomization");
        await sample.WaitForSheetAsync();
        var editor = sample.Page.Locator(".mussel-sheet-custom.mussel-sheet-open");

        foreach (var (key, mark) in new[] { ("Tab", "leftForward"), ("Shift+Tab", "leftBack") })
        {
            await sample.Cell(4, 1).ClickAsync();
            await sample.Keyboard.TypeAsync("x");
            await sample.Keyboard.PressAsync(key);
            await sample.Page.WaitForFunctionAsync(
                "mark => { const active = document.activeElement; if (!active || (active === document.body) || active.closest('.mussel-sheet')) { return false; } window[mark] = active; return true; }",
                mark,
                new() { Timeout = 5000 });

            await sample.Cell(1, 1).ClickAsync();
            await sample.Keyboard.PressAsync("F2");
            await Expect(editor).ToBeVisibleAsync();
            await sample.Keyboard.PressAsync(key);
            await Expect(editor).ToHaveCountAsync(0);
            await sample.Page.WaitForFunctionAsync("mark => document.activeElement === window[mark]", mark, new() { Timeout = 5000 });
            await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");
        }
    }

    [Fact]
    public async Task ATabCommandOnAnotherKeyLeavesTheSheetAtTheRowEnd()
    {
        // No sample uses LeaveSheet or another key for TabNext, so the options C# sends are changed in the browser
        var sample = opened = await app.OpenBlankAsync();
        await sample.Page.AddInitScriptAsync(
            """
            (() => {
                const parse = JSON.parse;
                JSON.parse = function (text, reviver) {
                    const value = parse.call(this, text, reviver);
                    for (const item of Array.isArray(value) ? value : []) {
                        if (item && (typeof item === 'object') && ('rowEnd' in item)) {
                            item.rowEnd = 'leave';
                            item.readyKeys = { ...item.readyKeys, ENTER: 'tabNext' };
                            item.editingKeys = { ...item.editingKeys, ENTER: 'tabNext' };
                        }
                    }
                    return value;
                };
            })();
            """);
        await sample.Page.GotoAsync($"{app.BaseAddress}render-mode/{ForcedMode ?? "server"}?redirect=%2Fcustomization");
        await sample.WaitForSheetAsync();
        var left = "() => { const active = document.activeElement; return !!active && (active !== document.body) && !active.closest('.mussel-sheet'); }";

        await sample.Cell(4, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Enter");
        await sample.Page.WaitForFunctionAsync(left, null, new() { Timeout = 5000 });

        await sample.Cell(4, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("x");
        await sample.Keyboard.PressAsync("Enter");
        await sample.Page.WaitForFunctionAsync(left, null, new() { Timeout = 5000 });
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("x");
    }

    [Fact]
    public async Task AWrongPasteStaysInTheCellWithAMessage()
    {
        var sample = await OpenAsync("cell-kinds", "server");
        var tip = sample.Page.Locator(".mussel-sheet-tip");

        await sample.Cell(2, 1).ClickAsync();
        await sample.DispatchClipboardAsync("paste", "abc");
        await Expect(tip).ToHaveTextAsync("Enter a number.");
        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("abc");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync(string.Empty);
    }

    [Fact]
    public async Task ByteLimitCountsFullWidthCharactersAsTwo()
    {
        var sample = await OpenAsync("cell-kinds", "server");

        await sample.Cell(9, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("あいうえお");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Page.Locator(".mussel-sheet-tip")).ToHaveTextAsync("Enter 8 bytes or fewer (full-width characters count as 2).");
        await sample.Keyboard.PressAsync("Escape");
    }

    [Fact]
    public async Task CtrlEnterInTheReadyStateFillsWithTheActiveCell()
    {
        var sample = await OpenAsync("form", "server");

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Shift+ArrowDown");
        await sample.Keyboard.PressAsync("Control+Enter");
        await Expect(sample.Cell(4, 1)).ToHaveTextAsync("2");
        await Expect(sample.Cell(4, 3)).ToHaveTextAsync("4,800");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task EveryPageOpensFromTheMenu(string mode)
    {
        var sample = await OpenAsync(string.Empty, mode);
        var errors = new List<string>();
        sample.Page.PageError += (_, error) => errors.Add(error);

        var links = sample.Page.Locator("a.mud-nav-link");
        await Expect(links).ToHaveCountAsync(19);
        foreach (var text in await links.AllTextContentsAsync())
        {
            await links.GetByText(text, new() { Exact = true }).ClickAsync();
            await Expect(sample.Page.Locator("h1")).ToContainTextAsync(text);
            await sample.WaitForSheetAsync();
            await Expect(sample.Page.Locator(".sample-source .mud-expand-panel")).Not.ToHaveCountAsync(0);
            await Expect(sample.Page.Locator("a.mud-nav-link.active")).ToHaveTextAsync(text);
        }

        Assert.Empty(errors);
    }

    [Fact]
    public async Task RenderModeSwitchKeepsThePage()
    {
        var sample = opened = await app.OpenAsync("form", "server");
        var active = sample.Page.Locator(".mode-switch a.active");
        await Expect(active).ToHaveTextAsync("Server");

        await sample.Page.Locator(".mode-switch").GetByText("WebAssembly").ClickAsync();
        await Expect(active).ToHaveTextAsync("WebAssembly");
        await Expect(sample.Page.Locator("h1")).ToHaveTextAsync("Form");
        await sample.WaitForSheetAsync();
        Assert.EndsWith("/form", sample.Page.Url, StringComparison.Ordinal);

        await sample.Cell(3, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("3");
        await sample.Keyboard.PressAsync("Enter");
        await Expect(sample.Cell(3, 3)).ToHaveTextAsync("384,000");

        await sample.Page.Locator(".mud-navmenu").GetByText("Cell Kinds").ClickAsync();
        await Expect(sample.Page.Locator(".mode-switch a").First).ToHaveAttributeAsync("href", new Regex("redirect=%2Fcell-kinds$"));
        await Expect(active).ToHaveTextAsync("WebAssembly");
        await sample.Page.Locator(".mode-switch").GetByText("Server").ClickAsync();
        await Expect(active).ToHaveTextAsync("Server");
        Assert.EndsWith("/cell-kinds", sample.Page.Url, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task PagesArePrerendered(string mode)
    {
        var sample = opened = await app.OpenBlankAsync(javaScriptEnabled: false);

        await sample.Page.GotoAsync($"{app.BaseAddress}render-mode/{mode}?redirect=%2Fform");
        await Expect(sample.Page.Locator("h1")).ToHaveTextAsync("Form");
        await Expect(sample.Cell(3, 0)).ToHaveTextAsync("Notebook PC");
        await Expect(sample.Cell(8, 3)).ToHaveTextAsync("332,000");
        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveCountAsync(0);
        await Expect(sample.Page.Locator(".mode-switch a.active")).ToHaveTextAsync(mode == "wasm" ? "WebAssembly" : "Server");
    }

    [Fact]
    public async Task UnknownAddressShowsTheNotFoundPage()
    {
        var sample = opened = await app.OpenBlankAsync();

        var response = await sample.Page.GotoAsync($"{app.BaseAddress}no-such-page");
        Assert.Equal(404, response?.Status);
        await Expect(sample.Page.Locator("h1")).ToHaveTextAsync("Not found");
        await Expect(sample.Page.Locator(".mud-navmenu")).ToHaveCountAsync(0);

        await sample.Page.GetByRole(AriaRole.Link, new() { Name = "Home" }).ClickAsync();
        await Expect(sample.Page.Locator("h1")).ToHaveTextAsync("Getting Started");
        await sample.WaitForSheetAsync();
    }

    [Fact]
    public async Task TheErrorPageOpens()
    {
        var sample = opened = await app.OpenBlankAsync();

        var response = await sample.Page.GotoAsync($"{app.BaseAddress}error");
        Assert.Equal(200, response?.Status);
        await Expect(sample.Page.Locator("h1")).ToHaveTextAsync("Error");
    }

    [Theory]
    [InlineData("render-mode/server")]
    [InlineData("culture/en-US")]
    public async Task RedirectsOutsideTheAppGoHome(string path)
    {
        var sample = opened = await app.OpenBlankAsync();

        var response = await sample.Page.GotoAsync($"{app.BaseAddress}{path}?redirect=%2F%5Cexample.com");
        Assert.Equal(200, response?.Status);
        Assert.Equal(app.BaseAddress, sample.Page.Url);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TheRootLosesItsMarkAndTheElementsOfTheScriptWhenTheSheetIsDisposed(string mode)
    {
        var sample = await OpenAsync("form", mode);
        await sample.Page.EvaluateAsync("() => { window.firstRoot = document.querySelector('.mussel-sheet[data-attached]'); }");

        await sample.Page.GetByRole(AriaRole.Link, new() { Name = "Playground" }).ClickAsync();
        await sample.WaitForSheetAsync();

        await sample.Page.WaitForFunctionAsync("() => !window.firstRoot.isConnected && !window.firstRoot.hasAttribute('data-attached')");
        Assert.Equal(0, await sample.Page.EvaluateAsync<int>("() => window.firstRoot.querySelectorAll('.mussel-sheet-fill, .mussel-sheet-fill-range, .mussel-sheet-selection, .mussel-sheet-active, .mussel-sheet-sink').length"));
    }

    [Fact]
    public async Task AClickOnARowDrawnBeforeTheMapIsIgnored()
    {
        var sample = await OpenAsync(string.Empty, "server");
        var errors = new List<string>();
        sample.Page.PageError += (_, error) => errors.Add(error);
        await sample.Cell(1, 1).ClickAsync();
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");

        await sample.Page.EvaluateAsync(
            """
            () => {
                const rows = document.querySelectorAll('.mussel-sheet-row[data-r]');
                const row = rows[rows.length - 1];
                row.dataset.r = '999';
                row.querySelector('.mussel-sheet-cell').dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0 }));
            }
            """);
        await sample.Page.EvaluateAsync("() => new Promise((resolve) => setTimeout(resolve, 100))");

        Assert.Empty(errors);
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B2");
    }

    [Fact]
    public async Task ASmallerSheetMovesTheActiveCellOfCSharpToo()
    {
        var sample = await OpenAsync("large-sheets?rows=10000", "server");
        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.PressAsync("Control+ArrowDown");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B10000");

        await sample.Page.GetByRole(AriaRole.Link, new() { Name = "1,000 rows x 50 columns" }).ClickAsync();

        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B1000");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task TextTypedBeforeTheSheetIsReplacedIsNotCommittedToTheNewSheet(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);
        await sample.Cell(1, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("77");

        await sample.Page.GetByRole(AriaRole.Link, new() { Name = "10,000 rows x 50 columns" }).DispatchEventAsync("click");
        await Expect(sample.Grid).ToHaveAttributeAsync("aria-rowcount", "10001");
        await sample.Keyboard.PressAsync("Enter");

        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B3");
        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("2");
    }

    [Fact]
    public async Task TheActiveCellIsToldAgainWhenTheSheetIsReplacedOrItsRowIsDeleted()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(6, ["text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, map, callsOf } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 100));
                await settle();
                controller.moveTo(2, 0);
                await settle();
                controller.setMap(map(6), [], 2, 2);
                await settle();
                controller.setMap(map(5), [{ axis: 'row', index: 2, count: -1 }], 2, 3);
                await settle();
                controller.setMap(map(6), [{ axis: 'row', index: 4, count: 1 }], 2, 4);
                await settle();
                return JSON.stringify(callsOf('OnActiveCellChangedAsync').map(x => [x[0], x[6]]));
            }
            """);

        Assert.Equal("[[0,1],[2,1],[2,2],[2,3]]", result);
    }

    [Fact]
    public async Task TextBeingTypedIsDroppedWhenTheSheetIsReplaced()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text"], "wait");

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, map, answer, callsOf } = window.script;
                controller.moveTo(1, 0);
                controller.startInput('abc');
                controller.setMap(map(5), [], 2, 2);
                const dropped = [controller.state, sink.value];
                controller.startInput('def');
                sink.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
                controller.setMap(map(5), [], 3, 3);
                answer('CommitAsync', { ok: false, error: 'Not editable', stored: false });
                await new Promise(resolve => setTimeout(resolve, 0));
                return JSON.stringify({ dropped, after: [controller.state, sink.value, controller.row], commits: callsOf('CommitAsync') });
            }
            """);

        Assert.Equal("""{"dropped":["ready",""],"after":["ready","",1],"commits":[[1,0,"def",false,false,null,null,2]]}""", result);
    }

    [Fact]
    public async Task AnEmptySheetTakesNoTypedText()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(0, ["text", "text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { sink, errors } = window.script;
                const readOnly = sink.readOnly;
                sink.value = 'abc';
                sink.dispatchEvent(new Event('input', { bubbles: true }));
                const typed = sink.value;
                sink.value = 'x';
                sink.dispatchEvent(new CompositionEvent('compositionstart', { bubbles: true }));
                await new Promise(resolve => setTimeout(resolve, 0));
                return JSON.stringify({ readOnly, typed, composed: sink.value, errors });
            }
            """);

        Assert.Equal("""{"readOnly":true,"typed":"","composed":"","errors":[]}""", result);
    }

    [Fact]
    public async Task DraggingAColumnHeaderOfAnEmptySheetSelectsNothing()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(0, ["text", "text", "text"]);

        var selections = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { root, callsOf } = window.script;
                const header = document.createElement('div');
                header.className = 'mussel-sheet-colhead-cell';
                header.dataset.c = '1';
                header.textContent = 'B';
                root.querySelector('.mussel-sheet-content').append(header);
                header.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0, buttons: 1 }));
                window.dispatchEvent(new MouseEvent('mousemove', { buttons: 1, clientX: 200, clientY: 40 }));
                window.dispatchEvent(new MouseEvent('mouseup', { button: 0 }));
                await new Promise(resolve => setTimeout(resolve, 200));
                return JSON.stringify(callsOf('OnActiveCellChangedAsync'));
            }
            """);

        Assert.Equal("[]", selections);
    }

    [Fact]
    public async Task ACtrlEnterThatReadsItsTextWritesNothingWhenTheAppInsertsOrDeletesRows()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(10, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, map, answer, callsOf } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const key = (name, ctrlKey = false) => sink.dispatchEvent(new KeyboardEvent('keydown', { key: name, ctrlKey, bubbles: true, cancelable: true }));
                const fill = async (rows, shifts, typed) => {
                    controller.moveTo(4, 1);
                    controller.extendTo(5, 1);
                    key('Enter', true);
                    if (typed) {
                        key(typed);
                    }
                    controller.setMap(map(rows), shifts, 1);
                    answer('GetEditTextAsync', 'x');
                    await settle();
                    answer('FillAsync', null);
                    await settle();
                };
                await fill(11, [{ axis: 'row', index: 5, count: 1 }], '7');
                const replayed = [controller.state, sink.value];
                key('Escape');
                await fill(10, [{ axis: 'row', index: 1, count: -1 }], null);
                await fill(10, [], null);
                return JSON.stringify({ replayed, fills: callsOf('FillAsync') });
            }
            """);

        Assert.Equal("""{"replayed":["input","7"],"fills":[[4,1,5,1,"x",4,1,null,null,1]]}""", result);
    }

    [Fact]
    public async Task ACutThatReadsItsTextOnlyCopiesWhenTheAppInsertsOrDeletesRows()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.FakeAsyncClipboardAsync();
        await sample.AttachScriptAsync(10, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, map, answer, calls } = window.script;
                const cut = async (range, rows, shifts, text) => {
                    window.fakeClipboard.text = '';
                    controller.moveTo(4, 1);
                    if (range) {
                        controller.extendTo(5, 1);
                    }
                    sink.dispatchEvent(new ClipboardEvent('cut', { clipboardData: new DataTransfer(), bubbles: true, cancelable: true }));
                    controller.setMap(map(rows), shifts, 1);
                    if (range) {
                        answer('GetRangeTextAsync', { text, html: '' });
                    } else {
                        answer('GetEditTextAsync', text);
                    }
                    await new Promise(resolve => setTimeout(resolve, 50));
                    return window.fakeClipboard.text;
                };
                const copied = [
                    await cut(false, 11, [{ axis: 'row', index: 1, count: 1 }], 'a'),
                    await cut(true, 10, [{ axis: 'row', index: 1, count: -1 }], 'b'),
                    await cut(false, 10, [], 'c')
                ];
                return JSON.stringify({ copied, cuts: calls.filter(x => x[0].startsWith('Cut')) });
            }
            """);

        Assert.Equal("""{"copied":["a","b","c"],"cuts":[["CutAsync",4,1,1]]}""", result);
    }

    [Fact]
    public async Task ABoxClickedWhileACommitWaitsFollowsTheRowsTheAppInsertsOrDeletes()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(12, ["text", "check"], "wait");

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, root, map, answer, callsOf } = window.script;
                const row = document.createElement('div');
                row.className = 'mussel-sheet-row';
                row.dataset.r = '9';
                row.innerHTML = '<div class="mussel-sheet-cell" data-c="1"><span class="mussel-sheet-cb"></span></div>';
                root.querySelector('.mussel-sheet-content').append(row);
                const click = async (rows, shift) => {
                    controller.moveTo(4, 0);
                    controller.startInput('7');
                    row.querySelector('.mussel-sheet-cb').dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0 }));
                    controller.setMap(map(rows), [shift], 1);
                    answer('CommitAsync', { ok: true, error: null, stored: true });
                    await new Promise(resolve => setTimeout(resolve, 0));
                };
                await click(13, { axis: 'row', index: 1, count: 1 });
                await click(11, { axis: 'row', index: 8, count: -2 });
                return JSON.stringify({ toggles: callsOf('ToggleAsync'), active: [controller.row, controller.col] });
            }
            """);

        Assert.Equal("""{"toggles":[[10,1,1]],"active":[8,1]}""", result);
    }

    [Fact]
    public async Task ARefusedCustomEditorKeepsTheFocusWhereItWasTyped()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(3, ["custom"]);

        var focused = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, root, answer } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const editor = document.createElement('div');
                editor.tabIndex = -1;
                editor.innerHTML = '<button type="button">Clear</button><input class="typed" autofocus><input class="other">';
                root.append(editor);
                const refuse = async (input, remove) => {
                    controller.openCustom();
                    answer('OpenCustomEditorAsync', true);
                    await settle();
                    controller.showCustom(editor);
                    input.focus();
                    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
                    if (remove) {
                        input.remove();
                    }
                    answer('CommitCustomEditorAsync', { closed: false, error: 'bad' });
                    await settle();
                    const name = document.activeElement.className || document.activeElement.tagName;
                    controller.cancelCustom();
                    return name;
                };
                const typed = await refuse(editor.querySelector('.typed'), false);
                const gone = await refuse(editor.querySelector('.other'), true);
                return `${typed},${gone}`;
            }
            """);

        Assert.Equal("typed,typed", focused);
    }

    [Fact]
    public async Task EnterWithCommandOrOnAnInputButtonIsLeftToTheCustomEditor()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(3, ["custom"]);

        var commits = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, root, answer, callsOf } = window.script;
                const editor = document.createElement('div');
                editor.innerHTML = '<input class="text"><input type="button" value="OK"><input type="submit"><input type="reset">';
                root.append(editor);
                controller.openCustom();
                answer('OpenCustomEditorAsync', true);
                await new Promise(resolve => setTimeout(resolve, 0));
                controller.showCustom(editor);
                const enter = (target, init) => target.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true, ...init }));
                const counts = [];
                enter(editor.querySelector('.text'), { metaKey: true });
                counts.push(callsOf('CommitCustomEditorAsync').length);
                for (const button of editor.querySelectorAll('input:not(.text)')) {
                    enter(button, {});
                }
                counts.push(callsOf('CommitCustomEditorAsync').length);
                enter(editor.querySelector('.text'), {});
                counts.push(callsOf('CommitCustomEditorAsync').length);
                return counts.join(',');
            }
            """);

        Assert.Equal("0,0,1", commits);
    }

    [Fact]
    public async Task AnEmptyCellCopiedAloneClearsTheCellItIsPastedInto()
    {
        var sample = await OpenAsync("form", "server");
        await sample.FakeAsyncClipboardAsync();

        await sample.Cell(6, 0).ClickAsync();
        var copied = await sample.DispatchClipboardAsync("copy", null);
        await SamplePage.RightClickAsync(sample.Cell(6, 0));
        await sample.MenuItem("copy").ClickAsync();
        await sample.WaitForClipboardAsync("\r\n");
        await sample.Cell(5, 0).ClickAsync();
        await sample.DispatchClipboardAsync("paste", copied);

        Assert.Equal("\r\n", copied);
        await Expect(sample.Cell(5, 0)).ToHaveTextAsync(string.Empty);
    }

    [Fact]
    public async Task TheCustomDisplayDrawsASwatchOnlyForItsOwnColors()
    {
        var sample = await OpenAsync("customization", "server");
        await Expect(sample.Cell(1, 1).Locator(".custom-swatch")).ToHaveCountAsync(1);

        await sample.Cell(1, 1).ClickAsync();
        await sample.DispatchClipboardAsync("paste", "red;width:600px");

        await Expect(sample.Cell(1, 1)).ToHaveTextAsync("red;width:600px");
        await Expect(sample.Cell(1, 1).Locator(".custom-swatch")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task ItemsThatShowTheSameTextAreSentByThePickedOne()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(10, ["list", "autocomplete"], "wait");

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, map, answer, calls, callsOf } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const key = (name, options = {}) => sink.dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true, cancelable: true, ...options }));
                const type = text => {
                    sink.value = text;
                    sink.setSelectionRange(text.length, text.length);
                    sink.dispatchEvent(new InputEvent('input', { inputType: 'insertText', data: text.at(-1), bubbles: true }));
                };
                const focused = () => [...document.querySelectorAll('.script-harness .mussel-sheet-item')].findIndex(x => x.classList.contains('mussel-sheet-focus'));
                const items = [{ value: '101', text: 'Tanaka' }, { value: '102', text: 'Tanaka' }, { value: '103', text: 'Suzuki' }];
                const filled = map(10);
                filled.rules = ['list', 'autocomplete'].map(kind => ({ kind, disabled: false, policy: 'stay', items }));
                controller.setMap(filled, [], 1);
                controller.opts.autoComplete = true;
                const open = async (row, text, held) => {
                    controller.moveTo(row, 0);
                    key('ArrowDown', { altKey: true });
                    answer('GetEditTextAsync', text);
                    await settle();
                    const before = focused();
                    answer('GetItemAsync', held);
                    await settle();
                    return [before, focused()];
                };
                const sent = async (response = { ok: true, error: null, stored: true }) => {
                    const last = callsOf('CommitAsync').at(-1);
                    answer('CommitAsync', response);
                    await settle();
                    return [last[0], last[2], last[5]];
                };
                const result = {};

                result.held = await open(1, 'Tanaka', '102');
                key('Enter');
                result.unchanged = await sent();

                await open(1, 'Tanaka', '101');
                key('ArrowDown');
                key('Enter');
                result.second = await sent({ ok: false, error: 'Refused', stored: false });
                const held = callsOf('GetItemAsync').length;
                key('ArrowDown', { altKey: true });
                result.reopened = [focused(), callsOf('GetItemAsync').length - held];
                key('Enter');
                result.again = await sent({ ok: false, error: 'Refused', stored: false });
                type('Tanaka1');
                type('Tanaka');
                key('ArrowUp', { altKey: true });
                key('Enter');
                result.edited = await sent();

                await open(1, 'Tanaka', '102');
                document.querySelectorAll('.script-harness .mussel-sheet-item')[0].dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true }));
                result.clicked = await sent({ ok: false, error: 'Refused', stored: false });
                const read = callsOf('GetItemAsync').length;
                key('ArrowDown', { altKey: true });
                result.shown = [focused(), callsOf('GetItemAsync').length - read];
                key('Escape');
                key('Escape');

                controller.moveTo(2, 0);
                key('F2');
                answer('GetEditTextAsync', 'Tanaka');
                await settle();
                key('Enter');
                result.next = await sent();

                controller.moveTo(1, 0);
                key('ArrowDown', { altKey: true });
                answer('GetEditTextAsync', 'Tanaka');
                await settle();
                key('ArrowDown');
                answer('GetItemAsync', '101');
                await settle();
                result.moved = focused();
                key('Escape');
                key('ArrowDown', { altKey: true });
                key('Escape');
                answer('GetItemAsync', '102');
                await settle();
                result.closed = controller.popupIndex;
                key('Escape');

                const asked = callsOf('GetItemAsync').length;
                result.single = await open(1, 'Suzuki', null);
                result.asked = callsOf('GetItemAsync').length - asked;
                key('ArrowUp');
                key('Enter');
                result.up = await sent();

                controller.moveTo(1, 1);
                type('T');
                await new Promise(resolve => setTimeout(resolve, 300));
                const completed = sink.value;
                key('ArrowDown');
                sink.setSelectionRange(6, 6);
                key('Enter', { shiftKey: true });
                result.completed = [completed, ...await sent()];

                controller.moveTo(5, 1);
                type('T');
                await new Promise(resolve => setTimeout(resolve, 300));
                type('Tanaka');
                key('ArrowDown');
                key('Escape');
                key('Enter');
                result.dropped = await sent();

                controller.moveTo(6, 1);
                controller.extendTo(8, 1);
                type('T');
                await new Promise(resolve => setTimeout(resolve, 300));
                key('ArrowDown');
                key('Enter', { ctrlKey: true });
                await settle();
                result.fills = callsOf('FillAsync');
                answer('FillAsync', null);
                await settle();

                controller.opts.commitMode = 'optimistic';
                await open(3, 'Tanaka', '101');
                key('ArrowDown');
                key('Enter');
                result.optimistic = await sent();
                return JSON.stringify(result);
            }
            """);

        Assert.Equal(
            """
            {"held":[0,1],"unchanged":[1,"Tanaka",null],"second":[1,"Tanaka","102"],"reopened":[1,0],"again":[1,"Tanaka","102"],"edited":[1,"Tanaka",null],"clicked":[1,"Tanaka","101"],"shown":[0,0],"next":[2,"Tanaka",null],"moved":1,"closed":-1,"single":[2,2],"asked":0,"up":[1,"Tanaka","102"],"completed":["Tanaka",1,"Tanaka","102"],"dropped":[5,"Tanaka",null],"fills":[[6,1,8,1,"Tanaka",6,1,"102",null,1]],"optimistic":[3,"Tanaka","102"]}
            """,
            result);
    }

    [Fact]
    public async Task KeysTypedWhileACtrlEnterWaitsRunWhenItsCellIsGone()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(10, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, map, answer, callsOf } = window.script;
                const key = (name, ctrlKey = false) => sink.dispatchEvent(new KeyboardEvent('keydown', { key: name, ctrlKey, bubbles: true, cancelable: true }));
                controller.moveTo(4, 0);
                controller.extendTo(5, 0);
                key('Enter', true);
                key('7');
                key('Enter');
                controller.setMap(map(9), [{ axis: 'row', index: 4, count: -1 }], 1);
                answer('GetEditTextAsync', 'x');
                await new Promise(resolve => setTimeout(resolve, 0));
                return JSON.stringify({ fills: callsOf('FillAsync'), commits: callsOf('CommitAsync') });
            }
            """);

        Assert.Equal("""{"fills":[],"commits":[[4,0,"7",true,false,null,null,1]]}""", result);
    }

    [Fact]
    public async Task KeysTypedWhileACommitWaitsAreDroppedWhenTheSheetIsReplaced()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text"], "wait");

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, map, answer, callsOf } = window.script;
                const key = name => sink.dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true, cancelable: true }));
                controller.moveTo(1, 0);
                controller.startInput('5');
                key('Enter');
                key('7');
                key('Enter');
                controller.setActiveCell(3, 0);
                controller.setMap(map(5), [], 2);
                answer('CommitAsync', { ok: true, error: null, stored: true });
                await new Promise(resolve => setTimeout(resolve, 0));
                return JSON.stringify({ commits: callsOf('CommitAsync'), row: controller.row });
            }
            """);

        Assert.Equal("""{"commits":[[1,0,"5",false,false,null,null,1]],"row":3}""", result);
    }

    [Fact]
    public async Task AnAdvanceThatCSharpRefusesStaysInInputEvenWithRevert()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text", "text"], "wait");

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, map, answer, callsOf } = window.script;
                const filled = map(5);
                filled.rules[0] = { kind: 'text', disabled: false, policy: 'revert', autoAdvance: true, maxLength: 3 };
                controller.setMap(filled, [], 1);
                controller.moveTo(1, 0);
                controller.startInput('ab');
                sink.value = 'abc';
                sink.dispatchEvent(new InputEvent('input', { inputType: 'insertText', data: 'c', bubbles: true }));
                answer('CommitAsync', { ok: false, error: 'Refused', stored: false });
                await new Promise(resolve => setTimeout(resolve, 0));
                const stayed = [controller.state, sink.value, controller.row, controller.col, sink.title];
                sink.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
                answer('CommitAsync', { ok: false, error: 'Refused', stored: false });
                await new Promise(resolve => setTimeout(resolve, 0));
                return JSON.stringify({ stayed, after: [controller.state, sink.value, controller.row, controller.col], commits: callsOf('CommitAsync') });
            }
            """);

        Assert.Equal("""{"stayed":["input","abc",1,0,"Refused"],"after":["ready","",2,0],"commits":[[1,0,"abc",false,true,null,null,1],[1,0,"abc",false,false,null,null,1]]}""", result);
    }

    [Fact]
    public async Task AFillDragEndsWhenTheSheetIsReplaced()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(10, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, root, map, callsOf } = window.script;
                const content = root.querySelector('.mussel-sheet-content').getBoundingClientRect();
                controller.moveTo(0, 0);
                controller.handle.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, button: 0, buttons: 1 }));
                window.dispatchEvent(new MouseEvent('mousemove', { buttons: 1, clientX: content.left + 90, clientY: content.top + (24 * 6) + 12 }));
                const target = controller.drag?.target ?? null;
                controller.setMap(map(10), [], 2);
                window.dispatchEvent(new MouseEvent('mouseup', { button: 0 }));
                await new Promise(resolve => setTimeout(resolve, 0));
                return JSON.stringify({ target, drag: controller.drag, fills: callsOf('AutoFillAsync') });
            }
            """);

        Assert.Equal("""{"target":{"top":0,"left":0,"bottom":5,"right":0},"drag":null,"fills":[]}""", result);
    }

    [Fact]
    public async Task AMenuPasteWaitingForTheClipboardWritesNothingAfterTheSheetIsReplaced()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, map, callsOf } = window.script;
                let release = null;
                Object.defineProperty(navigator, 'clipboard', { value: { readText: () => new Promise(resolve => { release = resolve; }) }, configurable: true });
                controller.moveTo(1, 0);
                const pasting = controller.menuPaste();
                controller.setMap(map(5), [], 2);
                release('a\tb');
                await pasting;
                return JSON.stringify({ ranges: callsOf('PasteRangeAsync').length, cells: callsOf('PasteAsync').length });
            }
            """);

        Assert.Equal("""{"ranges":0,"cells":0}""", result);
    }

    [Fact]
    public async Task TheActiveCellOfAFillFollowsTheRowsTheAppInsertedWhileItWaited()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(10, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, map, answer } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                controller.moveTo(0, 0);
                controller.runFill({ top: 0, left: 0, bottom: 0, right: 0 }, { top: 0, left: 0, bottom: 3, right: 0 }, false);
                controller.setMap(map(11), [{ axis: 'row', index: 0, count: 1 }], 1);
                answer('AutoFillAsync', { top: 1, left: 0, bottom: 4, right: 0, message: null });
                await settle();
                const fill = [controller.row, controller.col];
                controller.moveTo(5, 0);
                controller.handle.dispatchEvent(new MouseEvent('dblclick', { bubbles: true, cancelable: true }));
                controller.setMap(map(12), [{ axis: 'row', index: 0, count: 1 }], 1);
                answer('AutoFillDownAsync', { top: 6, left: 0, bottom: 9, right: 0, message: null });
                await settle();
                return JSON.stringify({ fill, down: [controller.row, controller.col] });
            }
            """);

        Assert.Equal("""{"fill":[1,0],"down":[6,0]}""", result);
    }

    [Fact]
    public async Task TheCapOfTheFrameStaysOffTheFrozenColumnsWithoutRowHeaders()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.Page.GetByLabel("ShowRowHeaders").UncheckAsync();
        await ChooseAsync(sample, "FrozenColumns", "2");
        await ChooseAsync(sample, "Height", "240px");
        await Expect(sample.Page.Locator(".mussel-sheet")).ToHaveCSSAsync("height", "240px");
        await sample.Page.EvaluateAsync("() => document.querySelector('.mussel-sheet-viewport').style.width = '320px'");
        var cap = sample.Page.Locator(".mussel-sheet-pane-ts > .mussel-sheet-cap");
        await sample.Cell(0, 2).ClickAsync();
        await Expect(cap).ToBeVisibleAsync();

        await sample.ScrollSheetAsync(150, 0);

        await Expect(cap).ToBeHiddenAsync();
    }

    [Fact]
    public async Task TheButtonsForB1DoNothingWhenB1IsGone()
    {
        var sample = await OpenAsync("playground", "server");
        var delete = sample.Page.GetByRole(AriaRole.Button, new() { Name = "Delete the first row" });
        for (var i = 0; i < 12; i++)
        {
            await delete.ClickAsync();
        }

        await Expect(sample.Page.Locator(".mussel-sheet-row")).ToHaveCountAsync(0);
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Toggle the error of B1" }).ClickAsync();
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Change B1 from C#" }).ClickAsync();
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Insert at row 2" }).ClickAsync();

        await Expect(sample.Page.Locator(".mussel-sheet-row")).ToHaveCountAsync(1);
        await Expect(sample.Page.GetByText("An error occurred on this page.")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("", 0, 1)]
    [InlineData("merged-cells", 4, 1)]
    [InlineData("form", 3, 1)]
    [InlineData("input-columns", 0, 1)]
    [InlineData("input-assist", 4, 2)]
    [InlineData("computed-cells", 3, 1)]
    [InlineData("japanese-form", 8, 3)]
    [InlineData("save-and-load", 3, 1)]
    [InlineData("object-binding", 3, 1)]
    [InlineData("computed-cells", 0, 3)]
    public async Task AnAmountPastTheLimitIsRefusedWithoutBreakingThePage(string path, int row, int column)
    {
        var sample = await OpenAsync(path, "server");

        await sample.Cell(row, column).ClickAsync();
        await sample.Keyboard.TypeAsync("999999999999999999999999999");
        await sample.Keyboard.PressAsync("Enter");

        await Expect(sample.Page.Locator(".mussel-sheet-sink.mussel-sheet-invalid")).ToBeVisibleAsync();
        await Expect(sample.Page.GetByText("An error occurred on this page.")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("", 0, 1, -1)]
    [InlineData("merged-cells", 4, 1, 7)]
    [InlineData("form", 3, 1, 8)]
    [InlineData("input-columns", 0, 1, -1)]
    [InlineData("input-assist", 4, 2, 7)]
    [InlineData("computed-cells", 3, 1, 6)]
    [InlineData("japanese-form", 8, 3, 13)]
    [InlineData("save-and-load", 3, 1, 6)]
    [InlineData("object-binding", 3, 1, 6)]
    public async Task AmountsPastTheRangeOfDecimalStayEmptyWithoutBreakingThePage(string path, int row, int column, int totalRow)
    {
        const string largest = "79228162514264337593543950335";
        var sample = await OpenAsync(path, "server");
        var amounts = path == "input-assist";
        var amountColumn = amounts ? column : column + 2;
        var failures = path is "computed-cells" or "japanese-form" or "save-and-load" ? 1 : 0;

        await sample.Cell(row, column).ClickAsync();
        await sample.DispatchClipboardAsync("paste", amounts ? $"{largest}\r\n{largest}" : $"{largest}\t1\r\n{largest}\t1");
        await Expect(sample.Cell(row + 1, amountColumn)).ToContainTextAsync("79");
        if (totalRow >= 0)
        {
            await Expect(sample.Cell(totalRow, amountColumn)).ToHaveTextAsync(String.Empty);
            await Expect(FailedCell(totalRow)).ToHaveCountAsync(failures);
        }

        if (!amounts)
        {
            await sample.Cell(row, column).ClickAsync();
            await sample.DispatchClipboardAsync("paste", $"{largest}\t2");
            await Expect(sample.Cell(row, column + 1)).ToHaveTextAsync("2");
            await Expect(sample.Cell(row, amountColumn)).ToHaveTextAsync(String.Empty);
            await Expect(FailedCell(row)).ToHaveCountAsync(failures);
            await Expect(FailedCell(totalRow)).ToHaveCountAsync(failures);

            await sample.Cell(row, column).ClickAsync();
            await sample.DispatchClipboardAsync("paste", "3\t2\r\n1\t1");
            await Expect(sample.Cell(row, amountColumn)).ToContainTextAsync("6");
            await Expect(FailedCell(row)).ToHaveCountAsync(0);
        }

        await Expect(sample.Page.GetByText("An error occurred on this page.")).ToHaveCountAsync(0);

        ILocator FailedCell(int r) => sample.Cell(r, amountColumn).And(sample.Page.Locator(".mussel-sheet-error[title='The value could not be calculated.'], .mussel-sheet-error[title='計算できませんでした']"));
    }

    [Fact]
    public async Task CallsWithoutAnAnswerGiveUpAfterTheLimitAndTheSheetTakesKeysAgain()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(10, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, answer } = window.script;
                controller.answerLimit = 100;
                const wait = () => new Promise(resolve => setTimeout(resolve, 300));
                const key = (name, ctrlKey = false) => sink.dispatchEvent(new KeyboardEvent('keydown', { key: name, ctrlKey, bubbles: true, cancelable: true }));
                const states = {};
                controller.moveTo(2, 0);
                key('ArrowDown', true);
                key('7');
                await wait();
                states.jump = [controller.state, sink.value];
                key('Escape');
                answer('FindEdgeAsync', [9, 0]);
                await wait();
                states.late = [controller.state, controller.row];
                controller.moveTo(1, 0);
                controller.extendTo(3, 0);
                key('d', true);
                await wait();
                states.fill = controller.state;
                key('z', true);
                await wait();
                states.undo = controller.state;
                controller.changeStructure('insertRowsBelow');
                await wait();
                states.structure = controller.state;
                controller.addRow();
                await wait();
                states.row = controller.state;
                controller.pasteRange('a\tb');
                await wait();
                states.paste = controller.state;
                controller.moveTo(4, 0);
                key('F2');
                await wait();
                states.edit = [controller.state, sink.value];
                key('Escape');
                return JSON.stringify(states);
            }
            """);

        Assert.Equal("""{"jump":["input","7"],"late":["ready",2],"fill":"ready","undo":"ready","structure":"ready","row":"ready","paste":"ready","edit":["ready",""]}""", result);
    }

    [Fact]
    public async Task AWaitCommitOrPasteWithoutAnAnswerShowsTheFailureAfterTheLimit()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text"], "wait");

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, answer, map } = window.script;
                controller.answerLimit = 100;
                const wait = () => new Promise(resolve => setTimeout(resolve, 300));
                const key = name => sink.dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true, cancelable: true }));
                controller.moveTo(1, 0);
                controller.startInput('5');
                key('Enter');
                key('6');
                await wait();
                const commit = [controller.state, sink.value, controller.row, sink.classList.contains('mussel-sheet-invalid')];
                answer('CommitAsync', { ok: true, error: null, stored: true });
                await wait();
                const late = [controller.state, sink.value, controller.row];
                key('Escape');
                controller.moveTo(2, 0);
                controller.paste('x');
                await wait();
                const paste = [controller.state, sink.value, sink.classList.contains('mussel-sheet-invalid')];
                return JSON.stringify({ commit, late, paste });
            }
            """);

        Assert.Equal("""{"commit":["input","5",1,true],"late":["input","5",1],"paste":["input","x",true]}""", result);
    }

    [Fact]
    public async Task ACutWhoseTextHasNoAnswerClearsNothingAfterTheLimit()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.FakeAsyncClipboardAsync();
        await sample.AttachScriptAsync(5, ["text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, callsOf } = window.script;
                controller.answerLimit = 100;
                controller.moveTo(1, 0);
                sink.dispatchEvent(new ClipboardEvent('cut', { clipboardData: new DataTransfer(), bubbles: true, cancelable: true }));
                const waiting = controller.state;
                await new Promise(resolve => setTimeout(resolve, 300));
                return JSON.stringify({ waiting, state: controller.state, cuts: callsOf('CutAsync').length });
            }
            """);

        Assert.Equal("""{"waiting":"committing","state":"ready","cuts":0}""", result);
    }

    [Fact]
    public async Task ACutWhoseTextCannotBeReadWritesNothingAndClearsNothing()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.FakeAsyncClipboardAsync();
        await sample.AttachScriptAsync(10, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, fail, calls } = window.script;
                let unhandled = 0;
                window.addEventListener('unhandledrejection', () => { unhandled++; });
                const cut = async (range, menu) => {
                    window.fakeClipboard.text = 'before';
                    controller.moveTo(4, 1);
                    if (range) {
                        controller.extendTo(5, 1);
                    }
                    if (menu) {
                        controller.menuCopy(true);
                    } else {
                        sink.dispatchEvent(new ClipboardEvent('cut', { clipboardData: new DataTransfer(), bubbles: true, cancelable: true }));
                    }
                    fail(range ? 'GetRangeTextAsync' : 'GetEditTextAsync');
                    await new Promise(resolve => setTimeout(resolve, 100));
                    return [window.fakeClipboard.text, controller.state];
                };
                const cuts = [await cut(false, false), await cut(true, false), await cut(false, true), await cut(true, true)];
                return JSON.stringify({ cuts, sent: calls.filter(x => x[0].startsWith('Cut')).length, unhandled });
            }
            """);

        Assert.Equal("""{"cuts":[["before","ready"],["before","ready"],["before","ready"],["before","ready"]],"sent":0,"unhandled":0}""", result);
    }

    [Fact]
    public async Task AViewportChangeWithoutAnAnswerSendsTheLatestPositionAfterTheLimit()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, held, answer, callsOf } = window.script;
                const wait = () => new Promise(resolve => setTimeout(resolve, 300));
                while (held.some(x => x.name === 'OnViewportChanged')) {
                    answer('OnViewportChanged', null);
                    await new Promise(resolve => setTimeout(resolve, 0));
                }
                controller.answerLimit = 100;
                const before = callsOf('OnViewportChanged').length;
                controller.notifyViewport();
                controller.notifyViewport();
                await wait();
                const resent = callsOf('OnViewportChanged').length - before;
                await wait();
                return JSON.stringify({ resent, busy: controller.viewBusy, sent: callsOf('OnViewportChanged').length - before });
            }
            """);

        Assert.Equal("""{"resent":2,"busy":false,"sent":2}""", result);
    }

    [Fact]
    public async Task ACustomEditorCommitWithoutAnAnswerStaysOpenAfterTheLimitAndAFailedOneCloses()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(3, ["custom"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, root, answer, fail, callsOf } = window.script;
                controller.answerLimit = 100;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const wait = () => new Promise(resolve => setTimeout(resolve, 300));
                const editor = document.createElement('div');
                editor.innerHTML = '<input class="typed">';
                root.append(editor);
                const open = async () => {
                    controller.openCustom();
                    answer('OpenCustomEditorAsync', true);
                    await settle();
                    controller.showCustom(editor);
                };
                await open();
                controller.commitCustom(null);
                const busy = controller.customBusy;
                await wait();
                const timedOut = [controller.customBusy, controller.state];
                controller.commitCustom(null);
                answer('CommitCustomEditorAsync', { closed: true, error: null });
                await settle();
                const late = controller.state;
                answer('CommitCustomEditorAsync', { closed: true, error: null });
                await settle();
                const retried = controller.state;
                await open();
                controller.commitCustom(null);
                fail('CommitCustomEditorAsync');
                await settle();
                const failed = controller.state;
                await open();
                controller.commitCustom(null);
                await wait();
                controller.cancelCustom();
                const canceled = [controller.state, callsOf('CancelCustomEditorAsync').length];
                return JSON.stringify({ busy, timedOut, late, retried, failed, canceled });
            }
            """);

        Assert.Equal("""{"busy":true,"timedOut":[false,"custom"],"late":"custom","retried":"ready","failed":"ready","canceled":["ready",1]}""", result);
    }

    [Fact]
    public async Task AnEditTextThatIsNotReadOpensNoEditorAndFillsNothing()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(10, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, answer, fail, callsOf } = window.script;
                controller.answerLimit = 100;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const wait = () => new Promise(resolve => setTimeout(resolve, 300));
                const key = (name, ctrlKey = false) => sink.dispatchEvent(new KeyboardEvent('keydown', { key: name, ctrlKey, bubbles: true, cancelable: true }));
                controller.moveTo(4, 1);
                key('F2');
                key('7');
                await wait();
                const timedOut = [controller.state, sink.value];
                key('Escape');
                answer('GetEditTextAsync', 'late');
                await settle();
                const late = controller.state;
                key('F2');
                key('8');
                fail('GetEditTextAsync');
                await settle();
                const failed = [controller.state, sink.value];
                key('Escape');
                controller.extendTo(5, 1);
                key('Enter', true);
                key('9');
                await wait();
                const fill = [controller.state, sink.value, callsOf('FillAsync').length];
                key('Escape');
                return JSON.stringify({ timedOut, late, failed, fill });
            }
            """);

        Assert.Equal("""{"timedOut":["input","7"],"late":"ready","failed":["input","8"],"fill":["input","9",0]}""", result);
    }

    [Fact]
    public async Task AChangeSentWithoutAnAnswerIsNoLongerCountedAfterTheLimit()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink, callsOf } = window.script;
                controller.answerLimit = 100;
                controller.moveTo(1, 0);
                controller.startInput('5');
                sink.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
                const sending = [controller.changing, callsOf('CommitAsync').length];
                await new Promise(resolve => setTimeout(resolve, 300));
                return JSON.stringify({ sending, after: controller.changing });
            }
            """);

        Assert.Equal("""{"sending":[1,1],"after":0}""", result);
    }

    [Fact]
    public async Task ACustomEditorThatDoesNotOpenGivesTheKeysBackAfterTheLimit()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(3, ["custom"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, sink } = window.script;
                controller.answerLimit = 100;
                controller.moveTo(0, 0);
                controller.openCustom();
                const opening = controller.state;
                await new Promise(resolve => setTimeout(resolve, 300));
                const after = controller.state;
                sink.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
                return JSON.stringify({ opening, after, row: controller.row });
            }
            """);

        Assert.Equal("""{"opening":"custom","after":"ready","row":1}""", result);
    }

    [Fact]
    public async Task AnEnterTheDocumentPreventsStaysWithTheCustomEditor()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(3, ["custom"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, root, answer, callsOf } = window.script;
                const settle = () => new Promise(resolve => setTimeout(resolve, 0));
                const editor = document.createElement('div');
                editor.innerHTML = '<input class="picked"><input class="plain">';
                root.append(editor);
                const picked = editor.querySelector('.picked');
                const plain = editor.querySelector('.plain');
                document.addEventListener('keydown', e => {
                    if ((e.target === picked) && (e.key === 'Enter')) {
                        e.preventDefault();
                    }
                });
                controller.openCustom();
                answer('OpenCustomEditorAsync', true);
                await settle();
                controller.showCustom(editor);
                picked.focus();
                picked.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
                await settle();
                const kept = [controller.state, callsOf('CommitCustomEditorAsync').length];
                plain.focus();
                plain.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
                answer('CommitCustomEditorAsync', { closed: true, error: null });
                await settle();
                return JSON.stringify({ kept, commits: callsOf('CommitCustomEditorAsync').length, state: controller.state });
            }
            """);

        Assert.Equal("""{"kept":["custom",0],"commits":1,"state":"ready"}""", result);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ASheetIsDrawnWhileAnEdgeIsDraggedAsItIsAfterTheRelease(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);

        foreach (var (rows, index, left, top, moved) in new[] { (false, 2, 0, 0, 60), (false, 0, 300, 0, -50), (false, 27, 2300, 2200, 45), (false, 28, 2300, 2200, -300), (true, 3, 0, 0, 30), (true, 0, 300, 400, 20), (true, 101, 2300, 2200, 25), (true, 103, 2300, 2200, -20) })
        {
            await sample.ScrollSheetAsync(left, top);
            var header = rows ? sample.RowHeader(index) : sample.ColumnHeader(index);
            await Expect(header).ToHaveCountAsync(1);
            await sample.WaitForDrawnAsync();
            var before = await LayoutAsync(sample);
            await DragEdgeAsync(sample, header, rows, moved);
            await sample.WaitForDrawnAsync();
            var dragged = await LayoutAsync(sample);

            await ReleaseSizeAsync(sample);
            await sample.WaitForDrawnAsync();

            Assert.NotEqual(before, dragged);
            Assert.Equal(dragged, await LayoutAsync(sample));
        }
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task DraggingAnEdgeResizesTheRowOrColumnBeforeItInOneStep(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);
        await sample.RecordCallsAsync();

        await DragEdgeAsync(sample, sample.ColumnHeader(2), false, 40);
        await ReleaseSizeAsync(sample);
        await DragEdgeAsync(sample, sample.RowHeader(4), true, 16);
        await ReleaseSizeAsync(sample);

        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "140px");
        await Expect(sample.ColumnHeader(3)).ToHaveCSSAsync("width", "100px");
        await Expect(sample.RowHeader(4)).ToHaveCSSAsync("height", "40px");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B1");
        Assert.Equal(2, (await sample.CallsAsync()).Count(static x => x == "ResizeAsync"));

        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.RowHeader(4)).ToHaveCSSAsync("height", "24px");
        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "100px");
        await sample.Keyboard.PressAsync("Control+y");
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "140px");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task DraggingAnEdgeInsideAWholeSelectionResizesAllOfIt(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);

        await sample.ColumnHeader(2).ClickAsync();
        await sample.ColumnHeader(4).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });
        await DragEdgeAsync(sample, sample.ColumnHeader(3), false, -40);
        await Expect(sample.ColumnHeader(3)).ToHaveCSSAsync("width", "60px");
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "100px");
        await ReleaseSizeAsync(sample);

        foreach (var column in new[] { 2, 3, 4 })
        {
            await Expect(sample.ColumnHeader(column)).ToHaveCSSAsync("width", "60px");
        }

        await Expect(sample.ColumnHeader(5)).ToHaveCSSAsync("width", "100px");
        await DragEdgeAsync(sample, sample.ColumnHeader(5), false, 20);
        await ReleaseSizeAsync(sample);
        await Expect(sample.ColumnHeader(5)).ToHaveCSSAsync("width", "120px");
        await Expect(sample.ColumnHeader(4)).ToHaveCSSAsync("width", "60px");

        await sample.Keyboard.PressAsync("Control+z");
        await sample.Keyboard.PressAsync("Control+z");
        foreach (var column in new[] { 2, 3, 4, 5 })
        {
            await Expect(sample.ColumnHeader(column)).ToHaveCSSAsync("width", "100px");
        }

        await Expect(sample.Page.Locator(".mussel-sheet-layer")).ToHaveAttributeAsync("data-mode", "ready");
        await sample.Cell(2, 1).ClickAsync();
        await sample.Cell(4, 3).ClickAsync(new() { Modifiers = [KeyboardModifier.Shift] });
        await DragEdgeAsync(sample, sample.RowHeader(3), true, 10);
        await ReleaseSizeAsync(sample);
        await Expect(sample.RowHeader(3)).ToHaveCSSAsync("height", "34px");
        await Expect(sample.RowHeader(4)).ToHaveCSSAsync("height", "24px");
        await Expect(sample.Selection).ToHaveTextAsync("Selection: B3:D5");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task NothingIsSentForAnEdgeThatIsNotDraggedOrIsEscaped(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);
        await sample.RecordCallsAsync();

        await DragEdgeAsync(sample, sample.ColumnHeader(2), false, 2);
        await sample.Page.Mouse.UpAsync();
        await DragEdgeAsync(sample, sample.ColumnHeader(2), false, 40);
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "140px");
        await sample.Keyboard.PressAsync("Escape");
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "100px");
        await sample.Page.Mouse.UpAsync();
        await DragEdgeAsync(sample, sample.RowHeader(2), true, 30);
        await Expect(sample.RowHeader(2)).ToHaveCSSAsync("height", "54px");
        await sample.Keyboard.PressAsync("ArrowDown");
        await sample.Keyboard.PressAsync("Escape");
        await sample.Page.Mouse.UpAsync();

        await Expect(sample.RowHeader(2)).ToHaveCSSAsync("height", "24px");
        await sample.Keyboard.PressAsync("ArrowRight");
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: C1");
        Assert.DoesNotContain("ResizeAsync", await sample.CallsAsync());
    }

    [Fact]
    public async Task AnEdgeStopsAtTheSmallestSizeAndDrawsTheColumnsThatComeIntoView()
    {
        var sample = await OpenAsync("large-sheets", "server");
        await DragEdgeAsync(sample, sample.ColumnHeader(2), false, 400);
        await ReleaseSizeAsync(sample);
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "500px");
        await Expect(sample.ColumnHeader(9)).ToHaveCountAsync(0);

        await DragEdgeAsync(sample, sample.ColumnHeader(2), false, -490);
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "24px");
        await Expect(sample.ColumnHeader(9)).ToBeInViewportAsync();
        await Expect(sample.Cell(3, 9)).ToHaveTextAsync("36");
        var dragged = await LayoutAsync(sample);
        await ReleaseSizeAsync(sample);
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "24px");
        Assert.Equal(dragged, await LayoutAsync(sample));

        await DragEdgeAsync(sample, sample.RowHeader(2), true, -50);
        await ReleaseSizeAsync(sample);
        await Expect(sample.RowHeader(2)).ToHaveCSSAsync("height", "16px");
    }

    [Fact]
    public async Task TheCursorShowsWhichEdgeCanBeDragged()
    {
        var sample = await OpenAsync("large-sheets", "server");
        var root = sample.Page.Locator(".mussel-sheet");
        var column = await SamplePage.RectAsync(sample.ColumnHeader(3));
        var row = await SamplePage.RectAsync(sample.RowHeader(3));

        await sample.Page.Mouse.MoveAsync(column[0] + 50, column[1] + 12);
        await Expect(root).Not.ToHaveAttributeAsync("data-resize", new Regex(".*"));
        await sample.Page.Mouse.MoveAsync(column[0] + 1, column[1] + 12);
        await Expect(sample.ColumnHeader(3)).ToHaveCSSAsync("cursor", "col-resize");
        await Expect(sample.Cell(3, 3)).ToHaveCSSAsync("cursor", "cell");
        await sample.Page.Mouse.MoveAsync(row[0] + 10, row[1] + 23);
        await Expect(sample.RowHeader(3)).ToHaveCSSAsync("cursor", "row-resize");
        await sample.Page.Mouse.DownAsync();
        await Expect(sample.Cell(3, 3)).ToHaveCSSAsync("cursor", "row-resize");
        await sample.Page.Mouse.UpAsync();
        await Expect(sample.RowHeader(3)).ToHaveCSSAsync("cursor", "row-resize");
        await Expect(sample.Cell(3, 3)).ToHaveCSSAsync("cursor", "cell");
        await sample.Page.Mouse.MoveAsync(5, 5);
        await Expect(root).Not.ToHaveAttributeAsync("data-resize", new Regex(".*"));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task DraggingAnEdgeWhileEditingCommitsTheTextFirst(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Page.GetByLabel("AllowResizeColumns, AllowResizeRows").CheckAsync();

        await sample.Cell(2, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("77");
        await DragEdgeAsync(sample, sample.ColumnHeader(1), false, 30);
        await ReleaseSizeAsync(sample);
        await Expect(sample.Cell(2, 1)).ToHaveTextAsync("77");
        await Expect(sample.ColumnHeader(1)).ToHaveCSSAsync("width", "130px");

        await sample.Keyboard.TypeAsync("-5");
        await DragEdgeAsync(sample, sample.ColumnHeader(1), false, 30);
        await sample.Page.Mouse.UpAsync();
        await Expect(sample.Page.Locator(".mussel-sheet-tip")).ToBeVisibleAsync();
        await Expect(sample.ColumnHeader(1)).ToHaveCSSAsync("width", "130px");
        await Expect(sample.Page.Locator(".mussel-sheet-sink")).ToHaveValueAsync("-5");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ADraggedRowIsFollowedAsTheAppInsertsRowsUntilTheAppDeletesIt(string mode)
    {
        var sample = await OpenAsync("playground", mode);
        await sample.Page.GetByLabel("AllowResizeColumns, AllowResizeRows").CheckAsync();
        await sample.RecordCallsAsync();

        await DragEdgeAsync(sample, sample.RowHeader(4), true, 20);
        await PressButtonAsync(sample, "Insert at row 2");
        await Expect(sample.Cell(5, 0)).ToHaveTextAsync("Item 5");
        await Expect(sample.RowHeader(5)).ToHaveCSSAsync("height", "44px");
        await Expect(sample.RowHeader(4)).ToHaveCSSAsync("height", "24px");
        await ReleaseSizeAsync(sample);
        await Expect(sample.RowHeader(5)).ToHaveCSSAsync("height", "44px");
        Assert.Contains("ResizeAsync", await sample.CallsAsync());

        await DragEdgeAsync(sample, sample.RowHeader(0), true, 20);
        await PressButtonAsync(sample, "Delete the first row");
        await Expect(sample.Cell(4, 0)).ToHaveTextAsync("Item 5");
        await WaitForSizesAsync(sample);
        await sample.Page.Mouse.UpAsync();
        await Expect(sample.RowHeader(0)).ToHaveCSSAsync("height", "24px");
        await Expect(sample.RowHeader(4)).ToHaveCSSAsync("height", "44px");
        Assert.DoesNotContain("ResizeAsync", await sample.CallsAsync());
    }

    [Fact]
    public async Task AnEdgeDraggedWhileACommitWaitsKeepsBoth()
    {
        var sample = await OpenHoldingCommitsAsync();
        await sample.Page.GetByLabel("AllowResizeColumns, AllowResizeRows").CheckAsync();

        await sample.Cell(0, 1).ClickAsync();
        await sample.Keyboard.TypeAsync("7");
        await DragEdgeAsync(sample, sample.ColumnHeader(1), false, 40);
        await sample.WaitForHeldCommitsAsync(1);
        await sample.Page.Mouse.UpAsync();
        await Expect(sample.ColumnHeader(1)).ToHaveCSSAsync("width", "140px");

        await sample.ReleaseCommitAsync(0);
        await Expect(sample.Cell(0, 1)).ToHaveTextAsync("7");
        await WaitForSizesAsync(sample);
        await Expect(sample.ColumnHeader(1)).ToHaveCSSAsync("width", "140px");
    }

    [Fact]
    public async Task ADraggedSizeGoesToDotNetWithTheSelectedLines()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(4, ["text", "text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, callsOf, answer } = window.script;
                const mouse = (type, moved) => document.body.dispatchEvent(new MouseEvent(type, { clientX: 100 + moved, clientY: 100 + moved, buttons: type === 'mouseup' ? 0 : 1, bubbles: true }));
                const select = (kind, from, to) => {
                    controller.selectHeader({ kind, index: from }, false);
                    controller.selectHeader({ kind, index: to }, true);
                };
                const drag = (axis, index, moved) => {
                    const before = callsOf('ResizeAsync').length;
                    controller.onEdgeDown({ axis, index }, { clientX: 100, clientY: 100 });
                    mouse('mousemove', moved);
                    mouse('mouseup', moved);
                    return callsOf('ResizeAsync')[before]?.join(' ') ?? null;
                };
                const calls = {};
                controller.moveTo(1, 1);
                calls.column = drag('col', 1, 30);
                calls.again = drag('col', 1, 30);
                calls.row = drag('row', 3, 10);
                calls.still = drag('row', 3, 2);
                select('column', 0, 1);
                calls.columns = drag('col', 0, -20);
                calls.besideColumns = drag('col', 2, 5);
                calls.rowOfColumns = drag('row', 0, 6);
                select('row', 3, 1);
                calls.rows = drag('row', 2, -100);
                calls.besideRows = drag('row', 0, 5);
                controller.selectHeader({ kind: 'all', index: 0 }, false);
                calls.allColumns = drag('col', 2, -500);
                calls.allRows = drag('row', 0, 5);
                const lefts = [controller.map.colLefts.join(' ')];
                while (callsOf('ResizeAsync').length > lefts.length - 1) {
                    answer('ResizeAsync');
                    await new Promise(resolve => setTimeout(resolve, 0));
                    lefts.push(controller.map.colLefts.join(' '));
                }
                return JSON.stringify({ calls, first: lefts[0], last: lefts.at(-1) });
            }
            """);

        Assert.Equal(
            """{"calls":{"column":"col 1 1 1 130 1","again":"col 1 1 1 160 1","row":"row 3 3 3 34 1","still":null,"columns":"col 0 1 0 80 1","besideColumns":"col 2 2 2 105 1","rowOfColumns":"row 0 0 0 30 1","rows":"row 1 3 2 16 1","besideRows":"row 0 0 0 35 1","allColumns":"col 0 2 2 24 1","allRows":"row 0 3 0 40 1"},"first":"0 80 240 264","last":"0 100 200 300"}""",
            result);
    }

    [Fact]
    public async Task ADraggedLineIsFollowedThroughTheMapsOfTheApp()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(5, ["text", "text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            async () => {
                const { controller, map, callsOf, answer } = window.script;
                const mouse = (type, moved) => document.body.dispatchEvent(new MouseEvent(type, { clientX: 100, clientY: 100 + moved, buttons: type === 'mouseup' ? 0 : 1, bubbles: true }));
                const start = index => {
                    controller.onEdgeDown({ axis: 'row', index }, { clientX: 100, clientY: 100 });
                    mouse('mousemove', 20);
                };
                const heights = () => controller.map.rowTops.slice(1).map((x, i) => x - controller.map.rowTops[i]).join(' ');
                const seen = {};
                start(2);
                controller.setMap(map(6), [{ axis: 'row', index: 0, count: 1 }], 1, 2);
                seen.inserted = heights();
                controller.setMap(map(6), [{ axis: 'col', index: 0, count: 1 }], 1, 3);
                seen.column = heights();
                mouse('mouseup', 20);
                seen.call = callsOf('ResizeAsync').at(-1).join(' ');
                controller.setMap(map(5), [{ axis: 'row', index: 0, count: -1 }], 1, 4);
                seen.waiting = heights();
                answer('ResizeAsync');
                await new Promise(resolve => setTimeout(resolve, 0));
                seen.answered = heights();
                start(1);
                controller.setMap(map(4), [{ axis: 'row', index: 1, count: -1 }], 1, 5);
                seen.deleted = [heights(), controller.drag];
                mouse('mouseup', 20);
                start(1);
                controller.setMap(map(4), [], 2, 6);
                seen.replaced = [heights(), controller.drag];
                mouse('mouseup', 20);
                seen.calls = callsOf('ResizeAsync').length;
                return JSON.stringify(seen);
            }
            """);

        Assert.Equal(
            """{"inserted":"24 24 24 44 24 24","column":"24 24 24 44 24 24","call":"row 3 3 3 44 3","waiting":"24 24 44 24 24","answered":"24 24 24 24 24","deleted":["24 24 24 24",null],"replaced":["24 24 24 24",null],"calls":1}""",
            result);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task DoubleClickingAnEdgeFitsTheColumnToTextsOutOfView(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);

        await DoubleClickEdgeAsync(sample, sample.ColumnHeader(2), false);

        await Expect(sample.ColumnHeader(2)).Not.ToHaveCSSAsync("width", "100px");
        await Expect(sample.ColumnHeader(1)).ToHaveCSSAsync("width", "100px");
        var width = (await SamplePage.RectAsync(sample.ColumnHeader(2)))[2];
        var shown = await ContentWidthAsync(sample, 2);
        await sample.ScrollSheetAsync(0, 1_000_000);
        await Expect(sample.Cell(999, 2)).ToHaveTextAsync("2,000");
        var longest = await ContentWidthAsync(sample, 2);

        Assert.InRange(width - longest, 0, 1);
        Assert.True(shown < longest);

        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", "100px");
        await sample.Keyboard.PressAsync("Control+y");
        await Expect(sample.ColumnHeader(2)).ToHaveCSSAsync("width", $"{width}px");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task DoubleClickingAnEdgeInsideAWholeSelectionFitsEachOfIt(string mode)
    {
        var sample = await OpenAsync("large-sheets", mode);
        await sample.ScrollSheetAsync(0, 1100);
        await Expect(sample.RowHeader(49)).ToHaveCSSAsync("height", "40px");
        await sample.RecordCallsAsync();

        await sample.Page.Locator(".mussel-sheet-corner").ClickAsync();
        await DoubleClickEdgeAsync(sample, sample.ColumnHeader(3), false);
        await Expect(sample.ColumnHeader(3)).Not.ToHaveCSSAsync("width", "100px");
        await DoubleClickEdgeAsync(sample, sample.RowHeader(48), true);
        await Expect(sample.RowHeader(49)).ToHaveCSSAsync("height", "24px");

        var widths = await sample.Page.EvaluateAsync<int[]>("() => [3, 12].map(x => document.querySelector(`.mussel-sheet-colhead-cell[data-c='${x}']`).offsetWidth)");
        Assert.True(widths[0] < widths[1], String.Join(", ", widths));
        Assert.Equal(["FitAsync", "FitAsync"], (await sample.CallsAsync()).Where(static x => x is "FitAsync" or "ResizeAsync"));

        await sample.Keyboard.PressAsync("Control+z");
        await Expect(sample.RowHeader(49)).ToHaveCSSAsync("height", "40px");
        await sample.Keyboard.PressAsync("Control+z");
        foreach (var column in new[] { 3, 12 })
        {
            await Expect(sample.ColumnHeader(column)).ToHaveCSSAsync("width", "100px");
        }
    }

    [Fact]
    public async Task TheBrowserMeasuresCellsAsItDrawsThem()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(3, ["text"]);

        var result = await sample.Page.EvaluateAsync<string>(
            """
            () => {
                const { controller, root } = window.script;
                root.classList.add('mussel-sheet', 'mussel-sheet-990');
                root.querySelector('style').textContent = '.mussel-sheet-990 .fs20 { font-size: 20px; } .mussel-sheet-990 .il2 { padding-left: calc(4px + 2em); } .wide { letter-spacing: 3px; }';
                const looks = [
                    { class: 'mussel-sheet-cell' },
                    { class: 'mussel-sheet-cell mussel-sheet-b fs20' },
                    { class: 'mussel-sheet-cell mussel-sheet-i il2' },
                    { class: 'mussel-sheet-cell wide' },
                    { class: 'mussel-sheet-cell', css: 'font-size:18px;font-weight:600;' },
                    { class: 'mussel-sheet-cell mussel-sheet-br-thick mussel-sheet-bb-medium' },
                    { class: 'mussel-sheet-cell mussel-sheet-ml' },
                    { class: 'mussel-sheet-cell mussel-sheet-ml mussel-sheet-va-b fs20 mussel-sheet-br-thick' },
                    { class: 'mussel-sheet-cell mussel-sheet-ha-c', check: 'mussel-sheet-cb' },
                    { class: 'mussel-sheet-cell mussel-sheet-ha-c', check: 'mussel-sheet-ct' },
                ];
                const text = 'First line\nThe second line is longer';
                const drawn = (look, set) => {
                    const cell = document.createElement('div');
                    cell.className = look.class;
                    cell.style.cssText = `position:absolute;line-height:1.4;--mussel-sheet-row-h:0px;${look.css ?? ''}${set}`;
                    if (look.check) {
                        const box = document.createElement('span');
                        box.className = look.check;
                        box.style.marginTop = 0;
                        box.textContent = text;
                        cell.append(box);
                    } else {
                        cell.textContent = text;
                    }
                    root.querySelector('.mussel-sheet-content').append(cell);
                    const box = cell.getBoundingClientRect();
                    cell.remove();
                    return box;
                };
                const ceil = value => Math.ceil(Math.round(value * 1000) / 1000);
                const styles = looks;
                const widths = controller.measure('col', { styles, blocks: looks.map((_, style) => ({ style, texts: ['a', text] })) });
                const heights = controller.measure('row', { styles, blocks: looks.map((_, style) => ({ style, width: 90, texts: [text] })) });
                return JSON.stringify({
                    widths: widths.join() === looks.map(x => ceil(drawn(x, 'width:max-content').width)).join(),
                    heights: heights.join() === looks.map(x => ceil(drawn(x, 'width:90px').height)).join(),
                    different: new Set(widths).size > 5 && new Set(heights).size > 4,
                    left: root.querySelectorAll('.mussel-sheet-measure').length,
                });
            }
            """);

        Assert.Equal("""{"widths":true,"heights":true,"different":true,"left":0}""", result);
    }

    [Fact]
    public async Task ASheetThatIsNotShownMeasuresNothing()
    {
        var sample = await OpenAsync("playground", "server");
        await sample.AttachScriptAsync(3, ["text"]);

        var result = await sample.Page.EvaluateAsync<int[]>(
            """
            () => {
                const { controller, root } = window.script;
                root.style.display = 'none';
                return controller.measure('col', { styles: [{ class: 'mussel-sheet-cell' }], blocks: [{ style: 0, texts: ['a'] }] });
            }
            """);

        Assert.Equal([0], result);
    }

    private static async Task PressButtonAsync(SamplePage sample, string label) =>
        await sample.Page.EvaluateAsync("label => [...document.querySelectorAll('button')].find(x => x.textContent.trim() === label).click()", label).ConfigureAwait(true);

    private static async Task<(int X, int Y)> EdgeAsync(ILocator header, bool rows)
    {
        var rect = await SamplePage.RectAsync(header).ConfigureAwait(true);
        return rows ? (rect[0] + (rect[2] / 2), rect[1] + rect[3] - 2) : (rect[0] + rect[2] - 2, rect[1] + (rect[3] / 2));
    }

    private static async Task DoubleClickEdgeAsync(SamplePage sample, ILocator header, bool rows)
    {
        var (x, y) = await EdgeAsync(header, rows).ConfigureAwait(true);
        await sample.Page.Mouse.DblClickAsync(x, y).ConfigureAwait(true);
    }

    private static Task<double> ContentWidthAsync(SamplePage sample, int column) =>
        sample.Page.EvaluateAsync<double>(
            """
            column => Math.max(...[...document.querySelectorAll(`.mussel-sheet-row .mussel-sheet-cell[data-c='${column}']`)].map(x => {
                const range = document.createRange();
                range.selectNodeContents(x);
                return range.getBoundingClientRect().width + 9;
            }))
            """,
            column);

    private static async Task DragEdgeAsync(SamplePage sample, ILocator header, bool rows, int moved)
    {
        var (x, y) = await EdgeAsync(header, rows).ConfigureAwait(true);
        await sample.Page.Mouse.MoveAsync(x, y).ConfigureAwait(true);
        await sample.WaitForEdgeAsync(x, y).ConfigureAwait(true);
        await sample.Page.Mouse.DownAsync().ConfigureAwait(true);
        await sample.Page.Mouse.MoveAsync(rows ? x : x + moved, rows ? y + moved : y, new() { Steps = 3 }).ConfigureAwait(true);
    }

    private static async Task ReleaseSizeAsync(SamplePage sample)
    {
        await sample.Page.Mouse.UpAsync().ConfigureAwait(true);
        await WaitForSizesAsync(sample).ConfigureAwait(true);
    }

    private static async Task WaitForSizesAsync(SamplePage sample) =>
        await sample.Page.WaitForFunctionAsync("() => document.querySelector('.mussel-sheet-layer > style').textContent === ''").ConfigureAwait(true);

    private static Task<string> LayoutAsync(SamplePage sample) =>
        sample.Page.EvaluateAsync<string>(
            """
            () => {
                const view = document.querySelector('.mussel-sheet-viewport').getBoundingClientRect();
                const lines = [];
                for (const e of document.querySelectorAll('.mussel-sheet-colhead-cell, .mussel-sheet-rowhead, .mussel-sheet-cell, .mussel-sheet-active, .mussel-sheet-fill')) {
                    const b = e.getBoundingClientRect();
                    if ((b.right > view.left) && (b.left < view.right) && (b.bottom > view.top) && (b.top < view.bottom)) {
                        lines.push([e.className.split(' ')[0], e.closest('[data-r]')?.dataset.r, e.dataset.c, b.x, b.y, b.width, b.height].join(' '));
                    }
                }
                return lines.sort().join('\n');
            }
            """);

    private static async Task ChooseAsync(SamplePage sample, string label, string item)
    {
        await sample.Page.Locator(".mud-input-control.mud-select").Filter(new() { HasText = label }).ClickAsync().ConfigureAwait(true);
        await sample.Page.Locator(".mud-popover-open .mud-list-item").Filter(new() { HasText = item }).ClickAsync().ConfigureAwait(true);
    }

    private static Task<bool> CoversAsync(SamplePage sample, string selector, float x, float y) =>
        sample.Page.EvaluateAsync<bool>(
            "([selector, x, y]) => [...document.querySelectorAll(selector)].some((e) => { const b = e.getBoundingClientRect(); return !e.hidden && (x >= b.left) && (x <= b.right) && (y >= b.top) && (y <= b.bottom); })",
            new object[] { selector, x, y });

    private static async Task DragFillAsync(SamplePage sample, int from, int to)
    {
        await sample.Cell(from, 1).ClickAsync().ConfigureAwait(true);
        await sample.Page.Locator(".mussel-sheet-fill").HoverAsync().ConfigureAwait(true);
        await sample.Page.Mouse.DownAsync().ConfigureAwait(true);
        await sample.Cell(to, 1).HoverAsync().ConfigureAwait(true);
    }

    private async Task<SamplePage> OpenWithMessagesAsync()
    {
        var sample = opened = await app.OpenBlankAsync().ConfigureAwait(true);
        await sample.Page.AddInitScriptAsync(
            """
            (() => {
                const parse = JSON.parse;
                JSON.parse = function (text, reviver) {
                    const value = parse.call(this, text, reviver);
                    for (const item of Array.isArray(value) ? value : []) {
                        for (const rule of item?.rules ?? []) {
                            rule.note = 'The first line of a message of four lines\nThe second line\nThe third line\nThe last line';
                            rule.message = 'A message longer than its column';
                        }
                    }
                    return value;
                };
            })();
            """).ConfigureAwait(true);
        await sample.Page.GotoAsync($"{app.BaseAddress}render-mode/{ForcedMode ?? "server"}?redirect=%2Fplayground").ConfigureAwait(true);
        await sample.WaitForSheetAsync().ConfigureAwait(true);
        return sample;
    }

    private async Task<SamplePage> OpenHoldingCommitsAsync()
    {
        var sample = await OpenAsync("playground", "wasm").ConfigureAwait(true);
        var commitMode = sample.Page.Locator(".mud-input-control.mud-select").Filter(new() { HasText = "CommitMode" });
        await commitMode.ClickAsync().ConfigureAwait(true);
        await sample.Page.Locator(".mud-popover-open .mud-list-item").Filter(new() { HasText = "Wait" }).ClickAsync().ConfigureAwait(true);
        await Expect(commitMode.Locator("input").First).ToHaveValueAsync("Wait").ConfigureAwait(true);
        await sample.HoldCommitsAsync().ConfigureAwait(true);
        return sample;
    }

    private async Task<SamplePage> OpenRejectingAPasteAsync(string validationMode)
    {
        var sample = await OpenAsync("playground", "wasm").ConfigureAwait(true);
        foreach (var (name, value) in new[] { ("CommitMode", "Wait"), ("ValidationMode", validationMode) })
        {
            var select = sample.Page.Locator(".mud-input-control.mud-select").Filter(new() { HasText = name });
            await select.ClickAsync().ConfigureAwait(true);
            await sample.Page.Locator(".mud-popover-open .mud-list-item").Filter(new() { HasText = value }).ClickAsync().ConfigureAwait(true);
            await Expect(select.Locator("input").First).ToHaveValueAsync(value).ConfigureAwait(true);
        }

        await sample.Page.EvaluateAsync(
            """
            () => {
                const proto = DotNet.DotNetObject.prototype;
                const invoke = proto.invokeMethodAsync;
                window.heldPastes = [];
                window.resent = [];
                proto.invokeMethodAsync = function (name, ...args) {
                    if ((name === 'PasteAsync') && (args[3] === false)) {
                        return new Promise((resolve) => window.heldPastes.push(() => resolve({ ok: false, error: 'Rejected', stored: false })));
                    }
                    if (name === 'PasteAsync') {
                        window.resent.push(JSON.stringify([args[0], args[1]]));
                    }
                    return invoke.call(this, name, ...args);
                };
            }
            """).ConfigureAwait(true);

        await sample.Cell(2, 1).ClickAsync().ConfigureAwait(true);
        await sample.DispatchClipboardAsync("paste", "5").ConfigureAwait(true);
        await sample.Page.WaitForFunctionAsync("() => window.heldPastes.length === 1").ConfigureAwait(true);
        await sample.Page.GetByRole(AriaRole.Button, new() { Name = "Insert at row 2" }).ClickAsync().ConfigureAwait(true);
        await Expect(sample.ActiveCell).ToHaveTextAsync("Active cell: B4").ConfigureAwait(true);
        await sample.Page.EvaluateAsync("() => window.heldPastes[0]()").ConfigureAwait(true);
        return sample;
    }

    private async Task<SamplePage> OpenAsync(string path, string mode) =>
        opened = await app.OpenAsync(path, ForcedMode ?? mode).ConfigureAwait(true);
}
