# MusselSheet specification

The behaviour of the sheet. Parameters, types, theme variables and limits are in [API.md](API.md).

## 📚 Terms

An input cell accepts user input. An input-disabled cell has `ReadOnly` or `Kind = Label`, and can still be selected and copied. A covered cell is a cell of a merged range other than its top left cell.

| State | Meaning | Entered by |
|---|---|---|
| Ready | The cell is selected | Loading, commit, cancel |
| Input | Typed text replaces the value. Arrows commit and move | A character, IME composition, Backspace, Ctrl+;, F2 in edit |
| Edit | The value stays and can be changed. Arrows move the caret | F2, double-click, Alt+Down, `BeginEditAsync`, F2 in input |
| Custom | The custom editor is open | F2, double-click, Alt+Down, ▼, `BeginEditAsync` on a `Custom` cell |

With `ReadyEnterMode.Edit`, Enter also starts edit or opens the custom editor.

While the sheet waits for C# (a `Wait` commit, a range paste, a fill, Ctrl+arrows, Ctrl+End, a row added by Enter, an insert, delete, hide or unhide, undo and redo with Ctrl+Z and Ctrl+Y, the edit text read from C# for F2, Alt+Down, a double-click, Enter with `ReadyEnterMode.Edit`, `BeginEditAsync` or Ctrl+Enter on a cell that is not drawn or while a change is on its way, and a cut until the clipboard takes the text), characters, arrows, Enter, Tab, Esc, Backspace, Delete, F2, Home, End, PageUp, PageDown, Ctrl+Z and Ctrl+Y are queued and run afterwards; in input and edit, a queued Backspace or Delete deletes one letter, with Ctrl or Alt too, and in edit, a queued arrow moves the caret by one letter, with Ctrl too. Other keys, the mouse and IME input are ignored; of those keys, the ready keys (Ctrl+A, Ctrl+D, Ctrl+R, Ctrl+;, Ctrl+:, Ctrl+Space, Shift+F10 and the menu key, as changed by `ReadyKeys`) are kept from the browser, and the others go to it. `SetActiveCellAsync`, `BeginEditAsync`, `CommitEditAsync`, `CancelEditAsync` and the selection set by `UndoAsync` and `RedoAsync` are queued with the keys in the order they come, and so are `SetActiveCellAsync` and the selection while a custom editor commits. A rejected commit drops them with the keys, unless the cell being typed was lost while the sheet waited (`Wait` in Commit and validation); then they run. Replacing `Sheet` while the sheet waits drops the keys queued until then, and keeps the calls. Keys before a custom editor opens are dropped. An answer from C# is awaited for up to 60 seconds, also for the viewport notice, the opening and the commit of a custom editor, and changes sent without waiting; after that the sheet goes on as when the call fails, and an answer that comes later does nothing. When the text read from C# gets no answer or fails, F2 and the others open no editor, Ctrl+Enter writes nothing and a cut clears nothing (when the read fails, it writes nothing to the clipboard either), and the queued keys run. A custom editor whose commit gets no answer stays open for another commit or a cancel; a failed commit closes it. C# may still carry out an operation the sheet gave up on, such as Ctrl+Z, an insert or delete of rows and columns, or a row added by Enter, and a `Wait` commit may be stored after `Canceled` was shown.

## 🧾 Sheet

Cells in one column can differ in kind, rules and style. By default rows are 24 pixels high and columns 100 wide. Row and column numbers start at 0. An address is `B2`, `B2:D5`, `B:D` (whole columns) or `2:4` (whole rows), with letters in either case and corners in any order; `*` is an open end in the second corner (`2:*`, `B2:B*`, `B2:**`) or the whole sheet. `ComputeRows` takes a whole column or rows that exist, and `Merge` a range without an open end. `sheet.Cells` is the whole sheet.

- `SetValue` stores any object as it is. `ReadOnly` limits the user, not the app.
- `GetValue<T>` converts on reading: `IConvertible` types, `DateTime` and `DateOnly`, `TimeSpan` and `TimeOnly`. It throws `InvalidCastException` when it cannot, also for an empty cell with a non-nullable `T`. `TryGetValue<T>` returns `false` instead.
- An error mark is a message on a cell; the value stays. A failed commit or `SetError` sets it. `SetValue`, `SetValues`, `ClearContents` and a valid commit remove it. A computed cell that failed is marked too, and holds no value (Computed cells).
- The first user change of a cell remembers the previous value as the original and starts a change mark. The mark ends when the value equals the original again, even if the app set it, and at `AcceptChanges`. App values start no mark.
- Error and change marks move with their row and column.
- `Changed` reports every change. Inside `BeginUpdate` they arrive as one `Reset` when the outermost scope ends.

| Text | Content |
|---|---|
| `Text` | The value formatted by kind and `Format`, then by `Formatter` |
| `EditText` | `InputText` if there is one, otherwise the edit form of the value |
| `InputText` | The committed text after normalization. Empty text, a date without a year, a corrected value and a value replaced in `CellCommitting` keep none. `SetValue`, `Sheet.Culture` and `Sheet.Options` remove it |

Edit form by kind: `Number` uses format `G`, without group separators, and a `double` or `float` is written as the `decimal` that `GetValue<decimal>` reads (15 or 7 digits), so it has no exponent; a value `decimal` cannot hold, out of its range or with digits it rounds away (such as `1E-30`), keeps its own `G`, and `GetValue<decimal>` cannot read it. `Date` uses `SheetCulture.EditDateFormat` if set, otherwise the culture's short date pattern with a 4-digit year, or `yyyy/MM/dd`, `MM/dd/yyyy` or `dd/MM/yyyy` by field order when the pattern has other characters than `y M d / . -`. `Time` uses `HH:mm`, or `HH:mm:ss` when seconds are not 0. `Checkbox` uses `true` or `false`, and nothing without a value. `List` and `AutoComplete` use the item's display text.

> Note: A sheet and its view follow `Sheet.Options`, and a view takes `Defaults` once, from the first sheet it shows. If it is not set, the sheet uses the registered options once a view shows it, so `Text` and `EditText` are then what the view shows; until then the sheet uses the built-in languages. To read text with no view, pass the registered options: `new Sheet(rows, columns) { Options = options }`.

### Rows and columns

| Inserting rows (columns alike) | `inheritSettings: true` (default) | `false` |
|---|---|---|
| Source | The row above; at the start, the old first row | None |
| Height | From the source | Default |
| Rule covering the source | Grows over the new rows next to it, or else is copied to them with the same priority | Not copied |
| Rule spanning the position | Grows | Is split around the new rows |
| Whole-column rule, whole-sheet rule, rule with an open end | Applies to the new rows | Applies to the new rows |

Values are never inherited. Deleting shrinks rules and drops empty ones. These methods are not undo steps.

### Merged cells

- Only the app merges. `Merge` keeps the top left value and error mark. The others are removed and do not return after `Unmerge`. A bound cell that gets covered gives its property the value of an empty cell (the default for a value type), and the binding writes nothing into a covered cell.
- `Merge` throws for a single cell, a range reaching outside the sheet (whole rows and columns included), and a partial overlap with another merge. Merges inside the range are absorbed. `Unmerge` ends every merge touching the range.
- The settings of the top left cell apply to the whole range.
- Inserting inside a merge grows it, and inserting at or before its first row or column shifts it. Deleting shrinks it, and a merge reduced to one cell ends.

## ⚙️ Settings

`Configure` adds a rule: a range with some settings. A cell uses all rules that contain it, in the order they were added.

- Later rules win item by item, and unset items keep earlier values. Each style item and border side is one item.
- `false` turns an option off (`ReadOnly = false`), `CellBorder.None` removes a border side, and an empty `MoveGroup` or `InputMessage` removes the earlier value.
- Without rules a cell is `Text`, editable, aligned `General` and vertically centered.

## 🧰 Cell kinds

| Kind | Value | Accepted input | Shown as |
|---|---|---|---|
| `Text` | `string` | Any text | The text |
| `Label` | Set by the app | None | The value as text |
| `Number` | `decimal` | Sign, digits, group and decimal separators of the culture. At least one digit, no exponent: `1,234`, `-1.5`, `.5`, `+7` | `Format`, or `G` |
| `Date` | `DateOnly` | See [Dates](#-dates) | `Format`, or `SheetCulture.DateFormat`, or the short date pattern |
| `Time` | `TimeOnly` | See [Times](#-times) | `Format`, or `HH:mm` |
| `Checkbox` | `bool` | Space, or a click on the box. `true` or `false` in any case from a paste or fill | A box, or `CheckedText` and `UncheckedText` |
| `List` | The item's `Value` | An item's value or display text, in any case and width. Any text without `Items` | The item's display text |
| `Mask` | `string` | Text that fits `Mask` | The text |
| `AutoComplete` | `string` | Any text. An item's value or display text, in any case and width, becomes the item's `Value` | The text, or the display text of the item with that value |
| `Custom` | Any | See [Custom cells](#-custom-cells) | `CustomDisplay`, or the value as text, with `Format` if formattable |

- Empty text is `null` in every kind. Text starting with `=` is ordinary text.
- A value of another type shows as text. In a `Checkbox`, anything but `true` or the text `true` in any case is unchecked. `Date` also shows `DateTime` and `DateTimeOffset`, and `Time` also `TimeSpan` and `DateTime`.
- Without `CheckedText` and `UncheckedText`, the text of a `Checkbox` is `☑` or `☐`, and `☐` for no value. `GetText`, `Formatter` and `CellDisplayContext.Text` get this text.
- With only one of `CheckedText` and `UncheckedText`, the other state shows nothing, and its click area is the size of the box.
- `Label` is not drawn like a read-only cell.
- `List` and `AutoComplete` match items in lower case one letter at a time, in the invariant culture; a letter whose lower case is longer, such as İ, stays as it is. Display texts are matched before values, and the first match is taken.
- When items show the same text, an item picked from the list is stored by its own `Value`, a fill copies the item of its source, and entering the text a cell already has keeps its value. Typed and pasted text takes the first of them.

| Rule | Applies to | Check |
|---|---|---|
| `Required` | All | Not empty |
| `Minimum`, `Maximum` | `Number`, `Date`, `Time`, and `Custom` with a `decimal`, `DateOnly` or `TimeOnly` value | Inclusive. A limit of another type is ignored |
| `MaxLength` | Strings, `Number` | Unicode characters, not UTF-16 units. In a `Number` cell, the digits of the text, leading zeros included; signs, group separators and the decimal point do not count, and the message is `SheetTexts.MaxDigits` |
| `MaxByteLength` | Strings | ASCII and Unicode's half-width forms count 1, others 2 |
| `CharacterRestriction` | `Text`, `Mask`, `AutoComplete` | Every character must be in the `SheetCharacterSet`. `SheetCharacters.Fullwidth` excludes ASCII and Unicode's half-width forms, `Halfwidth` allows only those, `Alphanumeric` and `Digits` are ASCII, and `None` lifts a restriction of an earlier rule. `JapaneseCharacters.Hiragana` and `Katakana` also allow `ー` and spaces, `Katakana` also `・`, and `HalfwidthKatakana` also the ASCII space. The value of an `AutoComplete` item is not checked |
| `Mask` | `Text`, `Mask` | `9` is a digit, `A` an ASCII letter, `X` either, and `\c` the literal `c`. Other characters are separators the input may omit or replace with an ASCII symbol: for `999-9999`, `1234567` and `123 4567` store `123-4567`. An empty editor shows the mask |
| `Pattern` | All but `Checkbox` | A regular expression over the whole text, read by the rules of JavaScript on both sides, so `\d` and `\w` are ASCII. A pattern those rules cannot read, or that .NET reads another way (`\p`, `\S` in a class, `\A`, `\z`, `\Z`, `\G`, `\e`, `[]`, class subtraction, and groups starting with `(?` other than `(?:`, `(?=`, `(?!` and `(?<`), is ignored on both sides. In .NET a match over 200 ms fails; the browser has no time limit, so avoid patterns that backtrack a lot, such as nested repetition like `(\w+\s?)+` |

## 🔁 From text to value

| # | Step | Detail |
|---|---|---|
| 1 | Line breaks | LF with `WrapText`, otherwise removed |
| 2 | Width | `Number`, `Date`, `Time`, `Checkbox` and masked cells: full-width ASCII becomes half-width, the ideographic space a space, the digits of every script `0` to `9`, `−` becomes `-`, bidirectional marks are dropped, the language's `Readings` apply, and the text is trimmed. `Date`: `DateReadings` also apply. `List`: trimmed only |
| 3 | Mask | Text that fits takes the mask's form. Other text fails at step 6 |
| 4 | Conversion | To the kind's value type. Empty text becomes `null`. A failure skips to step 7 |
| 5 | `Corrector` | Runs also for `null`, and returns the value to use. A corrected string is the text for step 6, and the edit text of a corrected value is the `Text` of steps 8 and 10 |
| 6 | Rules | The first failure wins: `Required`, `Minimum` and `Maximum`, `MaxLength`, `MaxByteLength`, `CharacterRestriction`, `Mask`, `Pattern` |
| 7 | `ErrorMessage` | Replaces the message of steps 4 and 6 |
| 8 | `Validator` | Runs when there is no error. Its message stays as it is |
| 9 | Binding | A bound value must fit the property |
| 10 | `CellCommitting` | Can change `Value` and `Error`, or set `Cancel` |
| 11 | `ValidationMode` | Decides what an error does |
| 12 | Store | Skipped when the value and error mark are unchanged. Otherwise stores them, then bindings and computed cells run |
| 13 | `CellCommitted` | Reports `OldValue`, `Value`, `Error` and `Reason` |

Step 2 is not a setting: it always runs on those cells, only to read the value. The sheet does not convert the text of `Text`, `AutoComplete` and `Custom` cells. To convert width or kana, an app uses a `Corrector`, for example with `Usa.Smart.Text.Japanese`:

```csharp
c.Corrector = static x => x.Value is string text
    ? KanaConverter.Convert(text, KanaOption.HiraganaToKatakana | KanaOption.HankanaToKatakana)
    : x.Value;
```

The browser runs steps 1 to 4, 6 and 7 first. For a cell with a `Corrector`, it checks only the type, so a rule that fails after the `Corrector` fails in C#: with `Optimistic` the sheet has already moved, and the value is stored with an error mark.

| Action | Steps | `Reason` |
|---|---|---|
| Typing, a popup pick, Ctrl+Enter | All | `Input` |
| Custom editor | From step 5, keeps no `InputText` | `Input` |
| Paste; Ctrl+D, Ctrl+R, fill handle; checkbox toggle | All | `Paste`; `Fill`; `Toggle` |
| Delete; cut | From step 10, with `null` | `ClearContents`; `Cut` |
| Undo; redo | Only 12 and 13 | `Undo`; `Redo` |
| `SetValue` and other app methods | None, and no events | |

## 🚦 Commit and validation

Focus moving to a focusable element outside the sheet commits without a move, and a `Stay` error there stores the value with an error mark. Moving to another window or clicking something that cannot take focus keeps the state.

| `CommitMode` | Behaviour |
|---|---|
| `Optimistic` | The browser checks the text and moves at once. C# runs the steps afterwards. Focus leaving the sheet always works this way |
| `Wait` | The browser checks the text, C# runs the steps, and the move follows the result. A rejected commit drops the queued keys, unless the cell being typed was deleted, covered or made input-disabled while the sheet waited; then the text is dropped and the queued keys run, with no move even for `Revert`. A stored commit whose cell was deleted while the sheet waited does not move either, and stays on the cell that took its place; a cell that was covered moves on past the merge, and one that was only made input-disabled still moves |

`CellSettings.ValidationMode` overrides the mode of the view.

| `ValidationMode` | Error in the browser check | Error only in C#, `Optimistic` | Error only in C#, `Wait` |
|---|---|---|---|
| `Stay` | Stays with the message, until fixed or Esc | Stored with an error mark | Stays with the message |
| `Revert` | Drops the text and moves | The old value stays, no mark | The old value stays, and moves |
| `AcceptAndMark` | Stored with an error mark, and moves | Stored with an error mark | Stored with an error mark, and moves |

- Text that cannot be converted is stored as a string.
- `Cancel` in `CellCommitting` stores nothing. The message is `Error`, or else the `Canceled` text. In `Optimistic` it becomes the error mark. In `Wait` the cell stays with the message, and a `Revert` cell moves.
- Text over 16 MiB in UTF-8 is not read, and nothing is stored. A range paste and Ctrl+Enter show the `TextTooLarge` text as their message, and a commit or paste of one cell is handled like `Cancel` with that text.
- A range paste, Ctrl+Enter, Ctrl+D, Ctrl+R and the fill handle run the steps per cell. `Stay` and `AcceptAndMark` store with an error mark, `Revert` leaves the cell, and a message gives the counts. These operations, range clears and cuts, and their undo and redo run inside `BeginUpdate`: `Changed` comes as one `Reset`, and computed cells run once at the end, after the `CellCommitted` handlers. They notify each cell, so a component that handles `CellCommitting` or `CellCommitted` renders for each cell (at once in WebAssembly); the view renders once at the end.
- If the active cell becomes input-disabled or hidden during input or edit, the typed text is dropped. Rows and columns the app inserts or deletes, also with `UndoAsync` and `RedoAsync`, move the active cell, the selection, the text being typed and the cells a fill handle drag copies with them; when the row or column being typed in is deleted, or the app replaces `Sheet`, the text is dropped, and when no cell of the drag is left, the drag ends. Any drag ends when no row or column shows. A replacement also ends a fill handle drag, and a commit, paste, cut, clear, fill, toggle, undo, insert or delete started before it changes nothing, and an app menu item chosen before it does not raise `MenuItemClicked`. A cut or checkbox click that waits for C# writes to the cells it was made on, wherever they moved, and writes nothing when they are gone. Operations the sheet sends before it hears of such an insert or delete follow it as well: they go to the cells they were made on, a range keeps the part that is left, and one whose cell or whole range is gone changes nothing. So do the copied text, the text an edit starts from, suggestions, a custom editor, the start of a Ctrl+arrow jump and the active cell the sheet reports. Clicks on cells and headers drawn before the sheet hears of the change do nothing. A Ctrl+Enter or cut that reads its text from C# writes nothing when rows or columns are inserted or deleted while it reads, and the cut then only copies. A custom editor commits to the cell it opened on, and to nothing if the app deleted it or replaced `Sheet`.
- When a handler of `CellCommitting`, `RowsInserting`, `RowsDeleting`, `ColumnsInserting`, `ColumnsDeleting`, `Pasting` or `Filling` inserts or deletes rows or columns, the operation follows its rows and columns, and is dropped when its cell is gone or its range is no longer one block. An insert from the menu needs only the row or column it inherits from, and a delete only the rows or columns it deletes.
- `SetActiveCellAsync` commits an edit first. `BeginEditAsync` works in ready. `CommitEditAsync` commits without a move.
- C# runs the operations from the sheet, `UndoAsync` and `RedoAsync` one at a time in the order they come, also across the views of one `Sheet`. An operation that comes while a handler of an earlier one runs waits for it, and a call that the handler awaits runs at once. An operation whose view is disposed while it waits for its turn, or that comes after, is dropped: a commit from the sheet is canceled, and `UndoAsync`, `RedoAsync` and the commit and cancel of a custom editor do nothing (`UndoAsync` and `RedoAsync` return `false`).
- An exception from a handler, or from a function of the settings such as `Validator`, `Corrector` or `SuggestionProvider`, called through the sheet reaches `ErrorBoundary`, as with an ordinary Blazor event, and the sheet treats the operation as failed. The cells a paste, a fill or a clear stored before the exception are one undo step.

## ⌨️ Keys

Ctrl also means ⌘, and `—` leaves the key to the browser. On an input-disabled cell, keys that start input or edit or clear the value do nothing. Characters do nothing on `Checkbox` and `Custom` cells. In ready, Shift with Home, End, PageUp, PageDown, Ctrl+Home, Ctrl+End or Ctrl+arrows extends the selection instead of moving.

| Key | Ready | Input | Edit |
|---|---|---|---|
| Character, IME, Space | Starts input. Space toggles a `Checkbox` | Types | Types |
| F2 | Starts edit or opens the custom editor | Switches to edit | Switches to input |
| Enter, Tab, with or without Shift | Moves | Commits and moves | Commits and moves |
| Esc | Ends the line around copied cells | Cancels | Cancels |
| Arrows | Moves | Commits and moves | — |
| Shift+arrows | Extends the selection | Commits and extends | — |
| Ctrl+arrows | Jumps to the data edge | Commits and jumps | — |
| Home, End | First, last column of the row | — | — |
| Ctrl+Home, Ctrl+End | The home cell, the last used cell | — | — |
| PageUp, PageDown | Moves a screen | Commits and moves | Nothing |
| Delete | Clears the cell or selection, without rules | — | — |
| Backspace | Starts input with empty text. The value stays until the commit | — | — |
| Alt+Down, Alt+Up | Alt+Down opens the popup or custom editor | Opens, closes the popup | Opens, closes the popup |
| Alt+Enter | Nothing | A line break with `WrapText` | A line break with `WrapText` |
| Ctrl+Enter | With a range, fills it with the active cell's edit text | Commits without a move, or fills the range | The same |
| Ctrl+D, Ctrl+R | Fill down, fill right | — | — |
| Ctrl+; | Starts input with today in edit form | Inserts today at the caret | The same |
| Ctrl+: | Starts input with the current time in edit form | Inserts the current time at the caret | The same |
| Ctrl+A | Selects all. The active cell stays | — | — |
| Shift+Space, Ctrl+Space | Selects the whole rows, or with Ctrl the whole columns, of the selection. The active cell stays | Shift+Space types a space, and Ctrl+Space is left to the browser | The same |
| Ctrl+Z; Ctrl+Y, Ctrl+Shift+Z | Undo; redo | — | — |
| Ctrl+C, Ctrl+X | Copy, cut | — | — |
| Ctrl+V | Paste | Inserts the first value at the caret | The same |
| Shift+F10, menu key | Opens the context menu | — | — |

- Ctrl+Enter with a range fills it with the typed text, and the selection and active cell stay. A browser-check error in a `Stay` active cell stops it.
- Ctrl+D with one row selected copies the row above, and with several copies the first row to the others. Ctrl+R does the same with columns. The source's edit text runs the steps of each target. The selection stays.
- The editor grows right with long text, and down with `WrapText`.

`ReadyKeys` applies in ready, `EditingKeys` in input and edit. A listed key acts as the default key of its `SheetCommands` value, and `null` leaves it to the browser. In input and edit, the default keys of `Undo`, `Redo`, `SelectAll`, `SelectColumn`, `FillDown`, `FillRight` and `Menu` are left to the browser, so a key set to one of them in `EditingKeys` does what the browser does for that key. Unlisted keys keep their action, so a command's default key still works unless it is also set to `null`. Write keys as `Ctrl+Alt+Shift+Key`, in any order and case, where `Key` is a character, `Space` or a `KeyboardEvent.key` name. A key is compared in capitals one character at a time; a character whose capital is longer, such as ß, stays as it is, and the ı key is written as I. `Control`, `Meta` and `Cmd` are read as `Ctrl`, and a key with another modifier never matches. When the same key is written twice, the last one wins. Default keys: `Edit` F2, `ClearContents` Delete, `Undo` Ctrl+Z, `Redo` Ctrl+Y, `SelectAll` Ctrl+A, `SelectRow` Shift+Space, `SelectColumn` Ctrl+Space, `FillDown` Ctrl+D, `FillRight` Ctrl+R, `Today` Ctrl+;, `CurrentTime` Ctrl+: (Ctrl+Shift+: where : needs Shift), `FillSelection` Ctrl+Enter, `Menu` Shift+F10, `OpenList` Alt+ArrowDown, `MoveNext` Enter, `MovePrevious` Shift+Enter, `TabNext` Tab, `TabPrevious` Shift+Tab, `Cancel` Escape, `NewLine` Alt+Enter.

## 🗾 IME

- Composition can start in ready, and its first character goes to the cell.
- During composition the sheet ignores every key, also in popups, and suggestions and auto complete wait until it ends.
- The Enter that confirms a composition does not commit. The next Enter does. A composition that fills the limit of `AutoAdvanceEnabled` does not move either.
- The IME window appears at the active cell. When the app moves the cell across the edge of the frozen part, the text box follows once the composition ends.
- `ImeMode.Off` sets `inputmode="url"` on input cells. The effect depends on the browser and the IME.

## 🧭 Movement

The first input cell that shows is active after loading, or the first cell that shows if there is none. The sheet does not take focus on loading; `FocusAsync` gives it. Calls made before JS is attached, such as `FocusAsync` in the first render, run after it in order. A move scrolls the cell clear of the headers and frozen parts.

| Key | Goes to |
|---|---|
| Enter with `Down` | The next cell below. Stops at the end of the column |
| Enter with `Right` | The next cell to the right, then by `RowEndMode` |
| Enter with `None` | Stays |
| Tab | The next cell to the right, then by `RowEndMode` |
| Shift+Enter, Shift+Tab | The same path backward |
| Arrows | The next cell. Stops at the sheet edge |
| PageUp, PageDown | The same column, by the visible rows minus one |
| Ctrl+arrows | From a filled cell with a filled next cell: the end of that run. Otherwise: the next filled cell, or the sheet edge. Empty means `null` or `""` |
| Ctrl+Home | The first cell outside the frozen parts. With `SkipReadOnlyMode.All`, the first input cell |
| Ctrl+End | The cell at the last row with data and the last column with data |

- `RowEndMode` at the last input cell of a row: `NextRow` goes to the first input cell of the next row that has one, and stops at the end of the sheet. `Stop` stays. With `LeaveSheet`, Tab commits and the browser moves focus out, and Enter stays.
- `SkipReadOnlyMode`: `EnterAndTab` makes Enter and Tab skip input-disabled cells, `All` also arrows, `None` neither. Home, End, PageUp, PageDown, Ctrl+arrows and clicks can stop on any cell.
- `Right`, `EnterAndTab` and `NextRow` together walk the input cells row by row and pass over rows without any.
- `TabReturnEnabled`: after Tab moved right in a row, Enter with `Down` goes below the column where the Tabs started. Shift+Tab, a Tab to another row and any other move end this.
- `MoveOrder` changes the order in which Enter and Tab go through a row or a move group (below).
- `TabStop = false`: Enter and Tab pass over the cell, with Shift too, in a selected range, in a move group, by the normal rules and by auto-advance. Arrows and clicks stop there, and it can be edited.
- A merge moves as one cell. A move into it stops at the top left cell, and a move out of it starts at its far edge. Covered cells are never stops.

**Selected range.** It comes first for Enter and Tab. They stay inside and cycle from the last cell to the first, and the selection stays. Tab goes row by row. Enter goes column by column with `Down`, row by row with `Right`, and not at all with `None`. Shift reverses. `SkipReadOnlyMode` applies. No row is added, and Tab does not leave the sheet.

**Move group.** It comes next. Cells with the same `MoveGroup` work like a selected range, without Tab return. `MoveGroupEndMode` of the sheet, or of the view when it sets one, says where the last cell of a group goes:

- `Cycle`: back to the first cell, and no row is added. From a cell without a group, Enter and Tab pass over cells that have one.
- `NextGroup`: to the first cell of the next group, in the order of the top left cells of the groups, row first. After the last group, the normal rules go on outside the groups, with `RowEndMode` and `LastRowEnterMode`. From a cell without a group, a move that meets a group enters it at its first cell, or at its last cell going backward. When the cell after the last group goes backward, it enters the last cell of the last group, and the cell before the first group enters the first cell of the first group, so the way back is the way forward reversed.

Arrows and the mouse ignore groups.

**Move order.** `MoveOrder` is a number for the order of Enter and Tab. Smaller numbers come first, equal ones keep the order of the sheet, and cells without a number come after those with one. Shift goes the same path backward.

- In a move group the numbers order the whole group, by Tab and by Enter with `Down` or `Right`.
- Outside the groups they order the cells of one row. Tab, auto-advance and Enter with `Right` go through a row in that order, and by `RowEndMode` on to the first cell of the next row in its order. Enter with `Down` stays in its column.
- With `NextGroup`, a group is entered at the first cell in its order and left from the last. The way outside the groups takes a group as cells without a number, so in a row with numbers it meets the group after the numbered cells. The number of a grouped cell does not count outside its group.
- A merge has the number of its top left cell. A selected range, arrows and the mouse ignore the numbers.
- Rows the user or the app inserts take the number with the other settings of the row, so the rows of a detail go in the same order. To choose the way by a value, the app switches `ReadOnly`, and Enter and Tab pass over the cell.

**Auto-advance.** In a `Text`, `Mask`, `AutoComplete` or `Number` cell with `AutoAdvanceEnabled`, typing in input that reaches exactly a limit commits and moves like Tab: `MaxLength` (digits for `Number`), `MaxByteLength` or a filled `Mask`, counted as the rules count them. A `Corrector` cell counts the typed text.

- Only typed characters move, queued ones included. Edit (F2, double-click), a composition, a paste, Ctrl+;, Ctrl+: and the rest of an auto complete do not, and text past the limit does not.
- Text with an error shows the message and stays, whatever the `ValidationMode`. `Wait` moves after C# accepts, and an error C# finds or a `Cancel` in `CellCommitting` stays the same way. Enter and Tab after it follow the `ValidationMode`.
- It follows the path of Tab, with Tab return, and adds no row. At a row end it follows `RowEndMode`, but stays in the sheet with `LeaveSheet`. Without a next cell it commits and stays. `MoveAfterReturnDirection` does not change it.

**Last row.** With `LastRowEnterMode.AddRow`, Enter in an input cell adds a row when it finds no next cell by the normal rules and `RowsInserting` does not cancel. With `Right`, that needs `RowEndMode.NextRow`. Each press adds one row: the key repeat of a held Enter stops on the last row. Shift+Enter and `None` add nothing. The row goes directly below the active row, with its settings and height, and Enter's move then runs again. The commit and the row are two undo steps, and undoing the row returns to the cell.

## 🖱️ Mouse

| Action | Result |
|---|---|
| Click a cell | It becomes active. In input or edit the commit comes first, and a `Stay` error keeps the state |
| Click a checkbox's box or text | It becomes active and toggles. The rest of the cell only selects |
| Double-click a cell | Starts edit or opens the custom editor. A `Checkbox` does not start edit |
| Click ▼ | Opens or closes the list or calendar, or opens the custom editor. ▼ appears beside an active `List` or `Date` input cell, and a `Custom` input cell with a template |
| Shift+click, drag | Extends the selection, and a drag scrolls at the edges. Shift+click in input or edit commits and moves instead |
| Click a header | Selects the row or column. The active cell goes to its first visible cell. Shift or a drag extends by whole rows or columns |
| Click the top left corner | Selects all. The active cell stays |
| Drag the right edge of a column header, or the bottom edge of a row header | Resizes the column or row (Column widths and row heights) |
| Double-click such an edge | Fits the column or row to its contents (Column widths and row heights) |

## 🔲 Selection

- Shift+keys, Shift+click and drags move one corner, and the active cell stays. Arrows and clicks end the range.
- A range grows until it holds every merge it touches. Shift+arrows step over a merge.
- `ActiveCellChanged` and `SelectionChanged` come together 50 ms after the last change. With no range, `Selection` is the active cell or its merge.

## 📋 Clipboard

Copy works in ready and uses the edit text. Read-only cells can be copied, and covered cells are empty.

| Copied | `text/plain` | `text/html` |
|---|---|---|
| One cell | The edit text, quoted as in a range, or CRLF for an empty cell | A one-cell table |
| A range | Tab-separated, CRLF after every row. A cell with a tab, a line break or a leading `"` is quoted, with `"` doubled | A table |

In the table, `Text`, `Mask`, `AutoComplete` and `List` cells carry `mso-number-format:"\@"`, line breaks become `<br>`, and tabs `&#9;`. Two or more spaces in a row, and one at the start or end of a line, are written as Excel writes them, with `mso-spacerun:yes` and `&nbsp;`.

After a copy, a moving dashed line in `--mussel-sheet-copy-color` marks the copied cells, and stops moving with `prefers-reduced-motion`. It stays while the selection moves and through pastes, and ends with Esc, input or edit, any other change from the sheet (a clear, a fill, a checkbox toggle, an insert or delete, a resize, a hide or unhide, undo and redo), a new `Sheet` or rows and columns the app inserted or deleted, and a copy or cut elsewhere on the page. A cut has no line, as it clears the cells at once, and a copy in another program does not end it.

> Note: `mso-number-format` makes Excel keep leading zeros and a leading `=` as text. Copying undrawn cells, and copying while a change is still on its way to C#, uses the asynchronous clipboard, and if the browser refuses, nothing is copied. Where there is no asynchronous clipboard, the drawn text is copied. A cut clears the cells only after the clipboard took them.

> Note: The edit text of a typed cell is the committed text: a cell committed as `1,234` copies as `1,234`.

> Note: Copy does not escape a leading `=`, so without the table Excel may read such text as a formula.

Cut copies and clears at once, without rules. Input-disabled cells are copied but not cleared.

Paste reads only `text/plain`. One trailing line break is dropped. Tabs separate cells, and CRLF, LF or CR separate rows. A cell that starts with `"` and has a closing `"` before a tab, line break or the end is quoted: it can hold tabs and line breaks, and `""` is a quote.

| Clipboard | Selection | Result |
|---|---|---|
| One value | One cell | Like typing and committing, without a move. On an error, `Stay` enters input with the text and message (`Checkbox` and `Custom`: the message only), `Revert` shows the message, and `AcceptAndMark` stores with an error mark |
| One value | A range | Every cell gets the value |
| A table | Any | Starts at the top left of the selection, whatever its size |

Range paste, in the last two rows:

- `Pasting` comes first, with `Range` and `Values`, and `Cancel` stops it. `Range` is the part inside the sheet, and `OverflowRows` counts all the rows past the last row, which can be as many as the lines of the text, so the app can decide on `AddRows` by it.
- Anything outside the sheet is cut, and a message gives the counts. No columns are added, and no rows unless the app sets `AddRows` in `Pasting`: then the rows past the last row, up to 10,000 in one paste, are added below it first, as Enter adds a row, and the rest are cut. `RowsInserting` comes before, and when it is canceled, or the range no longer reaches the last row, the paste is cut. The paste follows rows and columns that the handlers of `Pasting` and `RowsInserting` insert or delete elsewhere, and pastes nothing when they delete a row or column of the range or insert one inside it. The added rows take the settings and the height of the row above.
- Cells beyond a short row stay unchanged. Input-disabled and covered cells are skipped. Settings never change.
- The pasted range ends up selected, with the active cell at its top left. It is one undo step, the added rows included.

**Paste into new rows.** With `AllowInsertRows`, the context menu inserts rows above or below the selection and pastes into them, so no cell is overwritten.

- A table inserts its number of rows, whatever the size of the selection. One value inserts as many rows as are selected, and fills them across the selected columns. Both start at the left column of the selection.
- `Pasting` comes first. `Range` is the place of the new rows, `InsertedRows` their number, and `OverflowRows` is 0. `RowsInserting` comes next, and `Cancel` in either leaves the sheet as it is.
- The new rows inherit as rows inserted from the menu do, and the cells follow the range paste above. Rows past 10,000 in one paste and columns outside the sheet are cut, and a message gives the counts.
- It is one undo step.

In input and edit, paste inserts the first cell of the table at the caret. In custom it is left to the browser. The menu reads the asynchronous clipboard, then works the same; if that fails, a message asks for Ctrl+V, and for new rows, to insert them first.

## 🪣 Fill handle

The handle sits at the bottom right of the selection, in ready.

- A drag fills in one direction: the one with more overshoot, vertical on a tie. With `FillDirection` `Vertical` or `Horizontal`, only that direction counts, and with `Horizontal` a double-click does nothing. Ctrl+D and Ctrl+R stay as they are. Dropping inside the source does nothing, and Esc cancels.
- Holding Ctrl or Alt on release swaps copy and series.
- A double-click fills down while the column to the left (or else to the right, if the left is empty) has data, and stops before a row where the target has a value.
- `Filling` comes first, with `Source`, `Target` and `Toggled` (Ctrl or Alt swapped copy and series), and `Cancel` stops it. When the app sets `Values`, rows of values for `Target` from its top left, they are entered instead of the series below: each value becomes its edit text, as a series value does, and a cell whose value is null or missing stays unchanged. The names of days and months are the app's to add this way.
- Each target cell runs its own steps, and input-disabled and covered cells are skipped. Source and target end up selected, and the active cell stays. A fill is one undo step.

Each column, or row for a horizontal fill, is its own series:

| Source | Fill | With Ctrl or Alt |
|---|---|---|
| One number | Copy | Steps by 1 |
| Several numbers | By equal spacing, keeping the digits (`0.1, 0.2` to `0.3`). Otherwise a least-squares line | Copy |
| One date | Steps by 1 day | Copy |
| Several dates | With the same day and an equal month step, by months; a missing day becomes the last of the month (`1/31, 3/31` to `5/31`, backward `11/30`). Otherwise by equal spacing or a least-squares line in days | Copy |
| One text with a number | The last number steps by 1 (`A-001` to `A-002`) | Copy |
| Several texts with numbers | The same text: by spacing (`A-001, A-003` to `A-005`), or a rounded least-squares line. Different texts: repeats, adding 1 each round (`A1, B1` to `A2, B2, A3`) | Copy |
| Anything else | Repeats the source | Copy |

A `List` with `Items`, and an `AutoComplete` whose value is one of its `Items`, continue the display text. A cell whose next text is not the display text of an item gets a copy: `Sales` is copied, and `Q1` goes on to `Q4` when those are the items.

The number in a text is its last run of half-width digits, up to 18. Zero padding stays, and a negative result uses the absolute value. Filling up or left runs the series backward. A copy uses the source's edit text. Several numbers whose spacing or line `decimal` cannot hold are copied.

## 📑 Context menu

It opens by right-click, Shift+F10 or the menu key. A right-click outside the selection first selects that cell, row or column. In input and edit, the editor keeps the browser's menu, and a right-click elsewhere commits first. Popups and the custom editor keep the browser's menu.

| Opened on | Items |
|---|---|
| A cell | Cut, copy, paste, paste into new rows, row commands, column commands |
| Whole rows selected, or a row header | Cut, copy, paste, paste into new rows, row commands |
| Whole columns selected, or a column header | Cut, copy, paste, column commands |
| The top left corner | Selects all, then as for a cell |

- Row commands insert above, insert below, delete, hide and unhide. Column commands insert left, insert right, delete, hide and unhide. Each needs its `Allow…` parameter, and its label shows the count, except when unhiding. Paste into new rows goes above or below, and needs `AllowInsertRows`.
- Cut and both kinds of paste are disabled when the range has no input cell. Delete and hide are disabled when no other row or column shows, and unhide when none of the selected ones is hidden.
- `Menu.Hidden` hides `cut`, `copy`, `paste`, `pasteRowsAbove`, `pasteRowsBelow`, `insertRowsAbove`, `insertRowsBelow`, `deleteRows`, `hideRows`, `unhideRows`, `insertColumnsLeft`, `insertColumnsRight`, `deleteColumns`, `hideColumns` or `unhideColumns`. `Menu.Items` adds items at the end, and a click raises `MenuItemClicked`.
- Up and Down go to the next enabled item and wrap. Home and End go to the first and last. Enter and Space run the item. Esc and Tab close. Other keys close it and then act normally. Opening by key highlights the first enabled item.
- A click outside, focus leaving, a window resize or IME composition closes it.

`RowsInserting`, `RowsDeleting`, `ColumnsInserting` and `ColumnsDeleting` come first, and `Cancel` stops them. New rows and columns inherit from the first selected one when inserted above or left, and from the last when below or right. The inserted part, as wide as the old selection, ends up selected, with the active cell in its first row or column. After a delete, the same position stays selected.

## 📐 Column widths and row heights

With `AllowResizeColumns`, the right edge of a column header can be dragged, and with `AllowResizeRows`, the bottom edge of a row header. The sheet shows the new size during the drag, and the release stores it in `SheetColumn.Width` or `SheetRow.Height`.

- The smallest size is 24 pixels for a column and 16 for a row, or the size before when that is smaller. There is no largest size. A row or column of size 0 has no edge.
- With whole columns selected, dragging the edge of one of them gives all of them the same width on release. Whole rows work alike.
- A drag starts after 3 pixels, and Esc ends it without a change. In input or edit the commit comes first, and a `Stay` error keeps the state.
- The drag follows its row or column when the app inserts or deletes others, and ends without a change when the app deletes it or replaces `Sheet`.

A double-click on an edge fits the column or row to its contents, also to cells that are not drawn. With whole columns or rows selected, each of them fits its own contents.

| Fitted | Size |
|---|---|
| A column | The widest of its header and the shown texts of its cells. With `WrapText`, a cell counts as its longest line. Of the cells with the same font, `CssClass` and indent, the 20 longest texts are measured, by the count of `MaxByteLength` |
| A row | The highest of its cells, but not lower than `DefaultRowHeight`. With `WrapText`, a cell counts at the width of its column, and the others as one line |

- Merged cells, cells of `CustomDisplay` and ▼ are not measured. A column leaves out its cells in rows of size 0, and a row its cells in columns of size 0. A row without text keeps its height, and a column without text keeps its width unless its `Header` is set.
- The smallest sizes are the same as for a drag. A sheet that is not shown keeps its sizes.

Each drag or double-click is one undo step and one `Changed`. `DefaultColumnWidth` and `DefaultRowHeight` stay.

> Note: Web fonts still loading are not waited for, so a double-click before they arrive measures the font shown until then.

## 🙈 Hidden rows and columns

`Hidden` of `SheetRow` and `SheetColumn` hides a row or column, and its `Height` or `Width` stays for when it shows again. With `AllowHideRows` and `AllowHideColumns`, the user hides and unhides the selected ones from the context menu, or with a key the app gives to a command such as `SheetCommands.HideRows` in `ReadyKeys`. These commands have no default key.

- Unhiding shows the hidden ones inside the selection, so select across them. When the user can unhide them, the headers have a double line where they are.
- No move, click or start stops on a hidden cell. When the active cell is hidden, the next cell that shows becomes active, or the last one at the end.
- A selection may hold hidden rows and columns, and copy, paste, fill and clear include them. Protect values that must stay with `ReadOnly`.
- A merge shows, and moves stop on it, while one of its rows and one of its columns show.
- A border on the far side of hidden rows or columns is drawn where they are. If the cell beside them has one too, the wider is drawn.
- Resizing and fitting several rows or columns leaves the hidden ones as they are. An inserted row or column is not hidden.
- Rows and columns of size 0 are passed over in the same way, but have no double line, and unhiding does not show them.

Each hide or unhide by the user is one undo step and one `Changed`. Undo and redo do not hide or delete the last rows or columns that show.

## ⏪ Undo

Each view has its own history, up to `UndoLimit`. A new `Sheet` clears it, and so does a binding that changes what the cells or rows show: a new binding, a replaced list, a reset, a replaced item, or `Refresh()` that changes which item a row shows. Each user operation is one step: value changes, rows or columns the user inserted, deleted, hid or unhid, and sizes the user changed. Anything the app does, binding updates and computed values are not recorded.

- A value step restores the value, `InputText` and error mark, and selects the cell, or for a range operation the whole operated range. It raises `CellCommitted` with `Undo` or `Redo`, runs no rules and raises no `CellCommitting`. It runs inside `BeginUpdate`, as range operations do (Commit and validation).
- A structure step brings back the same rows and columns with values, error marks, sizes, settings and merges, and restores the selection, which follows its rows and columns; where the app deleted one at its edge, it stays at the same row or column numbers. It raises no `RowsInserting` or similar events. A bound cell shows the current value of its property, except that one with an error mark keeps its value and mark when the property has not changed meanwhile.
- A size step restores the sizes, and a hide or unhide step what was hidden, and the selection stays.
- Steps follow their rows and columns through the app's inserts and deletes. A returning row or column goes back to its place also when the ones around it are gone, and above rows the app inserted right there. A cell that is gone or covered by a merge is skipped. A returning row puts its values back into their columns: a column inserted meanwhile stays empty, and the value of a deleted column does not return.
- Rules the app appended after a structure step stay. The rules a step remembers follow the rows and columns the app inserts and deletes later, rows a detail adds with `inheritSettings: false` included, so returning rows get their own settings back. When new rows take their settings from the rows of a step, that step and the steps behind it forget them, and returning rows inherit from an adjacent row. The merges a step remembers always follow. Merges the app adds or removes after the step stay that way, and the step puts back only its own merges that overlap no other merge.
- When the app inserted rows between the rows of a step, undo and redo take away and bring back the rows of the step around them, as one step, and the rows of the app stay.
- When the app deletes every row between the places of two returning rows, nothing tells which of them was above, so they come back in either order. When two views of one `Sheet` both delete and bring back rows or columns, adjacent ones can come back in the other order, and a returning row can take the settings of an adjacent row instead of its own.
- A structure step does nothing if the app removed one of its rows, merged cells across the place they go back to, or a row it would remove shows an element of a read-only list. After an undo or redo with rows of the app between the rows of a step, this holds for each run of adjacent rows on its own, so the other runs still go or come back.

## 🔽 Popups

Popups appear below the cell, or above when there is no room. Focus stays in the editor. Alt+Down also closes an open popup. A click on an item or day commits without a move. The mouse over an item or day only shades it with `--mussel-sheet-hover-bg` and does not move the highlight, so Enter and Tab commit the highlighted one.

| Key | List, suggestions | Calendar opened by Alt+Down or ▼ |
|---|---|---|
| Up, Down | Previous, next item | Same day of the previous, next week |
| Left, Right | The caret in edit. In input they commit and move | Previous, next day |
| PageUp, PageDown | 8 items up, down | Previous, next month |
| Enter, Tab | Commits the highlighted item and moves. Without one, the typed text | Commits the highlighted day and moves |
| Esc | Closes. A second Esc cancels | Closes. A second Esc cancels |

- **List.** Alt+Down and ▼ show all items, with the current one highlighted, also among items that show the same text. Typing filters on value or display text in any case and width, prefix matches first, and highlights the first. With no match the popup closes.
- **Auto complete.** For non-empty text, suggestions appear 250 ms after typing stops or a composition ends. Alt+Down shows them at once, also for empty text. Opened from a selected cell, Alt+Down and ▼ ask with an empty text, so every candidate shows whatever the cell holds, as with a list; in an edit they ask with the typed text. A newer request cancels the older one. Without `SuggestionProvider`, `Items` is filtered like a list. Without completion nothing is highlighted at first, so Enter commits the typed text.
- **Completion.** With `AutoCompleteEnabled`, typing with the caret at the end of an auto complete cell completes the text with the first candidate whose display text starts with it, in any case and width. The cell shows the candidate, the typed part in its case and width and the rest selected, and the candidate is highlighted. `Items` complete at once. `SuggestionProvider` completes when its answer comes and the typed text has not changed; an Enter before that commits the typed text.
  - Enter, Tab, Left and Right in input, Ctrl+Enter and leaving the cell commit the shown text, also before the popup appears. A typed character replaces the rest.
  - Up and Down show the rest of the highlighted candidate, or only the typed text when it does not start with it. Up past the first item shows the typed text.
  - Backspace and Delete remove the rest and the highlight, and show the text as typed. The first Esc does the same and closes the popup, and the second cancels.
  - No completion comes after Backspace or Delete until the next character, during a composition, for a paste, Ctrl+; or Ctrl+:, with a selection or the caret elsewhere, for empty text, or when the typed text fills the limit of `AutoAdvanceEnabled`.
- **Calendar.** Days outside `Minimum` and `Maximum` cannot be picked. The highlight starts on the cell's date or today, or else the nearest allowed day. Buttons change the month or pick today.
- **Marks of days.** With `DayMark`, the calendar asks C# for the marks of the 42 days of each month it shows: `Label` is the tooltip of the day, `Color` the color of its date, and `Off` fills it with `--mussel-sheet-off-bg`. Today, the picked day and days outside the month keep the color of their date, and days outside the month get only `Label`. A color is used with the limits of cell colors.
- **Calendar in edit.** F2 and double-click show a calendar that only follows the typed date: keys edit the text and Esc cancels. Alt+Down makes it the keyboard calendar. Clicks work in both.

## 🧩 Custom cells

The `CustomEditor` template opens with F2, double-click, Alt+Down or ▼, never by typing. `Editor` of the cell arrives as `context.Name`. Without a template the cell cannot be edited, but Delete and paste still work. Focus goes to the element with `autofocus`, the first focusable element, or the editor.

- Enter (not with Alt or Ctrl, not on a button or link), Tab and Shift+Tab commit `context.Value` and move. Where Tab leaves the sheet (`LeaveSheet`), focus then goes to the next focusable element outside the sheet in document order (Shift+Tab: the previous one). Esc cancels. Keys the template handled with `preventDefault`, also with Blazor's `@onkeydown:preventDefault`, stay with it.
- `context.CommitAsync` commits without a move, and returns whether it stored without an error. `context.CancelAsync` cancels.
- A click on another cell commits and moves. Focus leaving the sheet commits, and a `Stay` error there stores the value with an error mark, as in a cell. The focus stays where it went.
- On an error, `Stay` keeps it open with the message in `context.Error`, and focus returns to the element it was in before the commit, or else goes as on opening. `Revert` closes it with the old value, and `AcceptAndMark` closes it with an error mark.

## 🧷 Binding

`Bind` links cells to an object and leaves the cell settings to the app.

- At binding, the property value goes to the cell.
- Every value change goes to the property at once, also inside `BeginUpdate` and from `SetValue`. If the property then reads differently, the cell shows that.
- `INotifyPropertyChanged` and `INotifyCollectionChanged` update the sheet. `Refresh()` shows plain objects again. `Dispose()` ends the link, and values stay.
- Conversion follows `GetValue<T>`, and an enum is read from text in any case. An empty cell writes `null`, or the type's default, which the cell then shows. A fraction does not fit a whole number. A date written to a `DateTime` property keeps the time and kind of its value (0:00 without a value), and a time keeps the date and kind (without a value it does not fit).
- In a commit, a value that does not fit is an error with a message for the property type, and a property without a public non-`init` setter gives `NotEditable`, as does a value typed for a `DateTimeOffset` property, which is only shown (an empty cell still writes `null` or the type's default). A value from the app that does not fit is not written.
- A setter's exception message becomes the error mark after the value is stored, whatever `ValidationMode` and `CommitMode` are. It does not reach the result of the commit, so `Wait` still moves, and it is not in `CellCommitted.Error` or the result of `context.CommitAsync`; to check a value before it is stored, use `Validator` or `CellCommitting`. The exceptions of a getter and of the parameterless constructor of a new element reach the caller as they are, not wrapped in `TargetInvocationException`, after the computed cells and `Changed`.
- Cells follow their row and column. A cell whose row or column is deleted rests until undo.

`Rows` maps the rows of a range to list elements from the top. The range must be inside the sheet, and each `Column` inside the range.

| Event | Result |
|---|---|
| Fewer, more elements than rows | The other rows stay empty; rows are inserted like the detail rows, or like `InsertRows` with `inheritSettings: false` when no detail row is left (Rows and columns) |
| A value entered in an empty row | A new element at that position, from `Create` or the parameterless constructor; a value a computation writes adds none. Blank columns show the element's values |
| A value cleared in a row | It stays an element |
| The app adds an element | The next empty row after the previous element, or an inserted row |
| The app removes an element | Its row is deleted, and a new empty row at the end keeps the original count |
| The app replaces an element, resets or replaces the list | The row, or all rows, show it |
| A row inserted below a detail row, or above the first | It joins the detail as an empty row. Between two details, it joins the upper one, and an empty detail counts as being at its place. Rows a detail adds for its elements join only that detail, and an empty detail at that place stays above them when that detail is below it (when both are empty, the bound ranges decide) |
| The user deletes a row | Its element leaves the list. Undo returns it to the same position of the same detail |

A read-only list gets no new elements, and the user cannot delete the rows of its elements. When the app deletes such rows, the elements stay in the list and later changes of the list no longer match the rows. Without `Create` or a parameterless constructor, binding throws.

> Note: If the user deletes every row of the detail, it has no rows left, and its place stays below the rows that were above it, also when undo puts them back. The rows it adds there also join the computed ranges that lost every row with it. An app can keep one with `RowsDeleting`.

## 🧮 Computed cells

`Compute` targets one cell, and `ComputeRows` one column of rows.

| Item | Rule |
|---|---|
| Watched | The listed cells and ranges. In `ComputeRows`, a column name means the same row, and an address the same cell for every row |
| Reading | `Get<T>` and `Values` take the name given at registration, in any case, even after rows move. Other names throw. `Get<T>` reads the first cell, and gives the default when it has no value or does not convert |
| Target | One column inside the sheet, or an exception. Read-only by a rule added at registration. A later `ReadOnly = false` opens it |
| Runs | At registration, and after a watched value changes and the bindings have followed it. Inside `BeginUpdate`, once at the end, before the `Reset`. `ComputeRows` runs only changed rows, or all rows when an address changes |
| Chains, loops | A computed value can be watched by another computation, which runs once after all those it watches, in any order of registration. Computations watching each other, also through different rows, stop after one pass in the order of registration, so a cell can keep a result of the values before it, or a failure whose cause is gone. When a setter or a `Changed` handler changes a watched value, or adds rows to a range, after a computation has run, it runs again, and so do those that read it, up to 10 passes for a change; the values of the last pass then stay |
| Result | Stored like `SetValue` when it differs: no undo step, no change mark. Undo recomputes from the restored values |
| Bound to a property | The computation decides the value, whichever of the two is set up first. The result is written to the property, and a property that the app changes gets it back, once also when a watched value changes with it. A value the setter changes, such as by rounding, shows in the cell. A property without a setter is not written. The error mark of a result that the setter refused goes when the property takes it later. A failed cell writes `null`, or the default of a value type (`0` for `decimal`), and stays empty. Computed values add no elements, and rows without one keep them. After `Dispose()`, the binding works as in other cells |
| Failures | When the function throws, the cell becomes empty with an error mark, the `ComputeFailed` text, which `GetError` also reads. A computation that reads a failed cell with `Get<T>` or `Values` fails too, except its own cell and those of its rows that are about to run again, and one that does not read it goes on. The mark goes when the values are right again. The error marks of input are not passed on. `SetError` replaces the text until the next failure, and the cell stays failed |
| `Sheet.ComputeFailed` | Comes with `Address` and `Exception`, once for each cell whose function threw, after all computations have run. Cells that failed by reading another are left out. For those that fail inside `FromDesign`, it does not come |
| Exceptions | Reading a name not given at registration, and a getter of a bound property, reach the caller. With such a name the cell keeps its value, and with a getter the cell shows the result. So does an exception of a `ComputeFailed` handler, after the event has come for every cell. The other rows and computations run, `Changed` comes and the operation becomes an undo step, and then the first exception is thrown, to `ErrorBoundary` through the sheet. `CellCommitted` does not come. At registration, the computation is not added |
| Growth | Ranges of two or more rows and `ComputeRows` targets take rows inserted inside them, directly below the last or directly above the first. When all their rows are deleted, they take rows inserted where those rows were, below the rows that were above them, also when undo puts those rows back, and a `ComputeRows` target makes them read-only again. A row that joins a `ComputeRows` target from outside, with settings from a row that is not in it, takes `ReadOnly` from the computed cell next to it. A row a detail adds for its elements joins only a range of that detail: one next to its rows, or one that lost every row where that detail is empty. A single cell follows that cell. Deleted rows return with undo, only to the ranges they were in |
| `Refresh()`, `Dispose()` | Runs it again. Stops it, and the values and read-only rule stay. Inside `BeginUpdate`, when a result waits to go back to its property, the waiting computations run first |

## 💾 Design

- Saved: row and column counts, default sizes that differ from 24 and 100, culture name, frozen counts, `MoveGroupEndMode` when not `Cycle`, heights, widths, `Hidden` and headers set on rows and columns, rules in order, merges, `Label` values, and computations. With `includeValues`, all values.
- Not saved: error marks, change marks, `InputText`, undo history, parameters of the view, functions not in `SheetFunctions`, with the computations using them, and computations whose cells or read cells were deleted, whose read columns have a column inserted between them, or whose rows have a gap (a row that came back between them by Undo).
- Functions are saved by name, and `FromDesign` takes them from the same `SheetFunctions`. Names are unique across all function kinds, and adding a name again replaces it.
- Character sets are saved by `Name`. `FromDesign` takes them from `SheetFunctions` (`AddCharacterSet`) first, then from the built-in ones.
- A computation saves the name it reads, and the current address when different. A loaded sheet computes at once, and the read-only rule comes from the saved rules. A range registered with two or more rows grows after loading, even when it has one row left.
- Loading throws `JsonException` for a property it does not know or a `null` where a value is needed, also as an item of a list, `NotSupportedException` for an unknown `version`, `InvalidOperationException` for a function name without `SheetFunctions`, `KeyNotFoundException` for a name not in it, and the exceptions of `Merge` for a merge, such as `ArgumentOutOfRangeException` for one with an open end.
- JSON: camelCase names, no `null` items, LF line breaks. Ranges use addresses, and `*` is the whole sheet. Enums use camelCase names. `characterRestriction` is a name. Limits are text (`0`, `2026-01-01`, `09:00:00`). Values have a type: `text`, `number`, `date`, `time` or `check`. A value none of them holds (a negative `TimeSpan` or one of a day or more, a number `decimal` cannot hold exactly) is written as `text`. A `double` or `float` is written with the shortest digits that read back as the same value; it is loaded as a `decimal`, so its edit text and `GetValue<decimal>` can then have more digits than the 15 or 7 they had (`0.1 + 0.2` becomes `0.30000000000000004`). A `DateTime` is written as its date, as is a `DateTimeOffset` at its own offset, and a `TimeOnly` or a `TimeSpan` within a day as a time to the second, as `Date` and `Time` cells hold them. The invariant culture is an empty name.

> Note: Saving finds a name from the delegate, so attach the delegate returned by `SheetFunctions`. The JSON is not escaped for HTML.

## 🌐 Languages

The code of the sheet knows no language. A language is data of one shape, registered in `Cultures`, and it reaches the browser only as data: a language has no script of its own. English and Japanese are built in and need no registration. Japanese is the model for another language: it uses only the public API, so an app adds a language the same way, in any assembly, and can also change or remove a built-in one.

| Follows | What |
|---|---|
| `Sheet.Culture` | Shown and edit text, number and time separators, date field order, calendar names, and all of `SheetCulture` except `Texts` |
| `CurrentUICulture` | `SheetTexts` messages and menu labels, `SheetMenuItem.Texts` |

`Cultures` is searched item by item from the culture to its parents (`ja-JP`, `ja`, then the empty name). An item not set or empty does not count, and an item found nowhere comes from .NET. `DateForms` and `TimeForms` are read from all of them, the culture's first. `Texts` is one item, so a culture that sets `Texts` takes every text from it: start from the texts of the language, as in `JapaneseTexts.Default with { Required = "…" }`. Built in: the empty name has `SheetTexts.English` and the forms of English dates and times, and `ja` has `JapaneseLanguage.CreateCulture()` from `MusselSheet.Languages.Japanese`. Configure the options before the first sheet is shown.

### What every language shares

Only what Unicode and `CultureInfo` decide.

| Item | Rule |
|---|---|
| Width | Full-width ASCII (U+FF01 to U+FF5E) and the ideographic space read as half-width, and `”’￥` are not among them. Half-width means ASCII and Unicode's half-width forms |
| Digits | The decimal digits of every script (`۱۲۳`, `๑๒๓`) read as `0` to `9` |
| Minus | `−` reads as `-`, because many cultures show it |
| Bidirectional marks | U+200E, U+200F and U+061C are not read, because many cultures show them around signs and separators |
| Numbers | The culture's decimal and group separators. When the group separator is a space, the plain, no-break and narrow no-break spaces are all accepted. When both separators are the same, there is no grouping |
| Times | `:` and the culture's separator |
| Dates | The field order of the culture, and a space after `.` and a final `.` (`5. 11. 2025.`) |
| Calendar | A value is always a Gregorian date, and a culture whose default calendar is another one is used with the Gregorian calendar |

`Mask`, `MaxByteLength` and `CharacterRestriction` work in every culture.

### What a language brings

| `SheetCulture` | Use | Japanese |
|---|---|---|
| `Texts` | `SheetTexts`. `CharacterSets` holds the message of each character set by name | `JapaneseTexts.Default` |
| `DateFormat`, `EditDateFormat` | The shown and edit formats of a date. The edit format must be one the language reads | Not set |
| `FirstDayOfWeek` | The first day of the calendar | Not set |
| `Eras` | `SheetEra`: `Name`, `ShortName`, `Initial`, `Start`, and `FirstYear`, the number of the start year (1 by default) | Meiji to Reiwa |
| `EraFirstYear` | `SheetEraFirstYear`: the text for an era's first year, and the unit it stands before | `元`, `年` |
| `DateForms` | The forms of dates it reads. See below | See below |
| `TimeForms` | The forms of times it reads. See below | `H時m分`, `H時m分s秒` |
| `Readings` | A `SheetCharacterMap` applied in step 2 | `ー ‐ ―` to `-` |
| `DateReadings` | The same, for `Date` cells only | `・` to `/` |

Calendars with the same months as the Gregorian one are era tables: Japanese eras, Minguo (`new SheetEra("民國", "民", "", new DateOnly(1912, 1, 1))`) and the Buddhist year (`new SheetEra("พ.ศ.", "พ.ศ.", "", new DateOnly(1, 1, 1)) { FirstYear = 544 }`). Calendars with other months, such as the Persian, Hijri and Hebrew ones, are not supported, and such a culture shows Gregorian dates.

Character sets are cell settings, so they work in any culture. `new SheetCharacterSet(name, characters)` takes characters and ranges in one string (`"0-9A-Za-z"`), a reversed range is an error, and `Message` is its message when `SheetTexts.CharacterSets` has none. Only the sets a sheet uses reach the browser. `new SheetCharacterMap(from, to)` pairs characters by position (`"ёЁ"` to `"еЕ"`), and a single character in `to` takes every character of `from`.

```csharp
public static class KoreanLanguage
{
    public static SheetCharacterSet Hangul { get; } = new("hangul", "가-힣 ") { Message = "한글로 입력하세요." };

    public static MusselSheetOptions AddKorean(this MusselSheetOptions options)
    {
        options.Cultures["ko"] = new SheetCulture
        {
            Texts = new SheetTexts { Required = "값을 입력하세요." },
            DateForms = { "yyyy년 M월 d일", "M월 d일" },
            TimeForms = { "tt h:mm" }
        };
        return options;
    }
}
```

## 📅 Dates

The `DateForms` of the culture and its parents are read first, the culture's first. Then, in every language, separators are `/`, `-` and `.`. The date must exist. The field order comes from the culture's short date pattern.

| Form | Year-month-day | Month-day-year | Day-month-year |
|---|---|---|---|
| 4-digit year first | `2025/11/5` | `2025/11/5` | `2025/11/5` |
| Full | `25/11/5` | `11/5/2025`, `11/5/25` | `5/11/2025`, `5/11/25` |
| No year | `11/5` | `11/5` | `5/11` |
| Digits | `20251105`, `251105`, `1105` | `11052025`, `110525`, `1105` | `05112025`, `051125`, `0511` |

A 2-digit year from `00` to `29` is 20xx, and from `30` to `99` is 19xx. A missing year is the browser's current year, also on Server. A date without a year keeps no `InputText`, so editing it again shows the full date. A day alone (`5`) is rejected.

A form in `DateForms` uses the symbols of a date format. A form without a month and a day, with a field twice, with an era the culture does not have, or with a day name is left out.

| Symbol | Reads |
|---|---|
| `ggg`, `gg`, `g` | The era's name, short name, and initial in either case |
| `e`, `ee`, `eee`, `eeee` | The era year, of up to 2, 2, 3 or 4 digits, or the first-year text. Without a `g`, the last era |
| `yyyy`, `yy` | A year of 4 or 2 digits |
| `M`, `d` | A month and a day of up to 2 digits |
| `MMM`, `MMMM` | The month's name in either case: the abbreviated, full and genitive names of the culture and of English, an abbreviated name without its final `.`, and the start of a full name longer than the abbreviated name it begins with (`Nov`, `Nove`, `November`) |
| `/` | Any of `/`, `.` and `-` |
| A space | Any number of spaces, or none |
| Quotes, `\` | Literal text |

A spelling of two months goes to the first of the culture's names, the culture's shortened names, the English names and the English shortened names, and two months at the same step leave it unread. A name with a digit (`11月`, `Thg 11`) is not read.

The forms of the empty name are read in every culture:

| `DateForms` | Examples |
|---|---|
| `d MMM yyyy`, `d/MMM/yyyy`, `d MMM yy`, `d/MMM/yy` | `5 Nov 2025`, `5-Nov-25`, `5 November 2025` |
| `MMM d, yyyy`, `MMM d, yy` | `Nov 5, 2025`, `Sept 5, 25` |
| `d MMM`, `d/MMM`, `MMM d`, `MMM/d` | `5 Nov`, `5-Nov`, `Nov 5`, `Nov-5` |

In a `ja` sheet, these are also read:

| Form | In `DateForms` | Examples |
|---|---|---|
| `・` as a separator | From `DateReadings` | `2025・11・5`, `11・5` |
| Kanji | `yyyy年M月d日`, `yy年M月d日`, `M月d日` | `2025年11月5日`, `25年11月5日`, `11月5日` |
| Era name | `ggge年M月d日`, `ggge/M/d` | `令和7年11月5日`, `令和元年5月1日`, `令和7/11/5`, `令和7.11.5` |
| Era short name | `gge年M月d日` | `令7年11月5日` |
| Era initial, in any case or width | `ge/M/d` | `R7.11.5`, `r7/11/5`, `H31.4.30` |

An era year past the era's end counts on (`H32.1.1` is 2020-01-01). A date before the era's first day (`令和1年4月30日`), `R071105` and `7.11.5` are rejected.

A `Format` with an unquoted `g` or `e` is an era format. It uses the eras of the sheet's culture, and a culture without eras shows the short date pattern. For 2025-11-05 in Japanese:

| Symbol | Result |
|---|---|
| `ggg`, `gg`, `g` | `令和`, `令`, `R` |
| `e`, `ee` | `7`, `07`. In an era's first year, `e` before `EraFirstYear.Unit` gives `EraFirstYear.Text` (`令和元年`) |
| `yyyy`, `yy`, `M` to `MMMM`, `d` to `dddd` | As in .NET |
| Quotes, `\` | Literal text |

`ggge年M月d日` gives `令和7年11月5日`, and `ge.M.d` gives `R7.11.5`. Dates before the first era use the short date pattern. To add an era, add a row: `options.Cultures["ja"].Eras.Add(new SheetEra("Name", "N", "N", start))`.

The month names of an `EditDateFormat` (`d MMM yyyy`) are written as in .NET, also by Ctrl+; and the calendar.

## 🕒 Times

The `TimeForms` of the culture and its parents are read first, the culture's first. Then, in every language, `H:mm` and `H:mm:ss` with `:` or the culture's separator. The hour is 0 to 23, and minutes and seconds are 0 to 59. Each may have one digit, so `3:5` is 3:05.

A form in `TimeForms` uses the symbols of a time format. A form without an hour, with a field twice, with seconds but no minutes, or with only one of `h` and `t` is left out.

| Symbol | Reads |
|---|---|
| `H`, `HH` | An hour of up to 2 digits |
| `h`, `hh` | An hour of up to 2 digits, 0 to 12. With AM, 0 and 12 are 0 o'clock, and with PM, 12 o'clock |
| `m`, `mm`, `s`, `ss` | Minutes and seconds of up to 2 digits |
| `t`, `tt` | AM or PM in either case: the designators of the culture and of English, and their first letters when the two differ |
| `:` | `:` or the culture's separator |
| A space | Any number of spaces, or none |
| Quotes, `\` | Literal text |

| Culture | `TimeForms` | Examples |
|---|---|---|
| The empty name, read in every culture | `h:mm tt`, `h:mm:ss tt`, `h tt` | `3:30 PM`, `3:30 p`, `3:30:15 pm`, `12 AM` |
| `ja` | `H時m分`, `H時m分s秒` | `12時30分`, `9時5分5秒` |

The first form the text fits decides, so `13:30 PM` is rejected.

## 🖥️ Display

- `Width` and `Height`: a fixed size scrolls inside with headers in view. With both `auto` the sheet does not scroll, and headers and frozen parts stick with the page scroll.
- A fixed `Height` draws only visible rows and `OverscanCount` more, and a fixed `Width` only visible columns and `OverscanColumnCount` more. Row heights may differ. Keys, the selection and the editor also work on undrawn cells.
- `FrozenRows` and `FrozenColumns` of the view override those of the sheet. Counts above the sheet size freeze everything. Inserts and deletes do not change the counts. Frozen parts are always drawn, with a line at the boundary.
- Text is clipped at the cell edge. With `WrapText` it wraps and keeps line breaks. The row height does not adjust by itself.
- `General` aligns `Number`, `Date` and `Time` right, `Checkbox` center, and others left.
- `IndentLevel` adds one character width per level from the aligned side. Centered text ignores it.
- `ReadOnly` cells have their own background and text color, and `FillColor` and `FontColor` win over them.
- A color is used, in the cell and in the editor, only when it has 1 to 64 characters, all ASCII letters, digits, spaces or `# ( ) , . % - /`, and no `url(` in any case. Other colors are ignored.
- A merge draws as one cell in its top left cell's style, centered vertically unless top, bottom or `WrapText`. The active frame and editor cover it, and a visible merge is always drawn.
- Border widths in pixels: `Thin`, `Dashed` and `Dotted` 1, `Medium` 2, `Thick` and `DoubleLine` 3. `ShowGridLines` does not affect borders. Adjacent cells share one line, and the later rule wins. A merge's right and bottom lines come from its top right and bottom left cells.
- `Formatter` receives the formatted `Text` and returns the shown text, or `null` to keep it. `StyleProvider` returns a `CellStyle` added over the cell's style, except borders and vertical alignment. Neither limits input or affects the editor.
- The editor shows the cell's bold, italic, underline, strikethrough, font size and font color, but not alignment, indent or fill.
- Without focus the frame and selection turn grey. The active cell is not shaded.

| Item | Display |
|---|---|
| Error mark | A red inner line, with the message as the tooltip |
| Error in the editor | A red frame, with the message below the cell |
| Change mark | With `ShowChanges`, a small triangle at the top left corner |
| `InputMessage` | Below the active cell while the sheet has focus. In a scrolling sheet without room for it there, on the side with more room, where a message that does not fit is cut. Hidden during an error message, a popup, the menu and the custom editor |
| Paste and fill messages | Below the active cell until the next key, move or IME input |

- In a scrolling sheet, messages that would pass the right edge move left, up to the row headers and the frozen columns.

## ♿ Accessibility

| Element | ARIA |
|---|---|
| Sheet | `grid`. `aria-rowcount` and `aria-colcount` count headers and undrawn cells |
| Row | `row`, with `aria-rowindex` from 1, counting the header row |
| Headers | `columnheader`, `rowheader`, with `aria-colindex` |
| Cell | `gridcell`, `aria-colindex`. `aria-readonly` when input-disabled, `aria-invalid` with an error mark, `aria-rowspan` and `aria-colspan` on a merge |
| Hidden | The corner, spacers and covered cells have `aria-hidden` |
| Input element | Outside the grid. `aria-label` is `SheetTexts.CellInput`, and `aria-describedby` points to the `InputMessage` |
| Checkbox | The box holds a visually hidden `☑` or `☐` |
| Menu, list | `menu`, `menuitem`, `separator`; `listbox`, `option` |
