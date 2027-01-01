// Keys, IME and focus live here; C# converts, validates, applies and undoes, called per intent, never per key

const READY = 'ready';
const INPUT = 'input';
const EDIT = 'edit';
const COMMITTING = 'committing';
const CUSTOM = 'custom';

const DEFAULT_OPTIONS = {
    enterDirection: 'down',   // down | right | none
    readyEnter: 'move',       // move | edit
    tabReturn: true,
    rowEnd: 'next',           // next | stop | leave
    skipReadOnly: 'enterTab', // none | enterTab | all
    groupEnd: 'cycle',        // cycle | next
    lastRowEnter: 'stop',  // stop | add
    commitMode: 'optimistic', // optimistic | wait
    autosize: false,
    customEditor: false,
    allowInsertRows: false,
    allowDeleteRows: false,
    allowInsertColumns: false,
    allowDeleteColumns: false,
    allowResizeColumns: false,
    allowResizeRows: false,
    allowHideColumns: false,
    allowHideRows: false,
    minColumnWidth: 24,
    minRowHeight: 16,
    allowFill: true,
    fillDirection: 'both',
    autoComplete: true,
    frozenRows: 0,
    frozenColumns: 0,
};

// Safari can send the Enter that ends a composition with isComposing=false, so one right after it is ignored
const COMPOSITION_ENTER_GUARD_MS = 30;

const ACTIVE_NOTIFY_DELAY_MS = 50;

const SUGGEST_DELAY_MS = 250;

const ANSWER_LIMIT_MS = 60000;

class NoAnswerError extends Error {
}

const LIST_PAGE = 8;

const INLINE_TEXT_LIMIT = 4096;

const ASCII_TEXT = /^[\x00-\x7F]*$/;

// Nudges the IME toward direct input; on Windows, inputmode becomes the IME input scope
const HALFWIDTH_INPUT_MODE = 'url';

// Option types a character on a Mac
const IS_MAC = /Mac|iPhone|iPad/.test(globalThis.navigator?.platform ?? '');
const QUEUED_KEYS = new Set(['Enter', 'Tab', 'Escape', 'Backspace', 'Delete', 'F2', 'Home', 'End', 'PageUp', 'PageDown', 'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight']);
const READY_CTRL_KEYS = new Set(['a', 'd', 'r', ';', ':', ' ']);

const FOCUSABLE = 'input:not([disabled]), select:not([disabled]), textarea:not([disabled]), button:not([disabled]), [tabindex]:not([tabindex="-1"])';

const TABBABLE = 'a[href], area[href], button, input, select, textarea, iframe, summary, [contenteditable]:not([contenteditable="false"]), [tabindex]';

const SUPPORTS_POPOVER = typeof HTMLElement !== 'undefined' && typeof HTMLElement.prototype.showPopover === 'function';

// Command names must match C# SheetCommands
const COMMAND_KEYS = {
    edit: { key: 'F2' },
    clear: { key: 'Delete' },
    undo: { key: 'z', ctrl: true },
    redo: { key: 'y', ctrl: true },
    selectAll: { key: 'a', ctrl: true },
    selectRow: { key: ' ', shift: true },
    selectColumn: { key: ' ', ctrl: true },
    fillDown: { key: 'd', ctrl: true },
    fillRight: { key: 'r', ctrl: true },
    today: { key: ';', ctrl: true },
    currentTime: { key: ':', ctrl: true },
    fillSelection: { key: 'Enter', ctrl: true },
    menu: { key: 'F10', shift: true },
    openList: { key: 'ArrowDown', alt: true },
    moveNext: { key: 'Enter' },
    movePrevious: { key: 'Enter', shift: true },
    tabNext: { key: 'Tab' },
    tabPrevious: { key: 'Tab', shift: true },
    cancel: { key: 'Escape' },
    newLine: { key: 'Enter', alt: true },
};

const HIDE_COMMANDS = {
    hideRows: { axis: 'row', hidden: true },
    unhideRows: { axis: 'row', hidden: false },
    hideColumns: { axis: 'col', hidden: true },
    unhideColumns: { axis: 'col', hidden: false },
};

const EXTEND_KEYS = new Set(['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Home', 'End', 'PageUp', 'PageDown']);

const AUTO_SCROLL_MS = 50;

const EDGE_GRIP = 4;
const SIZE_DRAG_START = 3;

const CLIPBOARD_WRITE_EVENT = 'mussel-sheet-clipboard-write';

// Makes Excel paste the cell as text so leading zeros survive; must match C# ClipboardFormat
const TEXT_CELL = '<td class="istext" style=\'mso-number-format:"\\@"\'>';

// Must match C# ClipboardFormat; mso-data-placement keeps <br> inside the cell
const EXCEL_STYLE = '<style>.istext{mso-number-format:"\\@";}br{mso-data-placement:same-cell;}</style>';

const DEFAULT_CALENDAR = {
    dayNames: ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'],
    firstDay: 0,
    yearMonth: 'MMMM yyyy',
    monthNames: ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'],
    abbreviatedMonthNames: ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'],
    era: 'A.D.',
};

let noteSequence = 0;

const SHORTCUT_PREFIX = IS_MAC ? '⌘' : 'Ctrl+';

export function attach(root, dotnet, options, map, language, generation, version) {
    return new SheetController(root, dotnet, options, map, language, generation, version);
}

// ---- Input normalization and quick validation (same rules as C# CellInput; change both together) ----

const HALFWIDTH_KINDS = new Set(['number', 'date', 'time', 'check']);
const STRING_KINDS = new Set(['text', 'mask', 'autocomplete']);
const YEAR_FIRST_DATE_TEXT = /^([0-9]{4})[/.-]([0-9]{1,2})[/.-]([0-9]{1,2})$/;
const SHORT_YEAR_FIRST_DATE_TEXT = /^([0-9]{2})[/.-]([0-9]{1,2})[/.-]([0-9]{1,2})$/;
const YEAR_LAST_DATE_TEXT = /^([0-9]{1,2})[/.-]([0-9]{1,2})[/.-]([0-9]{2}|[0-9]{4})$/;
const YEARLESS_DATE_TEXT = /^([0-9]{1,2})[/.-]([0-9]{1,2})$/;
const DIGITS_DATE_TEXT = /^(?:[0-9]{4}|[0-9]{6}|[0-9]{8})$/;
const TIME_TEXT = /^([0-9]{1,2}):([0-9]{1,2})(?::([0-9]{1,2}))?$/;
const BOUND_DATE = /^[0-9]{4}-[0-9]{2}-[0-9]{2}$/;
const BOUND_TIME = /^[0-9]{2}:[0-9]{2}:[0-9]{2}$/;

// No language is written here: it arrives as data, with the date forms compiled by C#
function compileLanguage(language = {}) {
    return {
        messages: language.messages ?? {},
        calendar: language.calendar ?? DEFAULT_CALENDAR,
        reading: language.reading ? compileReading(language.reading) : DEFAULT_READING,
    };
}

export function compileReading(info = {}) {
    const reading = {
        decimal: '.',
        group: ',',
        time: ':',
        order: 'ymd',
        editDate: 'yyyy/MM/dd',
        forms: [],
        timeForms: [],
        readings: null,
        dateReadings: null,
        eras: [],
        eraFirstYear: null,
        eraFirstYearUnit: null,
        months: null,
        ...info,
    };
    reading.compiledForms = reading.forms.map(x => new RegExp(x));
    reading.compiledTimeForms = reading.timeForms.map(x => new RegExp(x));
    reading.readingTable = compileTable(reading.readings);
    reading.dateReadingTable = compileTable(reading.dateReadings);
    return reading;
}

function compileTable(map) {
    if (!map) {
        return null;
    }

    const table = new Map(Object.entries(map));
    return { table, first: new Set([...table.keys()].map(x => x[0])) };
}

const DEFAULT_READING = compileReading();

export function normalizeText(text, kind, reading = DEFAULT_READING) {
    if (kind === 'list') {
        return trimText(text);
    }

    if (kind === 'date') {
        return convertText(normalizeWidth(text, reading), reading.dateReadingTable);
    }

    return HALFWIDTH_KINDS.has(kind) ? normalizeWidth(text, reading) : text;
}

export function prepareText(rule, text, reading = DEFAULT_READING) {
    const lines = normalizeLines(text, rule.multiline);
    const mask = rule.mask;
    const out = mask ? normalizeWidth(lines, reading) : normalizeText(lines, rule.kind, reading);
    if (mask) {
        const formatted = formatMask(out, mask);
        if (formatted !== null) {
            return formatted;
        }
    }

    return out;
}

export function normalizeLines(text, multiline) {
    return multiline ? text.replace(/\r\n|\r/g, '\n') : text.replace(/\r\n|\n|\r/g, '');
}

// JavaScript's whitespace and .NET's together, the same as CellInput.TrimCharacters in C#
function trimText(text) {
    let start = 0;
    let end = text.length;
    while (start < end && isTrimmed(text[start])) {
        start++;
    }

    while (end > start && isTrimmed(text[end - 1])) {
        end--;
    }

    return start === 0 && end === text.length ? text : text.slice(start, end);
}

function isTrimmed(ch) {
    return ch === '\x85' || /\s/.test(ch);
}

function trimDots(text) {
    let end = text.length;
    while (end > 0 && text[end - 1] === '.') {
        end--;
    }

    return text.slice(0, end);
}

// The width step every language shares, then the language's own readings
function normalizeWidth(text, reading) {
    return trimText(convertText(toHalfwidth(text), reading.readingTable));
}

const NATIVE_DIGIT_ZEROS = [0x0660, 0x06F0, 0x07C0, 0x0966, 0x09E6, 0x0A66, 0x0AE6, 0x0B66, 0x0BE6, 0x0C66, 0x0CE6, 0x0D66, 0x0DE6, 0x0E50, 0x0ED0, 0x0F20, 0x1040, 0x1090, 0x17E0, 0x1810, 0x1946, 0x19D0, 0x1A80, 0x1A90, 0x1B50, 0x1BB0, 0x1C40, 0x1C50, 0xA620, 0xA8D0, 0xA900, 0xA9D0, 0xA9F0, 0xAA50, 0xABF0];

const NATIVE_DIGITS = new Map(NATIVE_DIGIT_ZEROS.flatMap(zero => Array.from({ length: 10 }, (_, digit) => [zero + digit, String(digit)])));

function toHalfwidth(text) {
    let out = '';
    let copied = 0;
    for (let i = 0; i < text.length; i++) {
        const code = text.charCodeAt(i);
        let value = null;
        if (code >= 0xFF01 && code <= 0xFF5E) {
            value = String.fromCharCode(code - 0xFEE0);
        } else if (code === 0x3000) {
            value = ' ';
        } else if (code === 0x2212) {
            value = '-';
        } else if (code === 0x200E || code === 0x200F || code === 0x061C) {
            value = '';
        } else if (NATIVE_DIGITS.has(code)) {
            value = NATIVE_DIGITS.get(code);
        }

        if (value !== null) {
            out += text.slice(copied, i) + value;
            copied = i + 1;
        }
    }

    return copied === 0 ? text : out + text.slice(copied);
}

// Same as SheetCharacterMap.Convert in C#: only a character some key starts with is looked up
function convertText(text, map) {
    if (!map) {
        return text;
    }

    let out = '';
    let copied = 0;
    for (let i = 0; i < text.length;) {
        const size = text.codePointAt(i) > 0xFFFF ? 2 : 1;
        const value = map.first.has(text[i]) ? map.table.get(text.slice(i, i + size)) : undefined;
        if (value !== undefined) {
            out += text.slice(copied, i) + value;
            copied = i + size;
        }

        i += size;
    }

    return copied === 0 ? text : out + text.slice(copied);
}

export function formatMask(text, mask) {
    let out = '';
    let i = 0;
    for (let m = 0; m < mask.length; m++) {
        let token = mask[m];
        const escaped = token === '\\' && m + 1 < mask.length;
        if (escaped) {
            token = mask[++m];
        }

        if (!escaped && (token === '9' || token === 'A' || token === 'X')) {
            if (i >= text.length || !fitsMask(token, text[i])) {
                return null;
            }
            out += text[i++];
            continue;
        }

        if (i < text.length && (text[i] === token || (!isAsciiAlnum(token) && isSeparator(text[i])))) {
            i++;
        }
        out += token;
    }

    return i === text.length ? out : null;
}

export function maskDisplay(mask) {
    return mask.replace(/\\(.)/g, '$1');
}

function fitsMask(token, ch) {
    switch (token) {
        case '9':
            return /^[0-9]$/.test(ch);
        case 'A':
            return /^[A-Za-z]$/.test(ch);
        default:
            return isAsciiAlnum(ch);
    }
}

function isAsciiAlnum(ch) {
    return /^[0-9A-Za-z]$/.test(ch);
}

function isSeparator(ch) {
    return ch.charCodeAt(0) <= 0x7F && !isAsciiAlnum(ch);
}

export function isAllowed(text, ranges) {
    if (!ranges) {
        return true;
    }

    for (const ch of text) {
        if (!inRanges(ranges, ch.codePointAt(0))) {
            return false;
        }
    }
    return true;
}

function inRanges(ranges, code) {
    for (let i = 0; i + 1 < ranges.length; i += 2) {
        if (code >= ranges[i] && code <= ranges[i + 1]) {
            return true;
        }
    }
    return false;
}

// ASCII and Unicode's half-width forms, the same as SheetCharacters.Halfwidth in C#
function isHalfwidthCode(code) {
    return code <= 0x7F || (code >= 0xFF61 && code <= 0xFFDC) || (code >= 0xFFE8 && code <= 0xFFEE);
}

export function checkInput(rule, text, messages, reading = DEFAULT_READING, picked = null) {
    const normalized = prepareText(rule, text, reading);
    const error = findError(rule, normalized, messages, reading, picked);
    return error === null
        ? { ok: true, text: normalized, error: null }
        : { ok: false, text: normalized, error: rule.message ?? error };
}

// A cell with a corrector (rule.corrects) is only type-checked here; C# checks the rest on the corrected value
function findError(rule, text, messages, reading, picked) {
    if (text === '') {
        return rule.required && !rule.corrects ? messages.required : null;
    }

    let value = text;
    let fromItem = false;
    switch (rule.kind) {
        case 'number':
            value = parseNumber(text, reading);
            if (value === null) {
                return messages.number;
            }
            break;
        case 'date': {
            const date = matchDate(text, today(), reading);
            if (!date) {
                return messages.date;
            }
            value = dateKey(date);
            break;
        }
        case 'time': {
            const time = matchTime(text, reading);
            if (!time) {
                return messages.time;
            }
            value = `${pad2(time.h)}:${pad2(time.m)}:${pad2(time.s)}`;
            break;
        }
        case 'check':
            return /^(true|false)$/i.test(text) ? null : messages.check;
        case 'list': {
            if (rule.items?.length) {
                const item = findItem(rule.items, text, picked);
                if (!item) {
                    return messages.list;
                }
                value = item.value;
            }
            break;
        }
        case 'autocomplete': {
            const item = findItem(rule.items, text, picked);
            if (item) {
                value = item.value;
                fromItem = true;
            }
            break;
        }
        default:
            break;
    }

    if (rule.corrects) {
        return null;
    }

    return checkRange(rule, value, messages)
        ?? checkLength(rule, (rule.kind === 'list') || fromItem ? value : text, messages)
        ?? (fromItem ? null : checkCharacters(rule, text, messages))
        ?? checkPattern(rule, text, messages);
}

function findItem(items, text, picked) {
    return items?.[itemIndex(items, text, picked)];
}

function itemIndex(items, text, picked) {
    const key = lowerText(toHalfwidth(text));
    let shown = -1;
    let valued = -1;
    for (let i = 0; i < items.length; i++) {
        const isShown = lowerText(toHalfwidth(items[i].text)) === key;
        if (!isShown && (lowerText(toHalfwidth(items[i].value)) !== key)) {
            continue;
        }

        if ((isShown && (picked === null)) || (items[i].value === picked)) {
            return i;
        }

        if (isShown) {
            shown = shown < 0 ? i : shown;
        } else {
            valued = valued < 0 ? i : valued;
        }
    }
    return shown < 0 ? valued : shown;
}

function checkRange(rule, value, messages) {
    if (rule.minimum == null && rule.maximum == null) {
        return null;
    }

    const below = rule.minimum != null && compareBound(rule.kind, value, rule.minimum) < 0;
    const above = rule.maximum != null && compareBound(rule.kind, value, rule.maximum) > 0;
    if (!below && !above) {
        return null;
    }

    if (rule.minimumText != null && rule.maximumText != null) {
        return fill(messages.between, rule.minimumText, rule.maximumText);
    }

    return rule.minimumText != null ? fill(messages.atLeast, rule.minimumText) : fill(messages.atMost, rule.maximumText ?? '');
}

function compareBound(kind, value, bound) {
    switch (kind) {
        case 'number': {
            const limit = Number(bound);
            return Number.isNaN(limit) ? 0 : Math.sign(value - limit);
        }
        case 'date':
            return BOUND_DATE.test(bound) ? value.localeCompare(bound) : 0;
        case 'time':
            return BOUND_TIME.test(bound) ? value.localeCompare(bound) : 0;
        default:
            return 0;
    }
}

function checkLength(rule, text, messages) {
    if (rule.kind === 'number') {
        return rule.maxLength != null && countDigits(text) > rule.maxLength ? fill(messages.maxDigits, String(rule.maxLength)) : null;
    }

    if (HALFWIDTH_KINDS.has(rule.kind)) {
        return null;
    }

    if (rule.maxLength != null && [...text].length > rule.maxLength) {
        return fill(messages.maxLength, String(rule.maxLength));
    }

    if (rule.maxByteLength != null && countBytes(text) > rule.maxByteLength) {
        return fill(messages.maxByteLength, String(rule.maxByteLength));
    }

    return null;
}

export function reachesLimit(rule, text) {
    if (rule.kind === 'number') {
        return rule.maxLength != null && countDigits(text) === rule.maxLength;
    }

    if (!STRING_KINDS.has(rule.kind)) {
        return false;
    }

    const length = [...text].length;
    const bytes = countBytes(text);
    if ((rule.maxLength != null && length > rule.maxLength) || (rule.maxByteLength != null && bytes > rule.maxByteLength)) {
        return false;
    }

    return length === rule.maxLength || bytes === rule.maxByteLength || (rule.mask != null && formatMask(text, rule.mask) !== null);
}

export function countDigits(text) {
    let count = 0;
    for (const ch of text) {
        if (ch >= '0' && ch <= '9') {
            count++;
        }
    }
    return count;
}

function checkCharacters(rule, text, messages) {
    if (!STRING_KINDS.has(rule.kind)) {
        return null;
    }

    if (!isAllowed(text, rule.restriction)) {
        return rule.restrictionMessage;
    }

    return rule.mask && formatMask(text, rule.mask) === null ? fill(messages.mask, maskDisplay(rule.mask)) : null;
}

// Matches the whole text; a pattern that JS cannot compile is left to C#
function checkPattern(rule, text, messages) {
    if (!rule.pattern) {
        return null;
    }

    let regex;
    try {
        regex = new RegExp(`^(?:${rule.pattern})$`);
    } catch {
        return null;
    }

    return regex.test(text) ? null : messages.pattern;
}

export function lineStartOf(value, caret) {
    return caret === 0 ? 0 : value.lastIndexOf('\n', caret - 1) + 1;
}

// The column is counted in UTF-16 units, so a caret that would land inside a surrogate pair stops before it
export function lineCaret(value, focus, up) {
    const lineStart = lineStartOf(value, focus);
    const next = value.indexOf('\n', focus);
    let caret;
    if (up) {
        const previous = value.lastIndexOf('\n', lineStart - 2) + 1;
        caret = lineStart === 0 ? 0 : Math.min(previous + (focus - lineStart), lineStart - 1);
    } else {
        const following = value.indexOf('\n', next + 1);
        caret = next < 0 ? value.length : Math.min(next + 1 + (focus - lineStart), following < 0 ? value.length : following);
    }

    return value.codePointAt(caret - 1) > 0xFFFF ? caret - 1 : caret;
}

export function deleteSize(value, caret, back) {
    return (back ? value.codePointAt(caret - 2) : value.codePointAt(caret)) > 0xFFFF ? 2 : 1;
}

export function currentItem(items, text, picked = null) {
    return itemIndex(items, trimText(text), picked);
}

export function countBytes(text) {
    let count = 0;
    for (const ch of text) {
        count += isHalfwidthCode(ch.codePointAt(0)) ? 1 : 2;
    }
    return count;
}

function isValidDate(year, month, day) {
    if (year < 1 || month < 1 || month > 12 || day < 1) {
        return false;
    }

    return day <= daysInMonth(year, month);
}

function daysInMonth(year, month) {
    const leap = (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0;
    return [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31][month - 1];
}

function pad2(text) {
    return String(text).padStart(2, '0');
}

function fill(template, first, second) {
    const text = template.replace('{0}', first);
    return second === undefined ? text : text.replace('{1}', second);
}

// Letter by letter, the same as SameText in C#; a letter whose lower case is longer stays as it is
function lowerText(text) {
    if (ASCII_TEXT.test(text)) {
        return text.toLowerCase();
    }

    return Array.from(text, (letter) => {
        const lower = letter.toLowerCase();
        return lower.length === letter.length ? lower : letter;
    }).join('');
}

// ---- Suggestions and calendar ----

// Width and case do not matter, the same as the match when the value is committed
export function filterItems(items, text) {
    const key = lowerText(toHalfwidth(trimText(text)));
    if (!key) {
        return items.slice();
    }

    const head = [];
    const rest = [];
    for (const item of items) {
        const label = lowerText(toHalfwidth(item.text));
        const value = lowerText(toHalfwidth(item.value));
        if (label.startsWith(key) || value.startsWith(key)) {
            head.push(item);
        } else if (label.includes(key) || value.includes(key)) {
            rest.push(item);
        }
    }
    return head.concat(rest);
}

export function autoCompletes(opts, rule) {
    return Boolean(opts.autoComplete) && (rule.kind === 'autocomplete');
}

export function completionOf(items, typed) {
    const key = lowerText(toHalfwidth(typed));
    if (!key) {
        return null;
    }

    for (let i = 0; i < items.length; i++) {
        const head = headLength(items[i].text, key);
        if (head >= 0) {
            return { index: i, head };
        }
    }
    return null;
}

function headLength(text, key) {
    for (let n = 1; n <= text.length; n++) {
        const head = lowerText(toHalfwidth(text.slice(0, n)));
        if (head.length >= key.length) {
            return head === key ? n : -1;
        }
    }
    return -1;
}

// Same as C# CellInput.TryParseNumber; a plain space also counts where the group separator is a space
export function parseNumber(text, reading = DEFAULT_READING) {
    const pattern = numberPattern(reading);
    if (!/[0-9]/.test(text) || !pattern.full.test(text)) {
        return null;
    }

    return Number(text.replace(pattern.group, '').replace(reading.decimal, '.'));
}

const numberPatterns = new Map();

function numberPattern(reading) {
    const key = `${reading.decimal}|${reading.group}`;
    let entry = numberPatterns.get(key);
    if (!entry) {
        const group = /^\s/.test(reading.group) ? '[ \u00a0\u202f]' : escapeRegExp(reading.group);
        entry = {
            full: new RegExp(`^[+-]?(?:[0-9](?:[0-9]${group ? `|${group}` : ''})*)?(?:${escapeRegExp(reading.decimal)}[0-9]+)?$`),
            group: group ? new RegExp(group, 'g') : /(?!)/g,
        };
        numberPatterns.set(key, entry);
    }
    return entry;
}

function escapeRegExp(text) {
    return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

export function parseDate(text, reading = DEFAULT_READING) {
    return matchDate(normalizeText(text, 'date', reading), today(), reading);
}

// Same as C# CellInput.TryParseDate: the language's forms first, then / - . in culture order or year first
export function matchDate(text, base, reading = DEFAULT_READING) {
    const read = readForms(text, base, reading);
    if (read !== undefined) {
        return read;
    }

    // Some cultures write "5. 11. 2025." and "5.11.2025."
    const parts = splitDate(trimText(trimDots(text.replace(/\. /g, '.'))), reading);
    if (!parts) {
        return null;
    }

    const [yearText, monthText, dayText] = parts;
    let y = yearText === null ? base.y : Number(yearText);
    if (yearText?.length === 2) {
        y = fullYear(y);
    }

    const date = { y, m: Number(monthText), d: Number(dayText) };
    return isValidDate(date.y, date.m, date.d) ? date : null;
}

// Same as C# DateRules.TryRead; undefined: no form matched, null: a form matched but no such date
function readForms(text, base, reading) {
    for (const regex of reading.compiledForms) {
        const groups = regex.exec(text)?.groups;
        if (!groups) {
            continue;
        }

        let era = null;
        let y;
        if (groups.eraYear !== undefined) {
            era = findEra(groups, reading);
            const eraYear = groups.eraYear === reading.eraFirstYear ? era.firstYear : Number(groups.eraYear);
            if (eraYear < era.firstYear) {
                return null;
            }

            y = Number(era.start.slice(0, 4)) + eraYear - era.firstYear;
        } else {
            y = groups.year === undefined ? base.y : groups.year.length === 2 ? fullYear(Number(groups.year)) : Number(groups.year);
        }

        const date = { y, m: monthOf(groups), d: Number(groups.day) };
        return isValidDate(y, date.m, date.d) && y <= 9999 && (!era || dateKey(date) >= era.start) ? date : null;
    }

    return undefined;
}

function monthOf(groups) {
    if (groups.month !== undefined) {
        return Number(groups.month);
    }

    for (let i = 1; i <= 12; i++) {
        if (groups[`month${i}`] !== undefined) {
            return i;
        }
    }

    return 0;
}

export function matchTime(text, reading = DEFAULT_READING) {
    const read = readTimeForms(text, reading);
    if (read !== undefined) {
        return read;
    }

    const m = TIME_TEXT.exec(reading.time ? text.split(reading.time).join(':') : text);
    const time = m ? { h: Number(m[1]), m: Number(m[2]), s: Number(m[3] ?? '0') } : null;
    return time && isValidTime(time) ? time : null;
}

function readTimeForms(text, reading) {
    for (const regex of reading.compiledTimeForms) {
        const groups = regex.exec(text)?.groups;
        if (!groups) {
            continue;
        }

        let h = Number(groups.hour);
        const pm = groups.pm !== undefined;
        if (pm || groups.am !== undefined) {
            if (h > 12) {
                return null;
            }

            h = h % 12 + (pm ? 12 : 0);
        }

        const time = { h, m: Number(groups.minute ?? '0'), s: Number(groups.second ?? '0') };
        return isValidTime(time) ? time : null;
    }

    return undefined;
}

function isValidTime(time) {
    return time.h <= 23 && time.m <= 59 && time.s <= 59;
}

function findEra(groups, reading) {
    if (groups.era !== undefined) {
        return reading.eras.find(x => x.name === groups.era);
    }

    if (groups.short !== undefined) {
        return reading.eras.find(x => x.shortName === groups.short);
    }

    return groups.initial !== undefined
        ? reading.eras.find(x => x.initial.toUpperCase() === groups.initial.toUpperCase())
        : reading.eras[reading.eras.length - 1];
}

function eraOf(date, reading) {
    const key = dateKey(date);
    let found = null;
    for (const era of reading.eras) {
        if (era.start <= key && (!found || era.start > found.start)) {
            found = era;
        }
    }
    return found;
}

function splitDate(text, reading) {
    const order = reading.order;
    const iso = YEAR_FIRST_DATE_TEXT.exec(text);
    if (iso) {
        return [iso[1], iso[2], iso[3]];
    }

    const full = (order === 'ymd' ? SHORT_YEAR_FIRST_DATE_TEXT : YEAR_LAST_DATE_TEXT).exec(text);
    if (full) {
        const [, a, b, c] = full;
        return order === 'ymd' ? [a, b, c] : order === 'mdy' ? [c, a, b] : [c, b, a];
    }

    const yearless = YEARLESS_DATE_TEXT.exec(text);
    if (yearless) {
        const [, a, b] = yearless;
        return order === 'dmy' ? [null, b, a] : [null, a, b];
    }

    if (DIGITS_DATE_TEXT.test(text)) {
        // ymd: yyyyMMdd, yyMMdd or MMdd; mdy: MMddyyyy, MMddyy or MMdd; dmy: ddMMyyyy, ddMMyy or ddMM
        const [front, back] = order === 'ymd' ? [text.slice(0, -4), text.slice(-4)] : [text.slice(4), text.slice(0, 4)];
        const [month, day] = order === 'dmy' ? [back.slice(2), back.slice(0, 2)] : [back.slice(0, 2), back.slice(2)];
        return [front.length === 0 ? null : front, month, day];
    }

    return null;
}

function fullYear(year) {
    return year < 30 ? 2000 + year : 1900 + year;
}

// The symbols of C# DateRules.Format that a date can be read back from
export function formatDate(date, reading = DEFAULT_READING) {
    const era = eraOf(date, reading);
    const format = era || !/[ge]/.test(reading.editDate.replace(/'[^']*'|"[^"]*"|\\./g, '')) ? reading.editDate : 'yyyy/MM/dd';
    return format.replace(/'[^']*'|"[^"]*"|\\.|g+|e+|y+|M+|d+/g, (token, at) => {
        switch (token[0]) {
            case "'":
            case '"':
                return token.slice(1, -1);
            case '\\':
                return token[1];
            case 'g':
                return token.length >= 3 ? era.name : token.length === 2 ? era.shortName : era.initial;
            case 'e': {
                const year = date.y - Number(era.start.slice(0, 4)) + era.firstYear;
                if (token.length === 1 && year === era.firstYear && reading.eraFirstYear !== null && format.startsWith(reading.eraFirstYearUnit, at + 1)) {
                    return reading.eraFirstYear;
                }

                return token.length >= 2 ? pad2(year) : String(year);
            }
            case 'y':
                return token.length >= 3 ? String(date.y).padStart(4, '0') : pad2(date.y % 100);
            case 'M':
                return token.length >= 3 ? monthName(date.m, format, at, token.length, reading) : token.length === 2 ? pad2(date.m) : String(date.m);
            default:
                return token.length === 2 ? pad2(date.d) : String(date.d);
        }
    });
}

function monthName(month, format, at, count, reading) {
    const names = reading.months?.[(isGenitive(format, at, count) ? 2 : 0) + (count === 3 ? 0 : 1)];
    return names?.[month - 1] ?? String(month);
}

function isGenitive(format, at, count) {
    const back = /(d+)[^d]*$/.exec(format.slice(0, at));
    if (back && back[1].length <= 2) {
        return true;
    }

    const ahead = /d+/.exec(format.slice(at + count));
    return ahead !== null && ahead[0].length <= 2;
}

// Built on setUTCFullYear: day overflow rolls into the next month and years below 100 are not mapped to 19xx
export function addDays(date, days) {
    const t = utcDate(date.y, date.m, date.d + days);
    return { y: t.getUTCFullYear(), m: t.getUTCMonth() + 1, d: t.getUTCDate() };
}

function utcDate(y, m, d) {
    const t = new Date(0);
    t.setUTCFullYear(y, m - 1, d);
    return t;
}

export function addMonths(date, months) {
    const index = date.y * 12 + (date.m - 1) + months;
    const y = Math.floor(index / 12);
    const m = index - y * 12 + 1;
    return { y, m, d: Math.min(date.d, daysInMonth(y, m)) };
}

export function monthGrid(y, m, firstDay = 0) {
    const first = { y, m, d: 1 };
    const start = addDays(first, -((dayOfWeek(first) - firstDay + 7) % 7));
    return Array.from({ length: 42 }, (_, i) => addDays(start, i));
}

export function formatYearMonth(pattern, y, m, calendar) {
    return pattern.replace(/'([^']*)'|yyyy|yy|MMMM|MMM|MM|M|g+/g, (token, quoted) => {
        switch (token) {
            case 'yyyy':
                return String(y);
            case 'yy':
                return pad2(y % 100);
            case 'MMMM':
                return calendar.monthNames?.[m - 1] ?? String(m);
            case 'MMM':
                return calendar.abbreviatedMonthNames?.[m - 1] ?? String(m);
            case 'MM':
                return pad2(m);
            case 'M':
                return String(m);
            default:
                return token[0] === 'g' ? calendar.era ?? '' : quoted;
        }
    });
}

function dayOfWeek(date) {
    return utcDate(date.y, date.m, date.d).getUTCDay();
}

function dateKey(date) {
    return `${String(date.y).padStart(4, '0')}-${pad2(date.m)}-${pad2(date.d)}`;
}

function parseKey(key) {
    const [y, m, d] = key.split('-').map(Number);
    return { y, m, d };
}

function sameDate(a, b) {
    return a.y === b.y && a.m === b.m && a.d === b.d;
}

function today() {
    const now = new Date();
    return { y: now.getFullYear(), m: now.getMonth() + 1, d: now.getDate() };
}

function currentTime() {
    const now = new Date();
    return { h: now.getHours(), m: now.getMinutes() };
}

export function formatTime(time, reading = DEFAULT_READING) {
    return `${pad2(time.h)}${reading.time || ':'}${pad2(time.m)}`;
}

function inDateRange(date, rule) {
    const key = dateKey(date);
    const low = rule.minimum && BOUND_DATE.test(rule.minimum) ? rule.minimum : null;
    const high = rule.maximum && BOUND_DATE.test(rule.maximum) ? rule.maximum : null;
    return (!low || key >= low) && (!high || key <= high);
}

// ---- Movement rules ----

export function findNext(grid, row, col, dir, skip, wrap, accept = null) {
    const across = dir === 'left' || dir === 'right';
    const from = grid.visibleCell?.(row, col) ?? { r: row, c: col };
    let r = across ? from.r : row;
    let c = across ? col : from.c;
    // Leaving a merge starts from its far edge; entering one stops at its top-left cell
    const toEdge = merge => {
        if (dir === 'down') {
            r = merge.bottom;
        } else if (dir === 'up') {
            r = merge.top;
        } else if (dir === 'right') {
            c = merge.right;
        } else {
            c = merge.left;
        }
    };
    const start = grid.mergeAt?.(row, col) ?? null;
    if (start) {
        toEdge(start);
    }

    const limit = grid.rows * grid.cols;
    for (let guard = 0; guard < limit; guard++) {
        switch (dir) {
            case 'up':
                r--;
                break;
            case 'down':
                r++;
                break;
            case 'left':
                c--;
                if (c < 0 && wrap) {
                    c = grid.cols - 1;
                    r--;
                }
                break;
            default:
                c++;
                if (c >= grid.cols && wrap) {
                    c = 0;
                    r++;
                }
                break;
        }

        if (r < 0 || r >= grid.rows || c < 0 || c >= grid.cols) {
            return null;
        }

        if (wrap && grid.isOnEmptyLine?.(r, c)) {
            continue;
        }

        let target = { r, c };
        const merge = grid.mergeAt?.(r, c) ?? null;
        if (merge) {
            // With row wrapping, only a merge's top-left cell is a stop; its other cells are skipped
            if (wrap) {
                const stop = mergeStop(grid, merge);
                if (r !== stop.r || c !== stop.c) {
                    continue;
                }
            }

            target = { r: merge.top, c: merge.left };
            if (!wrap) {
                toEdge(merge);
            }
        }

        if (grid.isHidden?.(target.r, target.c) || (accept && !accept(target.r, target.c))) {
            continue;
        }

        if (!skip || !grid.isDisabled(target.r, target.c)) {
            return target;
        }
    }

    return null;
}

export function nextInFlow(grid, row, col, back, skip, wrap, accept = null) {
    return grid.ordersRows && (wrap || ordersRow(grid, grid.visibleCell(row, col).r))
        ? nextByOrder(grid, row, col, back, skip, wrap, accept)
        : findNext(grid, row, col, back ? 'left' : 'right', skip, wrap, accept);
}

function ordersRow(grid, r) {
    for (let c = 0; c < grid.cols; c++) {
        const stop = stopAt(grid, r, c);
        if (stop && grid.rowOrderAt(stop.r, stop.c) !== Infinity) {
            return true;
        }
    }

    return false;
}

function nextByOrder(grid, row, col, back, skip, wrap, accept) {
    const from = grid.visibleCell(row, col);
    let after = { order: grid.rowOrderAt(row, col), index: from.c };
    for (let r = from.r; r >= 0 && r < grid.rows; r += back ? -1 : 1) {
        let best = null;
        for (let c = 0; c < grid.cols; c++) {
            const stop = stopAt(grid, r, c);
            if (!stop) {
                continue;
            }

            const key = { order: grid.rowOrderAt(stop.r, stop.c), index: c, stop };
            if (isBetween(after, key, best, back) && (!accept || accept(stop.r, stop.c)) && (!skip || !grid.isDisabled(stop.r, stop.c))) {
                best = key;
            }
        }

        if (best || !wrap) {
            return best?.stop ?? null;
        }

        after = null;
    }

    return null;
}

function isBetween(after, key, best, back) {
    const step = back ? -1 : 1;
    return (!after || compareOrder(key, after) * step > 0) && (!best || compareOrder(key, best) * step < 0);
}

function compareOrder(a, b) {
    return a.order === b.order ? a.index - b.index : a.order < b.order ? -1 : 1;
}

export function firstInputCell(grid) {
    for (let r = 0; r < grid.rows; r++) {
        for (let c = 0; c < grid.cols; c++) {
            const stop = stopAt(grid, r, c);
            if (stop && !grid.isDisabled(stop.r, stop.c)) {
                return stop;
            }
        }
    }

    return grid.visibleCell?.(0, 0) ?? { r: 0, c: 0 };
}

function mergeStop(grid, merge, box = null) {
    const first = grid.visibleCell?.(merge.top, merge.left) ?? { r: merge.top, c: merge.left };
    const inside = !box || (first.r >= box.top && first.r <= box.bottom && first.c >= box.left && first.c <= box.right);
    return inside ? first : { r: merge.top, c: merge.left };
}

function stopAt(grid, r, c, box = null) {
    if (grid.isHidden?.(r, c)) {
        return null;
    }

    const merge = grid.mergeAt?.(r, c) ?? null;
    if (!merge) {
        return grid.isCovered?.(r, c) ? null : { r, c };
    }

    const stop = mergeStop(grid, merge, box);
    return r === stop.r && c === stop.c ? { r: merge.top, c: merge.left } : null;
}

// ---- Hidden rows and columns ----

function isEmptyLine(totals, index) {
    return totals[index] === totals[index + 1];
}

function visibleLine(totals, index, first = 0, last = totals.length - 2) {
    for (let i = index; i <= last; i++) {
        if (!isEmptyLine(totals, i)) {
            return i;
        }
    }

    for (let i = index - 1; i >= first; i--) {
        if (!isEmptyLine(totals, i)) {
            return i;
        }
    }

    return -1;
}

function nextLine(totals, index, step) {
    for (let i = index + step; i >= 0 && i < totals.length - 1; i += step) {
        if (!isEmptyLine(totals, i)) {
            return i;
        }
    }

    return index;
}

function isInRuns(runs, first, last) {
    for (let i = 0; i + 1 < runs.length; i += 2) {
        if (runs[i] <= last && runs[i + 1] >= first) {
            return true;
        }
    }

    return false;
}

// ---- Ranges and clipboard tables ----

export function rangeOf(a, b) {
    return {
        top: Math.min(a.r, b.r),
        left: Math.min(a.c, b.c),
        bottom: Math.max(a.r, b.r),
        right: Math.max(a.c, b.c),
    };
}

function rangeCell(range, index, order) {
    const height = range.bottom - range.top + 1;
    const width = range.right - range.left + 1;
    return order === 'row'
        ? { r: range.top + Math.floor(index / width), c: range.left + index % width }
        : { r: range.top + index % height, c: range.left + Math.floor(index / height) };
}

export function nextInRange(grid, range, row, col, order, back, skip, cycle = true, accept = null) {
    const height = range.bottom - range.top + 1;
    const width = range.right - range.left + 1;
    const count = height * width;
    const merge = grid.mergeAt?.(row, col) ?? null;
    const from = merge ? mergeStop(grid, merge, range) : { r: row, c: col };
    let index = order === 'row'
        ? (from.r - range.top) * width + (from.c - range.left)
        : (from.c - range.left) * height + (from.r - range.top);
    for (let step = 1; step < count; step++) {
        index += back ? -1 : 1;
        if (!cycle && (index < 0 || index >= count)) {
            return null;
        }
        index = (index + count) % count;
        const { r, c } = rangeCell(range, index, order);
        const stop = stopAt(grid, r, c, range);
        if (!stop || (accept && !accept(stop.r, stop.c)) || grid.isPassed?.(stop.r, stop.c)) {
            continue;
        }
        if (!skip || !grid.isDisabled(stop.r, stop.c)) {
            return stop;
        }
    }

    return null;
}

export function nextInGroup(grid, group, row, col, order, back, skip, cycle = true) {
    const box = grid.groupBounds.get(group);
    if (!box) {
        return null;
    }

    if (grid.orderedGroups?.has(group)) {
        const next = orderedInGroup(grid, group, box, { r: row, c: col }, order, back, skip) ?? (cycle ? orderedInGroup(grid, group, box, null, order, back, skip) : null);
        return next && (next.r !== row || next.c !== col) ? next : null;
    }

    return nextInRange(grid, box, row, col, order, back, skip, cycle, (r, c) => grid.groupAt(r, c) === group);
}

function orderedInGroup(grid, group, box, from, order, back, skip) {
    const width = box.right - box.left + 1;
    const height = box.bottom - box.top + 1;
    let after = null;
    if (from) {
        const merge = grid.mergeAt(from.r, from.c);
        const { r, c } = merge ? mergeStop(grid, merge, box) : from;
        after = { order: grid.orderAt(from.r, from.c), index: order === 'row' ? (r - box.top) * width + c - box.left : (c - box.left) * height + r - box.top };
    }

    let best = null;
    for (let index = 0; index < width * height; index++) {
        const { r, c } = rangeCell(box, index, order);
        const stop = stopAt(grid, r, c, box);
        if (!stop) {
            continue;
        }

        const key = { order: grid.orderAt(stop.r, stop.c), index, stop };
        if (isBetween(after, key, best, back) && grid.groupAt(stop.r, stop.c) === group && !grid.isPassed(stop.r, stop.c) && (!skip || !grid.isDisabled(stop.r, stop.c))) {
            best = key;
        }
    }

    return best?.stop ?? null;
}

export function firstInGroup(grid, group, order, back, skip) {
    const box = grid.groupBounds.get(group);
    if (!box) {
        return null;
    }

    return grid.orderedGroups?.has(group) ? orderedInGroup(grid, group, box, null, order, back, skip) : edgeOfGroup(grid, group, order, back, skip);
}

export function edgeOfGroup(grid, group, order, back, skip) {
    const box = grid.groupBounds.get(group);
    const count = (box.bottom - box.top + 1) * (box.right - box.left + 1);
    for (let step = 0; step < count; step++) {
        const { r, c } = rangeCell(box, back ? count - 1 - step : step, order);
        const stop = stopAt(grid, r, c, box);
        if (!stop || grid.groupAt(stop.r, stop.c) !== group || grid.isPassed?.(stop.r, stop.c)) {
            continue;
        }
        if (!skip || !grid.isDisabled(stop.r, stop.c)) {
            return stop;
        }
    }

    return null;
}

export function nextAcrossGroups(grid, group, row, col, order, back, skip) {
    const next = nextInGroup(grid, group, row, col, order, back, skip, false);
    if (next) {
        return next;
    }

    const groups = grid.groupOrder;
    const step = back ? -1 : 1;
    for (let i = groups.indexOf(group) + step; i >= 0 && i < groups.length; i += step) {
        const first = firstInGroup(grid, groups[i], order, back, skip);
        if (first) {
            return first;
        }
    }

    return null;
}

export function enterTarget(grid, opts, row, col, back, start = col) {
    const down = opts.enterDirection === 'down';
    return flowTarget(grid, opts, row, col, down ? 'col' : 'row', back, start, (r, c, reverse, accept, skip) => down
        ? findNext(grid, r, c, reverse ? 'up' : 'down', skip, false, accept)
        : nextInFlow(grid, r, c, reverse, skip, opts.rowEnd === 'next', accept));
}

export function tabTarget(grid, opts, row, col, back) {
    return flowTarget(grid, opts, row, col, 'row', back, col, (r, c, reverse, accept, skip) => nextInFlow(grid, r, c, reverse, skip, opts.rowEnd === 'next', accept));
}

function flowTarget(grid, opts, row, col, order, back, start, normal) {
    const skip = opts.skipReadOnly !== 'none';
    const outside = (r, c) => grid.groupAt(r, c) === null && !grid.isPassed(r, c);
    const group = grid.groupAt(row, col);
    if (group !== null) {
        if (opts.groupEnd !== 'next') {
            return nextInGroup(grid, group, row, col, order, back, skip);
        }

        const next = nextAcrossGroups(grid, group, row, col, order, back, skip);
        if (next) {
            return next;
        }

        const from = grid.orderedGroups.has(group) ? edgeOfGroup(grid, group, order, !back, skip) : null;
        return normal(from?.r ?? row, from?.c ?? start, back, outside, skip);
    }

    if (opts.groupEnd !== 'next') {
        return normal(row, start, back, outside, skip);
    }

    const firsts = new Map();
    const first = name => {
        if (!firsts.has(name)) {
            firsts.set(name, firstInGroup(grid, name, order, back, skip));
        }
        return firsts.get(name);
    };
    const next = normal(row, start, back, (r, c) => {
        const name = grid.groupAt(r, c);
        return name === null ? !grid.isPassed(r, c) && (!skip || !grid.isDisabled(r, c)) : first(name) !== null;
    }, false);
    const name = next ? grid.groupAt(next.r, next.c) : null;
    if (name === null) {
        return next;
    }

    const last = back ? grid.groupOrder.at(-1) : grid.groupOrder[0];
    const edge = edgeOfGroup(grid, last, order, back, skip);
    const exit = edge ? normal(edge.r, edge.c, !back, outside, skip) : null;
    return first(exit && exit.r === row && exit.c === col ? last : name);
}

function groupBounds(rules, patterns, rowPatterns) {
    const spans = patterns.map(pattern => {
        const found = new Map();
        pattern.forEach((index, c) => {
            const group = rules[index].group;
            if (!group) {
                return;
            }

            const span = found.get(group);
            if (span) {
                span.right = c;
            } else {
                found.set(group, { left: c, right: c });
            }
        });
        return found;
    });

    const bounds = new Map();
    rowPatterns.forEach((p, r) => {
        for (const [group, span] of spans[p]) {
            const box = bounds.get(group);
            if (box) {
                box.bottom = r;
                box.left = Math.min(box.left, span.left);
                box.right = Math.max(box.right, span.right);
            } else {
                bounds.set(group, { top: r, left: span.left, bottom: r, right: span.right });
            }
        }
    });
    return bounds;
}

export function indexAt(totals, offset) {
    let low = 0;
    let high = totals.length - 2;
    if (high < 0) {
        return 0;
    }

    while (low < high) {
        const mid = (low + high + 1) >> 1;
        if (totals[mid] <= offset) {
            low = mid;
        } else {
            high = mid - 1;
        }
    }
    return low;
}

// PageUp and PageDown move by the height of the view, counting each row at its own height
export function pageTarget(tops, row, step, height) {
    const target = visibleLine(tops, indexAt(tops, step > 0 ? tops[row] + height : Math.max(0, tops[row] - height)));
    const next = nextLine(tops, row, step);
    return step > 0 ? Math.max(target, next) : Math.min(target, next);
}

// Same as C# ClipboardFormat.Parse: one trailing newline is dropped, as Excel writes one
export function parseClipboard(text) {
    if (!text) {
        return [];
    }

    const source = text.replace(/(\r\n|\n|\r)$/, '');
    const rows = [];
    let row = [];
    let index = 0;
    for (;;) {
        const [cell, next] = readCell(source, index);
        row.push(cell);
        if (next >= source.length) {
            rows.push(row);
            return rows;
        }

        if (source[next] === '\t') {
            index = next + 1;
            continue;
        }

        rows.push(row);
        row = [];
        index = next + (source[next] === '\r' && source[next + 1] === '\n' ? 2 : 1);
    }
}

function readCell(text, index) {
    if (text[index] === '"') {
        const quoted = readQuoted(text, index);
        if (quoted) {
            return quoted;
        }
    }

    const rest = text.substring(index);
    const end = rest.search(/[\t\r\n]/);
    return end < 0 ? [rest, text.length] : [rest.substring(0, end), index + end];
}

function readQuoted(text, index) {
    let value = '';
    for (let i = index + 1; i < text.length; i++) {
        if (text[i] !== '"') {
            value += text[i];
            continue;
        }

        if (text[i + 1] === '"') {
            value += '"';
            i++;
            continue;
        }

        const next = i + 1;
        return next >= text.length || /[\t\r\n]/.test(text[next]) ? [value, next] : null;
    }

    return null;
}

export function clipboardCell(text, multiline = false) {
    const rows = parseClipboard(text);
    return rows.length ? normalizeLines(rows[0][0], multiline) : '';
}

function hasAsyncClipboard() {
    return Boolean(globalThis.navigator?.clipboard?.write || globalThis.navigator?.clipboard?.writeText);
}

function textArgs(text) {
    return text.length > INLINE_TEXT_LIMIT ? [null, DotNet.createJSStreamReference(new TextEncoder().encode(text))] : [text, null];
}

// toTsv and toHtml must match C# ClipboardFormat, which writes ranges with rows not rendered here
export function toTsv(rows) {
    return rows.map(row => row.map(quoteCell).join('\t') + '\r\n').join('');
}

function quoteCell(cell) {
    return /[\t\r\n]/.test(cell) || cell.startsWith('"') ? `"${cell.replace(/"/g, '""')}"` : cell;
}

export function copiedCell(text) {
    return text === '' ? '\r\n' : quoteCell(text);
}

export function toHtml(rows, isText) {
    const body = rows.map((row, r) => `<tr>${row.map((cell, c) => `${isText(r, c) ? TEXT_CELL : '<td>'}${keepSpaces(escapeHtml(cell)).replace(/\r\n|\n|\r/g, '<br>')}</td>`).join('')}</tr>`).join('');
    return `${EXCEL_STYLE}<table>${body}</table>`;
}

// Spaces that HTML would drop are written as Excel's own copy writes them
function keepSpaces(text) {
    return text
        .replace(/ {2,}|^ | $/gm, spaces => `<span style="mso-spacerun:yes">${'&nbsp;'.repeat(spaces.length - 1)} </span>`)
        .replace(/\t/g, '&#9;');
}

function escapeHtml(text) {
    return text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
}

function isTextKind(kind) {
    return kind === 'text' || kind === 'mask' || kind === 'autocomplete' || kind === 'list';
}

// ---- Context menu ----

export function menuKind(range, size) {
    if (range.top === range.bottom && range.left === range.right) {
        return 'cell';
    }

    const rows = range.left === 0 && range.right === size.cols - 1;
    const cols = range.top === 0 && range.bottom === size.rows - 1;
    if (rows && !cols) {
        return 'row';
    }
    return cols && !rows ? 'column' : 'cell';
}

export function menuEntries(kind, range, size, options, editable, messages) {
    const rows = range.bottom - range.top + 1;
    const cols = range.right - range.left + 1;
    const pasteRows = options.allowInsertRows && kind !== 'column';
    const groups = [
        [
            { action: 'cut', label: messages.menuCut, key: `${SHORTCUT_PREFIX}X`, disabled: !editable },
            { action: 'copy', label: messages.menuCopy, key: `${SHORTCUT_PREFIX}C`, disabled: false },
            { action: 'paste', label: messages.menuPaste, key: `${SHORTCUT_PREFIX}V`, disabled: !editable },
            pasteRows && { action: 'pasteRowsAbove', label: messages.menuPasteRowsAbove, disabled: !editable },
            pasteRows && { action: 'pasteRowsBelow', label: messages.menuPasteRowsBelow, disabled: !editable },
        ],
        kind === 'column' ? [] : [
            options.allowInsertRows && { action: 'insertRowsAbove', label: fill(messages.menuInsertRowsAbove, rows), disabled: false },
            options.allowInsertRows && { action: 'insertRowsBelow', label: fill(messages.menuInsertRowsBelow, rows), disabled: false },
            options.allowDeleteRows && { action: 'deleteRows', label: fill(messages.menuDeleteRows, rows), disabled: !(size.keepsRows ?? rows < size.rows) },
            options.allowHideRows && { action: 'hideRows', label: fill(messages.menuHideRows, rows), disabled: !(size.keepsRows ?? rows < size.rows) },
            options.allowHideRows && { action: 'unhideRows', label: messages.menuUnhideRows, disabled: !size.hidesRows },
        ],
        kind === 'row' ? [] : [
            options.allowInsertColumns && { action: 'insertColumnsLeft', label: fill(messages.menuInsertColumnsLeft, cols), disabled: false },
            options.allowInsertColumns && { action: 'insertColumnsRight', label: fill(messages.menuInsertColumnsRight, cols), disabled: false },
            options.allowDeleteColumns && { action: 'deleteColumns', label: fill(messages.menuDeleteColumns, cols), disabled: !(size.keepsCols ?? cols < size.cols) },
            options.allowHideColumns && { action: 'hideColumns', label: fill(messages.menuHideColumns, cols), disabled: !(size.keepsCols ?? cols < size.cols) },
            options.allowHideColumns && { action: 'unhideColumns', label: messages.menuUnhideColumns, disabled: !size.hidesCols },
        ],
        (options.menuItems ?? []).map(x => ({ action: 'app', name: x.value, label: x.text, disabled: false })),
    ];

    const hidden = new Set((options.hiddenMenuItems ?? []).map(x => x.toLowerCase()));
    const entries = [];
    for (const group of groups) {
        const shown = group.filter(x => x && (x.action === 'app' || !hidden.has(x.action.toLowerCase())));
        if (shown.length) {
            if (entries.length) {
                entries.push(null);
            }
            entries.push(...shown);
        }
    }
    return entries;
}

export function nextMenuIndex(entries, index, step) {
    const n = entries.length;
    let start = index;
    if (index < 0) {
        start = step > 0 ? -1 : n;
    }

    for (let i = 1; i <= n; i++) {
        const next = (((start + step * i) % n) + n) % n;
        if (entries[next] && !entries[next].disabled) {
            return next;
        }
    }
    return -1;
}

// ---- Frozen rows and columns ----

// Pane ids: main is the scrolling area, l the frozen columns, t the frozen rows, tl where both overlap
export function paneOf(r, c, frozenRows, frozenCols) {
    if (r < frozenRows) {
        return c < frozenCols ? 'tl' : 't';
    }
    return c < frozenCols ? 'l' : 'main';
}

export function selectionPieces(range, frozenRows, frozenCols) {
    const rowBands = [[range.top, Math.min(range.bottom, frozenRows - 1)], [Math.max(range.top, frozenRows), range.bottom]];
    const colBands = [[range.left, Math.min(range.right, frozenCols - 1)], [Math.max(range.left, frozenCols), range.right]];
    const pieces = [];
    for (const [top, bottom] of rowBands) {
        for (const [left, right] of colBands) {
            if (top <= bottom && left <= right) {
                pieces.push({
                    pane: paneOf(top, left, frozenRows, frozenCols),
                    top,
                    left,
                    bottom,
                    right,
                    edges: { top: top === range.top, left: left === range.left, bottom: bottom === range.bottom, right: right === range.right },
                });
            }
        }
    }
    return pieces;
}

export function fillTarget(source, at, direction) {
    const down = at.r - source.bottom;
    const up = source.top - at.r;
    const right = at.c - source.right;
    const left = source.left - at.c;
    const rows = direction === 'horizontal' ? 0 : Math.max(down, up, 0);
    const cols = direction === 'vertical' ? 0 : Math.max(right, left, 0);
    if (rows === 0 && cols === 0) {
        return null;
    }

    if (rows >= cols) {
        return down > 0 ? { ...source, bottom: at.r } : { ...source, top: at.r };
    }

    return right > 0 ? { ...source, right: at.c } : { ...source, left: at.c };
}

function sameRange(a, b) {
    return a === b || (a !== null && b !== null && a.top === b.top && a.left === b.left && a.bottom === b.bottom && a.right === b.right);
}

export function frozenIndex(totals, frozen, onScreen, inContent) {
    if (frozen > 0 && onScreen < totals[frozen]) {
        return Math.min(indexAt(totals, onScreen), frozen - 1);
    }
    return Math.min(Math.max(indexAt(totals, inContent), frozen), totals.length - 2);
}

export function edgeIndex(totals, frozen, onScreen, inContent) {
    const index = frozenIndex(totals, frozen, onScreen, inContent);
    if (index < 0) {
        return -1;
    }

    const fixed = index < frozen;
    const at = fixed ? onScreen : inContent;
    const border = fixed ? 0 : totals[frozen] + inContent - onScreen;
    const start = Math.max(totals[index], border);
    const end = totals[index + 1];
    const grip = Math.min(EDGE_GRIP, (end - start) / 3);
    let found = index;
    if (Math.abs(end - at) > grip) {
        if (at - start >= grip) {
            return -1;
        }
        found = (fixed || totals[index] > border ? index : frozen) - 1;
    }

    while (found >= 0 && totals[found + 1] === totals[found]) {
        found--;
    }
    return found;
}

export function resizedTotals(totals, sizes) {
    if (sizes.length === 0) {
        return totals;
    }

    const result = [...totals];
    for (const { index, size } of sizes) {
        const grown = size - (result[index + 1] - result[index]);
        for (let i = index + 1; i < result.length; i++) {
            result[i] += grown;
        }
    }
    return result;
}

export function sizeCss(scope, map, sizes, frozen, first, last) {
    const lefts = map.colLefts;
    const tops = map.rowTops;
    const width = (from, to) => `${lefts[to] - lefts[from]}px`;
    const widths = (from, to) => Array.from({ length: to - from }, (_, i) => width(from + i, from + i + 1));
    const rules = [];
    if (sizes.some(x => x.axis === 'col')) {
        const header = map.rowHeaderWidth;
        rules.push(`.${scope} .mussel-sheet-content{width:${header + lefts[map.cols]}px!important}`);
        rules.push(`.${scope} .mussel-sheet-row,.${scope} .mussel-sheet-colhead{grid-template-columns:${[...(header > 0 ? [`${header}px`] : []), ...widths(0, frozen), width(frozen, map.cols)].join(' ')}}`);
        for (let c = 0; c < frozen; c++) {
            rules.push(`.${scope} .mussel-sheet-row>.mussel-sheet-cell[data-c="${c}"],.${scope} .mussel-sheet-colhead-cell[data-c="${c}"]{left:${header + lefts[c]}px}`);
        }
        if (first <= last) {
            rules.push(`.${scope} .mussel-sheet-rest{padding-left:${width(frozen, first)};grid-template-columns:${widths(first, last + 1).join(' ')}}`);
        }
    }

    for (const { index } of sizes.filter(x => x.axis === 'row')) {
        const height = tops[index + 1] - tops[index];
        rules.push(`.${scope} .mussel-sheet-row[data-r="${index}"]{height:${height}px!important;line-height:${height - 1}px!important;--mussel-sheet-row-h:${height}px!important}`);
    }

    map.merges.forEach(({ top, left, bottom, right }, i) => {
        if (sizes.some(x => x.axis === 'col' ? left <= x.index && x.index <= right : top <= x.index && x.index <= bottom)) {
            rules.push(`.${scope} .m${i}{--mussel-sheet-merge-w:${width(left, right + 1)};--mussel-sheet-merge-h:${tops[bottom + 1] - tops[top]}px}`);
        }
    });
    return rules.join('');
}

// moveBefore keeps focus on the moved element where supported; otherwise it is re-focused after the move
function moveInto(container, element) {
    if (element.parentElement === container) {
        return;
    }

    const focused = document.activeElement === element;
    let moved = false;
    if (typeof container.moveBefore === 'function') {
        try {
            container.moveBefore(element, null);
            moved = true;
        } catch {
            moved = false;
        }
    }

    if (!moved) {
        container.append(element);
    }

    if (focused && document.activeElement !== element) {
        element.focus({ preventScroll: true });
    }
}

// ---- Sheet information ----

export class SheetMap {
    constructor(map, language = compileLanguage()) {
        this.rows = map.rows;
        this.cols = map.columns;
        this.headerHeight = map.headerHeight;
        this.rowHeaderWidth = map.rowHeaderWidth;
        this.defaultRowHeight = map.defaultRowHeight;
        this.rules = map.rules;
        this.patterns = map.patterns;
        this.rowPatterns = map.rowPatterns;
        this.useLanguage(language);
        this.drawnLefts = runningTotals(map.columnWidths);
        const heights = new Array(this.rows).fill(map.defaultRowHeight);
        for (let i = 0; i + 1 < map.customRowHeights.length; i += 2) {
            heights[map.customRowHeights[i]] = map.customRowHeights[i + 1];
        }
        this.drawnTops = runningTotals(heights);
        this.hiddenRows = map.hiddenRows ?? [];
        this.hiddenCols = map.hiddenColumns ?? [];
        this.resize([]);

        this.merges = [];
        this.mergeIndex = new Map();
        const merges = map.merges ?? [];
        for (let i = 0; i + 3 < merges.length; i += 4) {
            const merge = { top: merges[i], left: merges[i + 1], bottom: merges[i + 2], right: merges[i + 3] };
            this.merges.push(merge);
            for (let r = merge.top; r <= merge.bottom; r++) {
                for (let c = merge.left; c <= merge.right; c++) {
                    this.mergeIndex.set(r * this.cols + c, merge);
                }
            }
        }

        const ordered = this.rules.filter(x => x.order !== undefined);
        this.ordersRows = ordered.some(x => !x.group);
        this.orderedGroups = new Set(ordered.map(x => x.group));
        this.groupBounds = groupBounds(this.rules, this.patterns, this.rowPatterns);
        this.groupOrder = [...this.groupBounds].sort(([, a], [, b]) => a.top - b.top || a.left - b.left).map(([name]) => name);
    }

    useLanguage(language) {
        this.messages = language.messages;
        this.calendar = language.calendar;
        this.reading = language.reading;
    }

    resize(sizes) {
        this.colLefts = resizedTotals(this.drawnLefts, sizes.filter(x => x.axis === 'col'));
        this.rowTops = resizedTotals(this.drawnTops, sizes.filter(x => x.axis === 'row'));
    }

    get isEmpty() {
        return this.rows === 0 || this.cols === 0 || this.drawnTops[this.rows] === 0 || this.drawnLefts[this.cols] === 0;
    }

    isHidden(r, c) {
        const merge = this.mergeAt(r, c);
        return merge
            ? this.drawnTops[merge.top] === this.drawnTops[merge.bottom + 1] || this.drawnLefts[merge.left] === this.drawnLefts[merge.right + 1]
            : this.isOnEmptyLine(r, c);
    }

    isOnEmptyLine(r, c) {
        return isEmptyLine(this.drawnTops, r) || isEmptyLine(this.drawnLefts, c);
    }

    visibleCell(r, c) {
        const { top, left } = (this.isHidden(r, c) ? null : this.mergeAt(r, c)) ?? { top: r, left: c };
        return { r: Math.max(visibleLine(this.drawnTops, top), 0), c: Math.max(visibleLine(this.drawnLefts, left), 0) };
    }

    visibleIn({ top, left, bottom, right }, cell) {
        const r = visibleLine(this.drawnTops, clamp(cell.r, top, bottom), top, bottom);
        const c = visibleLine(this.drawnLefts, clamp(cell.c, left, right), left, right);
        return r < 0 || c < 0 ? null : { r, c };
    }

    visibleRange(range) {
        const first = this.visibleIn(range, { r: range.top, c: range.left });
        if (!first) {
            return null;
        }

        let { bottom, right } = range;
        while (isEmptyLine(this.drawnTops, bottom)) {
            bottom--;
        }
        while (isEmptyLine(this.drawnLefts, right)) {
            right--;
        }
        return { top: first.r, left: first.c, bottom, right };
    }

    sizeFor({ top, left, bottom, right }) {
        const keeps = (totals, first, last) => totals[first] > 0 || totals.at(-1) > totals[last + 1];
        return {
            rows: this.rows,
            cols: this.cols,
            keepsRows: keeps(this.drawnTops, top, bottom),
            keepsCols: keeps(this.drawnLefts, left, right),
            hidesRows: isInRuns(this.hiddenRows, top, bottom),
            hidesCols: isInRuns(this.hiddenCols, left, right),
        };
    }

    rule(r, c) {
        return this.rules[this.patterns[this.rowPatterns[r]][c]];
    }

    isDisabled(r, c) {
        return this.isCovered(r, c) || this.rule(r, c).disabled;
    }

    groupAt(r, c) {
        return this.rule(r, c).group ?? null;
    }

    orderAt(r, c) {
        return this.rule(r, c).order ?? Infinity;
    }

    rowOrderAt(r, c) {
        return this.groupAt(r, c) === null ? this.orderAt(r, c) : Infinity;
    }

    isPassed(r, c) {
        return this.rule(r, c).tabStop === false;
    }

    mergeAt(r, c) {
        return this.mergeIndex.get(r * this.cols + c) ?? null;
    }

    isCovered(r, c) {
        const merge = this.mergeAt(r, c);
        return merge !== null && (merge.top !== r || merge.left !== c);
    }

    anchorOf(r, c) {
        const merge = this.mergeAt(r, c);
        return merge ? { r: merge.top, c: merge.left } : { r, c };
    }

    expandRange(range) {
        let { top, left, bottom, right } = range;
        let changed = this.merges.length > 0;
        while (changed) {
            changed = false;
            for (const m of this.merges) {
                const hits = m.top <= bottom && m.bottom >= top && m.left <= right && m.right >= left;
                if (hits && (m.top < top || m.left < left || m.bottom > bottom || m.right > right)) {
                    top = Math.min(top, m.top);
                    left = Math.min(left, m.left);
                    bottom = Math.max(bottom, m.bottom);
                    right = Math.max(right, m.right);
                    changed = true;
                }
            }
        }
        return { top, left, bottom, right };
    }

    cellRect(r, c) {
        const merge = this.mergeAt(r, c);
        if (!merge) {
            return this.cellBox(r, c);
        }

        const first = this.cellBox(merge.top, merge.left);
        const last = this.cellBox(merge.bottom, merge.right);
        return { x: first.x, y: first.y, w: last.x + last.w - first.x, h: last.y + last.h - first.y };
    }

    cellBox(r, c) {
        return {
            x: this.rowHeaderWidth + this.colLefts[c],
            y: this.headerHeight + this.rowTops[r],
            w: this.colLefts[c + 1] - this.colLefts[c],
            h: this.rowTops[r + 1] - this.rowTops[r],
        };
    }
}

function runningTotals(sizes) {
    const totals = new Array(sizes.length + 1);
    totals[0] = 0;
    for (let i = 0; i < sizes.length; i++) {
        totals[i + 1] = totals[i] + sizes[i];
    }
    return totals;
}

function clamp(value, min, max) {
    return Math.min(Math.max(value, min), max);
}

function createElement(tag, className) {
    const element = document.createElement(tag);
    element.className = className;
    return element;
}

function createButton(className, text, label) {
    const button = createElement('button', className);
    button.type = 'button';
    button.tabIndex = -1;
    button.textContent = text;
    if (label) {
        button.setAttribute('aria-label', label);
    }
    return button;
}

// A cell in deleted rows or columns goes to where they were, marked lost
export function shiftCell(cell, { axis, index, count }) {
    const key = axis === 'row' ? 'r' : 'c';
    const value = cell[key];
    if (value < index) {
        return cell;
    }

    if (count > 0) {
        return { ...cell, [key]: value + count };
    }

    return value < index - count ? { ...cell, [key]: index, lost: true } : { ...cell, [key]: value + count };
}

export function shiftRange(range, { axis, index, count }) {
    const [low, high] = axis === 'row' ? ['top', 'bottom'] : ['left', 'right'];
    let first = range[low];
    let last = range[high];
    if (count > 0) {
        first += first >= index ? count : 0;
        last += last >= index ? count : 0;
    } else {
        first = first < index ? first : Math.max(index, first + count);
        last = last < index ? last : Math.max(index - 1, last + count);
    }
    return first <= last ? { ...range, [low]: first, [high]: last } : null;
}

// The column where a Tab run started follows too, and is forgotten when its column is gone
export function shiftSelection({ row, col, anchor, extent, tabStartCol = -1 }, shifts, rows, cols) {
    let lost = false;
    for (const shift of shifts) {
        const active = shiftCell({ r: row, c: col }, shift);
        lost ||= Boolean(active.lost);
        row = active.r;
        col = active.c;
        anchor = shiftCell(anchor, shift);
        extent = shiftCell(extent, shift);
        if ((tabStartCol >= 0) && (shift.axis === 'col')) {
            const start = shiftCell({ r: 0, c: tabStartCol }, shift);
            tabStartCol = start.lost ? -1 : start.c;
        }
    }

    const fit = (cell) => ({ r: clamp(cell.r, 0, rows - 1), c: clamp(cell.c, 0, cols - 1) });
    const active = fit({ r: row, c: col });
    return { row: active.r, col: active.c, anchor: fit(anchor), extent: fit(extent), lost: lost || (active.r !== row) || (active.c !== col), tabStartCol: tabStartCol < cols ? tabStartCol : -1 };
}

function upperKey(text) {
    return Array.from(text, (letter) => {
        const upper = letter.toUpperCase();
        return upper.length === letter.length ? upper : letter;
    }).join('');
}

// Must produce the same notation as C# KeyCombo
export function comboOf(k) {
    const key = k.key === ' ' ? 'SPACE' : upperKey(k.key);
    return `${k.ctrl ? 'Ctrl+' : ''}${k.alt ? 'Alt+' : ''}${k.shift ? 'Shift+' : ''}${key}`;
}

// AltGr arrives as Ctrl+Alt, but it types a character
function keyInfo(e) {
    const altGraph = e.getModifierState?.('AltGraph') ?? false;
    return { key: e.key, shift: e.shiftKey, ctrl: (e.ctrlKey || e.metaKey) && !altGraph, alt: e.altKey && !altGraph, repeat: e.repeat, replay: false };
}

function showFloating(element) {
    element.classList.add('mussel-sheet-open');
    if (SUPPORTS_POPOVER && element.popover && !element.matches(':popover-open')) {
        element.showPopover();
    }
}

function hideFloating(element) {
    element.classList.remove('mussel-sheet-open');
    if (SUPPORTS_POPOVER && element.popover && element.isConnected && element.matches(':popover-open')) {
        element.hidePopover();
    }
}

// ---- Input handling ----

class SheetController {
    constructor(root, dotnet, options, map, language, generation, version) {
        this.root = root;
        this.dotnet = dotnet;
        this.viewport = root.querySelector('.mussel-sheet-viewport');
        this.content = root.querySelector('.mussel-sheet-content');
        this.layer = root.querySelector('.mussel-sheet-layer');
        this.opts = { ...DEFAULT_OPTIONS, ...options };
        this.language = compileLanguage(language);
        this.map = new SheetMap(map, this.language);
        this.generation = generation;
        this.version = version;
        this.waitShifts = [];
        this.waitRead = false;
        this.state = READY;
        this.row = 0;
        this.col = 0;
        this.anchor = { r: 0, c: 0 };
        this.extent = { r: 0, c: 0 };
        this.drag = null;
        this.sizes = [];
        this.tabStartCol = -1;
        this.queue = [];
        this.lostWhileWaiting = false;
        this.goneWhileWaiting = false;
        this.compositionEndAt = -Infinity;
        this.inserting = false;
        this.finishing = false;
        this.composing = false;
        this.completion = null;
        this.completable = false;
        this.picked = null;
        this.popupMoved = false;
        this.disposed = false;
        this.activeTimer = 0;
        this.notified = null;
        this.covered = { top: -Infinity, bottom: Infinity, left: -Infinity, right: Infinity };
        this.viewBusy = false;
        this.viewPending = false;
        this.changing = 0;
        this.answerLimit = ANSWER_LIMIT_MS;

        this.popupKind = null;
        this.popupItems = [];
        this.popupIndex = -1;
        this.calendarNav = false;
        this.calSelected = null;
        this.calFocus = null;
        this.calMonth = null;
        this.suggestTimer = 0;
        this.suggestSeq = 0;

        this.custom = null;
        this.customHandlers = null;
        this.customKeys = null;
        this.customBusy = false;

        this.menuOpen = false;
        this.menuItems = [];
        this.menuIndex = -1;

        // JS-owned elements go in containers Blazor leaves empty, in sheet coordinates; frozen ones stick to their pane
        this.top = root.querySelector('.mussel-sheet-top');
        const paneLayer = selector => root.querySelector(selector) ?? this.layer;
        this.decorLayers = { main: this.layer, l: paneLayer('.mussel-sheet-pane-l'), t: paneLayer('.mussel-sheet-pane-t'), tl: paneLayer('.mussel-sheet-pane-tl') };
        this.inputLayers = { main: this.layer, l: paneLayer('.mussel-sheet-pane-l'), t: paneLayer('.mussel-sheet-pane-ts'), tl: paneLayer('.mussel-sheet-pane-tls') };

        this.selections = {};
        for (const [pane, layer] of Object.entries(this.decorLayers)) {
            const piece = createElement('div', 'mussel-sheet-selection');
            piece.hidden = true;
            layer.append(piece);
            this.selections[pane] = piece;
        }
        this.fillRanges = {};
        for (const [pane, layer] of Object.entries(this.decorLayers)) {
            const piece = createElement('div', 'mussel-sheet-fill-range');
            piece.hidden = true;
            layer.append(piece);
            this.fillRanges[pane] = piece;
        }
        this.copyRanges = {};
        for (const [pane, layer] of Object.entries(this.decorLayers)) {
            const piece = createElement('div', 'mussel-sheet-copy-range');
            piece.hidden = true;
            layer.append(piece);
            this.copyRanges[pane] = piece;
        }
        this.copied = null;
        this.copyToken = 0;
        this.dayMarks = new Map();
        this.probe = createElement('div', 'mussel-sheet-probe');
        this.frame = createElement('div', 'mussel-sheet-active');
        this.handle = createElement('div', 'mussel-sheet-fill');
        this.handle.hidden = true;
        this.handle.setAttribute('aria-hidden', 'true');
        this.drop = createElement('div', 'mussel-sheet-drop');
        this.drop.hidden = true;
        this.drop.setAttribute('aria-hidden', 'true');
        this.tip = createElement('div', 'mussel-sheet-tip');
        this.tip.hidden = true;
        this.capTop = createElement('div', 'mussel-sheet-cap');
        this.capTop.hidden = true;
        this.capLeft = createElement('div', 'mussel-sheet-cap');
        this.capLeft.hidden = true;
        this.note = createElement('div', 'mussel-sheet-note');
        this.note.hidden = true;
        this.note.id = `mussel-sheet-note-${++noteSequence}`;
        this.note.setAttribute('role', 'tooltip');
        this.popup = createElement('div', 'mussel-sheet-popup');
        if (SUPPORTS_POPOVER) {
            this.popup.popover = 'manual';
        }
        this.menu = createElement('div', 'mussel-sheet-menu');
        this.menu.setAttribute('role', 'menu');
        if (SUPPORTS_POPOVER) {
            this.menu.popover = 'manual';
        }
        this.sink = this.createSink();
        this.sizeStyle = document.createElement('style');
        this.layer.append(this.sizeStyle, this.probe, this.frame, this.drop, this.handle, this.sink, this.tip, this.note, this.popup, this.menu);
        this.inputLayers.t.append(this.capTop);
        this.decorLayers.l.append(this.capLeft);
        this.pane = 'main';

        this.listeners = [];
        this.listen(this.sink, 'keydown', e => this.onKeyDown(e));
        this.listen(this.sink, 'input', e => this.onInput(e));
        this.listen(this.sink, 'compositionstart', () => this.onCompositionStart());
        this.listen(this.sink, 'compositionend', () => this.onCompositionEnd());
        this.listen(this.sink, 'blur', e => this.onBlur(e));
        this.listen(this.sink, 'focus', () => this.syncNote());
        this.listen(this.sink, 'copy', e => this.onCopy(e));
        this.listen(this.sink, 'cut', e => this.onCut(e));
        this.listen(window, 'copy', e => this.onPageCopy(e), true);
        this.listen(window, 'cut', e => this.onPageCopy(e), true);
        this.listen(window, CLIPBOARD_WRITE_EVENT, e => this.onPageCopy(e), true);
        this.listen(this.sink, 'paste', e => this.onPaste(e));
        this.listen(this.viewport, 'mousedown', e => this.onMouseDown(e));
        this.listen(this.viewport, 'mousemove', e => this.onMouseMove(e));
        this.listen(this.viewport, 'mouseleave', () => this.onMouseLeave());
        this.listen(this.viewport, 'dblclick', e => this.onDoubleClick(e));
        this.listen(this.viewport, 'scroll', () => this.onScroll(), { passive: true });
        this.listen(this.popup, 'mousedown', e => this.onPopupMouseDown(e));
        this.listen(this.viewport, 'contextmenu', e => this.onContextMenu(e));
        this.listen(this.menu, 'mousedown', e => e.preventDefault());
        this.listen(this.menu, 'click', e => this.onMenuClick(e));
        this.listen(this.menu, 'mouseover', e => this.onMenuMouseOver(e));
        this.listen(document, 'mousedown', e => this.onDocumentMouseDown(e), true);
        this.listen(window, 'blur', () => this.closeMenu());
        // The viewport's own scroll is handled by onScroll
        this.listen(window, 'scroll', e => {
            if (e.target !== this.viewport) {
                this.placeFloatings();
            }
        }, { capture: true, passive: true });
        this.listen(window, 'resize', () => {
            this.closeMenu();
            this.placeFloatings();
        }, { passive: true });
        // ResizeObserver also fires when observation starts, which reports the initial viewport height
        this.observer = new ResizeObserver(() => this.checkViewport(true));
        this.observer.observe(this.viewport);
        this.redrawn = new MutationObserver(() => this.applySizes());
        this.redrawn.observe(root.querySelector('style'), { childList: true, characterData: true, subtree: true });

        this.setState(READY);
        const first = firstInputCell(this.map);
        this.moveTo(first.r, first.c, { scroll: false });
    }

    // ---- Called from C# ----

    // Rows and columns the app inserted or deleted move the active cell, the selection and the text being typed
    setMap(map, shifts = [], generation = this.generation, version = this.version) {
        this.closeMenu();
        this.map = new SheetMap(map, this.language);
        const replaced = generation !== this.generation;
        this.generation = generation;
        this.version = version;
        if (replaced || (shifts.length > 0)) {
            this.clearCopy();
        }
        if (this.state === COMMITTING) {
            this.waitShifts.push(...shifts);
        }
        if (replaced) {
            this.queue = this.queue.filter(k => k.call);
        }
        if (this.map.isEmpty) {
            this.endDrag();
        }
        this.moveFill(shifts, replaced);
        this.moveSizes(shifts, replaced);
        if (this.map.isEmpty) {
            this.lostWhileWaiting ||= this.state === COMMITTING;
            this.goneWhileWaiting ||= this.state === COMMITTING;
            if ((this.state !== COMMITTING) && (this.state !== CUSTOM)) {
                this.finishEdit();
            }
            if ((this.map.rows > 0) && (this.map.cols > 0)) {
                this.followShifts(shifts);
            }
            this.place();
            return;
        }

        const gone = this.followShifts(shifts) || replaced;
        const hidden = this.map.isHidden(this.row, this.col);
        const lost = gone || hidden || this.map.isDisabled(this.row, this.col);
        this.lostWhileWaiting ||= lost && (this.state === COMMITTING);
        this.goneWhileWaiting ||= gone && (this.state === COMMITTING);
        if (lost && this.isEditing()) {
            this.finishEdit();
        }
        if (gone) {
            this.notified = null;
        }
        this.notifyActive();

        // A merge added by the app can cover the active cell; it moves to the merge's top left
        if (this.map.isCovered(this.row, this.col)) {
            this.moveTo(this.row, this.col, { scroll: false });
            return;
        }

        this.place();
        this.updateSink();
        this.leaveHidden();
    }

    followShifts(shifts) {
        const moved = shiftSelection(this, shifts, this.map.rows, this.map.cols);
        this.row = moved.row;
        this.col = moved.col;
        this.anchor = moved.anchor;
        this.extent = moved.extent;
        this.tabStartCol = moved.tabStartCol;
        return moved.lost;
    }

    leaveHidden() {
        if ((this.state !== READY) || !this.map.isHidden(this.row, this.col)) {
            return;
        }

        const cell = { r: this.row, c: this.col };
        const inside = this.hasRange() ? this.map.visibleIn(this.selectionRange(), cell) : null;
        const { r, c } = inside ?? cell;
        this.moveTo(r, c, { scroll: false, keep: inside !== null });
    }

    measure(axis, { styles, blocks }) {
        const box = createElement('div', 'mussel-sheet-measure');
        for (const { style, width, texts } of blocks) {
            const { class: name, css, check } = styles[style];
            const cell = createElement('div', name);
            cell.style.cssText = css ?? '';
            if (width) {
                cell.style.width = `${width}px`;
            }
            for (const text of texts) {
                const line = document.createElement('div');
                const holder = check ? line.appendChild(createElement('span', check)) : line;
                holder.textContent = text;
                cell.append(line);
            }
            box.append(cell);
        }
        this.layer.append(box);
        const side = axis === 'col' ? 'width' : 'height';
        const sizes = [...box.children].map(cell => Math.ceil(parseFloat(getComputedStyle(cell)[side])) || 0);
        box.remove();
        return sizes;
    }

    setOptions(options) {
        this.opts = { ...this.opts, ...options };
        this.place();
    }

    setLanguage(language) {
        this.language = compileLanguage(language);
        this.map.useLanguage(this.language);
        this.sink.setAttribute('aria-label', this.map.messages.cellInput ?? '');
        this.place();
    }

    setCovered(top, bottom, left, right) {
        this.covered = { top, bottom, left, right };
        this.checkViewport(false);
    }

    focus() {
        this.sink.focus({ preventScroll: true });
    }

    // C# takes 'this year' for year-less dates from the browser's date, also on Server
    timezoneOffset() {
        return new Date().getTimezoneOffset();
    }

    ready() {
        this.root.dataset.attached = '';
    }

    setActiveCell(row, col) {
        if (this.map.isEmpty) {
            return;
        }

        const r = clamp(row, 0, this.map.rows - 1);
        const c = clamp(col, 0, this.map.cols - 1);
        if ((this.state === CUSTOM) && this.customBusy) {
            this.queue.push({ call: () => this.setActiveCell(row, col) });
        } else if (this.state === CUSTOM) {
            this.commitCustom(() => this.moveTo(r, c));
        } else if (this.isEditing()) {
            this.commit(() => this.moveTo(r, c));
        } else if (this.state === READY) {
            this.moveTo(r, c);
        } else if (this.state === COMMITTING) {
            this.queue.push({ call: () => this.setActiveCell(row, col) });
        }
    }

    setSelection(top, left, bottom, right) {
        if (this.map.isEmpty) {
            return;
        }

        const apply = () => this.select({ r: top, c: left }, { r: bottom, c: right });
        if ((this.state === CUSTOM) && this.customBusy) {
            this.queue.push({ call: () => this.setSelection(top, left, bottom, right) });
        } else if (this.state === CUSTOM) {
            this.commitCustom(apply);
        } else if (this.isEditing()) {
            this.commit(apply);
        } else if (this.state === READY) {
            apply();
        } else if (this.state === COMMITTING) {
            this.queue.push({ call: () => this.setSelection(top, left, bottom, right) });
        }
    }

    beginEdit() {
        if (this.map.isEmpty) {
            return;
        }

        if (this.state === COMMITTING) {
            this.queue.push({ call: () => this.beginEdit() });
            return;
        }

        if (this.state !== READY) {
            return;
        }

        const rule = this.currentRule();
        if (this.canEdit(rule)) {
            this.startEdit();
        } else if (this.canOpenCustom(rule)) {
            this.openCustom();
        }
    }

    commitEdit() {
        if (this.state === CUSTOM) {
            this.commitCustom(null);
        } else if (this.isEditing()) {
            this.commit(null);
        } else if (this.state === COMMITTING) {
            this.queue.push({ call: () => this.commitEdit() });
        }
    }

    cancelEdit() {
        if (this.state === CUSTOM) {
            this.cancelCustom();
        } else if (this.isEditing()) {
            this.finishEdit();
        } else if (this.state === COMMITTING) {
            this.queue.push({ call: () => this.cancelEdit() });
        }
    }

    dispose() {
        this.disposed = true;
        clearTimeout(this.activeTimer);
        clearTimeout(this.suggestTimer);
        for (const [target, type, handler, options] of this.listeners) {
            target.removeEventListener(type, handler, options);
        }
        this.detachCustom();
        this.endDrag();
        this.observer.disconnect();
        this.redrawn.disconnect();
        hideFloating(this.popup);
        hideFloating(this.menu);
        this.menu.remove();
        for (const piece of [...Object.values(this.selections), ...Object.values(this.fillRanges), ...Object.values(this.copyRanges)]) {
            piece.remove();
        }
        this.sizeStyle.remove();
        this.probe.remove();
        this.frame.remove();
        this.handle.remove();
        this.drop.remove();
        this.sink.remove();
        this.tip.remove();
        this.note.remove();
        this.capTop.remove();
        this.capLeft.remove();
        this.popup.remove();
        delete this.root.dataset.attached;
    }

    // ---- Input sink ----

    // Focus stays on a transparent textarea even while ready, so typing and IME start in the future editor
    createSink() {
        const sink = document.createElement('textarea');
        sink.className = 'mussel-sheet-sink';
        sink.rows = 1;
        sink.wrap = 'off';
        sink.spellcheck = false;
        sink.setAttribute('autocomplete', 'off');
        sink.setAttribute('autocorrect', 'off');
        sink.setAttribute('autocapitalize', 'off');
        sink.setAttribute('aria-label', this.map.messages.cellInput ?? '');
        return sink;
    }

    listen(target, type, handler, options) {
        target.addEventListener(type, handler, options);
        this.listeners.push([target, type, handler, options]);
    }

    onKeyDown(e) {
        // Leave keys to the IME while composing; test both isComposing and keyCode 229
        if (e.isComposing || e.keyCode === 229) {
            this.closeMenu();
            return;
        }

        if (this.drag?.mode === 'size' || (this.drag?.mode === 'fill' && e.key === 'Escape')) {
            e.preventDefault();
            if (e.key === 'Escape') {
                this.endDrag();
            }
            return;
        }

        if (this.menuOpen && this.menuKey(keyInfo(e))) {
            e.preventDefault();
            return;
        }

        if (e.key === 'Enter' && performance.now() - this.compositionEndAt < COMPOSITION_ENTER_GUARD_MS) {
            e.preventDefault();
            return;
        }

        // While the sheet waits for C#, typed keys (Ctrl+Z and Ctrl+Y included) wait in the queue with the calls from C#, and run when it answers
        if (this.state === COMMITTING) {
            const k = keyInfo(e);
            const history = k.ctrl && !k.alt && (k.key.toLowerCase() === 'z' || k.key.toLowerCase() === 'y');
            if (QUEUED_KEYS.has(k.key) || (k.key.length === 1 && !k.ctrl && (!k.alt || IS_MAC)) || history) {
                e.preventDefault();
                this.queue.push(k);
            } else if (this.takesReadyKey(k)) {
                e.preventDefault();
            }
            return;
        }

        if ((this.state === CUSTOM) && !this.custom) {
            e.preventDefault();
            return;
        }

        if (this.handleKey(keyInfo(e))) {
            e.preventDefault();
        }
    }

    onInput(e) {
        if (this.finishing) {
            return;
        }

        if (this.map.isEmpty) {
            this.sink.value = '';
            return;
        }

        if (this.state === READY) {
            if (!this.canEdit(this.currentRule())) {
                this.sink.value = '';
                return;
            }

            this.setState(INPUT);
            this.showEditor();
            this.onEditorInput(e, this.isTyping(e));
            this.advanceIfTyped(e);
            return;
        }

        this.fit();
        this.onEditorInput(e, this.isTyping(e));
        this.advanceIfTyped(e);
    }

    isTyping(e) {
        return (e.inputType === 'insertText') && !e.isComposing && !this.inserting;
    }

    advanceIfTyped(e) {
        if (this.isTyping(e)) {
            this.advanceIfFull();
        }
    }

    advanceIfFull() {
        const rule = this.currentRule();
        if (this.state !== INPUT || this.completion || !rule.autoAdvance || !reachesLimit(rule, prepareText(rule, this.sink.value, this.map.reading))) {
            return;
        }

        const result = checkInput(rule, this.sink.value, this.map.messages, this.map.reading);
        if (!result.ok) {
            this.showError(result.error);
            return;
        }

        this.commit(() => this.tabMove(false), false, true);
    }

    onEditorInput(e, typed = false) {
        if (!this.isEditing()) {
            return;
        }

        this.picked = null;

        switch (this.currentRule().kind) {
            case 'list':
                this.openList(false);
                break;
            case 'date':
                if (this.popupKind === 'calendar') {
                    this.followCalendar();
                }
                break;
            case 'autocomplete':
                if (!e?.isComposing) {
                    this.followSuggestInput(typed || (e?.inputType === 'insertCompositionText'));
                    this.scheduleSuggest();
                }
                break;
            default:
                break;
        }
    }

    // Composition can start while ready: only switch state, as recreating or refocusing would break it
    onCompositionStart() {
        this.composing = true;
        if (this.liveCompletion() && (this.popupKind === 'suggest')) {
            this.highlight(-1);
        }

        if (this.map.isEmpty) {
            this.sink.value = '';
            return;
        }

        if (this.state === READY && this.canEdit(this.currentRule())) {
            this.hideTip();
            this.setState(INPUT);
            this.showEditor();
        }
    }

    onCompositionEnd() {
        if (this.finishing) {
            return;
        }

        this.composing = false;
        this.compositionEndAt = performance.now();
        this.attachToPane();
        if (this.isEditing() && this.currentRule().kind === 'autocomplete') {
            this.followSuggestInput(true);
            this.scheduleSuggest();
        }
    }

    onBlur(e) {
        this.closeMenu();
        if (this.isEditing() && e.relatedTarget && !this.root.contains(e.relatedTarget)) {
            this.commit(null, true);
        }
        this.syncNote();
    }

    // ---- Copy, cut and paste ----

    onCopy(e) {
        if (this.state !== READY || this.map.isEmpty) {
            return;
        }

        e.preventDefault();
        const range = this.fillSource();
        const written = this.hasRange() ? this.copyRange(e) : this.copyCell(e);
        this.outlineWhenWritten(written, range);
    }

    async outlineWhenWritten(written, range) {
        this.clearCopy();
        const token = this.copyToken;
        const ok = await written.catch(() => false);
        if (!this.disposed && ok && (token === this.copyToken)) {
            this.copied = range;
            this.placeCopyRange();
        }
    }

    onPageCopy(e) {
        if (e.target !== this.sink) {
            this.clearCopy();
        }
    }

    clearCopy() {
        this.copyToken++;
        if (this.copied) {
            this.copied = null;
            this.placeCopyRange();
        }
    }

    onCut(e) {
        if (this.state !== READY || this.map.isEmpty) {
            return;
        }

        e.preventDefault();
        this.clearCopy();
        const cut = this.cutAction();
        const written = this.hasRange() ? this.copyRange(e, true) : this.copyCell(e, true);
        this.cutWhenWritten(written, cut);
    }

    cutAction() {
        const mark = this.markWait();
        if (this.hasRange()) {
            const range = this.selectionRange();
            return () => {
                const target = this.rangeAfterWait(range, mark);
                if (target && !this.movedWhileRead()) {
                    this.sendChange('CutRangeAsync', target.top, target.left, target.bottom, target.right, this.version);
                }
            };
        }

        if (this.currentRule().disabled) {
            return null;
        }

        const cell = { r: this.row, c: this.col };
        return () => {
            const target = this.cellAfterWait(cell, mark);
            if (!target.lost && !this.movedWhileRead()) {
                this.sendChange('CutAsync', target.r, target.c, this.version);
            }
        };
    }

    // A cut clears the cells only after the clipboard took them, and keys wait until then
    async cutWhenWritten(written, cut) {
        if (!cut) {
            return;
        }

        this.setState(COMMITTING);
        this.updateSink();
        const ok = await this.answered(written).catch(() => false);
        if (this.disposed) {
            return;
        }

        if (ok) {
            cut();
        }

        this.setState(READY);
        this.updateSink();
        this.replay();
    }

    onPaste(e) {
        if (this.state === CUSTOM) {
            return;
        }

        e.preventDefault();
        const text = e.clipboardData?.getData('text/plain') ?? '';
        if (this.isEditing()) {
            this.insertText(clipboardCell(text, this.currentRule().multiline));
            return;
        }

        this.pasteText(text);
    }

    pasteText(text, insert = null) {
        if (this.state !== READY || this.map.isEmpty || !text) {
            return;
        }

        const table = parseClipboard(text);
        if (!table.length) {
            return;
        }

        if (insert) {
            this.pasteRows(text, insert === 'below');
        } else if (this.hasRange() || table.length > 1 || table[0].length > 1) {
            this.pasteRange(text);
        } else {
            this.paste(clipboardCell(text, this.currentRule().multiline));
        }
    }

    // Copies the edit text; even one cell gets an HTML table, so Excel keeps leading zeros
    copyCell(e, cut = false) {
        const range = { top: this.row, left: this.col };
        const cell = this.cellElement(this.row, this.col);
        if (cell && this.drawnIsCurrent() && ((this.changing === 0) || !hasAsyncClipboard())) {
            const text = cell.dataset.edit ?? cell.textContent;
            e.clipboardData.setData('text/plain', copiedCell(text));
            e.clipboardData.setData('text/html', this.htmlOf([[text]], range));
            return Promise.resolve(true);
        }

        const data = (cut ? this.readText(this.row, this.col) : this.editText(this.row, this.col))
            .then(text => ({ text: copiedCell(text), html: this.htmlOf([[text]], range) }));
        return this.writeClipboard(cut ? data : data.catch(() => ({ text: '', html: '' })));
    }

    // Rows outside the rendered window are read from C#, and so is every row while a change is on its way if the async clipboard can wait
    copyRange(e, cut = false) {
        const range = this.selectionRange();
        const values = this.renderedValues(range, !hasAsyncClipboard());
        if (values) {
            e.clipboardData.setData('text/plain', toTsv(values));
            e.clipboardData.setData('text/html', this.htmlOf(values, range));
            return Promise.resolve(true);
        }

        return this.writeClipboard(cut ? this.readRange(range) : this.rangeText(range));
    }

    htmlOf(values, range) {
        return toHtml(values, (r, c) => isTextKind(this.map.rule(range.top + r, range.left + c).kind));
    }

    rangeText(range) {
        return this.readRange(range).catch(() => ({ text: '', html: '' }));
    }

    readRange(range) {
        this.waitRead = true;
        return this.dotnet.invokeMethodAsync('GetRangeTextAsync', range.top, range.left, range.bottom, range.right, this.version);
    }

    renderedValues(range, stale = false) {
        if (!this.drawnIsCurrent() || ((this.changing > 0) && !stale)) {
            return null;
        }

        const values = [];
        for (let r = range.top; r <= range.bottom; r++) {
            const row = this.root.querySelector(`.mussel-sheet-row[data-r="${r}"]`);
            if (!row) {
                return null;
            }

            const cells = new Map([...row.querySelectorAll('.mussel-sheet-cell')].map(cell => [Number(cell.dataset.c), cell]));
            const line = [];
            for (let c = range.left; c <= range.right; c++) {
                const cell = cells.get(c);
                if (!cell) {
                    return null;
                }
                line.push(cell.dataset.edit ?? cell.textContent);
            }
            values.push(line);
        }
        return values;
    }

    // Promises go into ClipboardItem so the write starts within the gesture; without it, only plain text
    writeClipboard(data) {
        if (typeof ClipboardItem !== 'undefined' && navigator.clipboard?.write) {
            const item = {
                'text/plain': data.then(d => new Blob([d.text], { type: 'text/plain' })),
                'text/html': data.then(d => new Blob([d.html], { type: 'text/html' })),
            };
            for (const blob of Object.values(item)) {
                blob.catch(() => { });
            }
            return navigator.clipboard.write([new ClipboardItem(item)]).then(() => true, () => false);
        }

        return data.then(d => navigator.clipboard.writeText(d.text)).then(() => true, () => false);
    }

    // Sent as a stream so tables over the Interactive Server's 32 KB message limit still go through
    pasteRange(text) {
        const range = this.selectionRange();
        this.runAndSelect(
            () => this.dotnet.invokeMethodAsync('PasteRangeAsync', range.top, range.left, range.bottom, range.right, DotNet.createJSStreamReference(new TextEncoder().encode(text)), this.version),
            null);
    }

    pasteRows(text, below) {
        const range = this.selectionRange();
        this.clearCopy();
        this.runAndSelect(
            () => this.dotnet.invokeMethodAsync('PasteRowsAsync', range.top, range.left, range.bottom, range.right, below, DotNet.createJSStreamReference(new TextEncoder().encode(text)), this.version),
            null);
    }

    async runAndSelect(call, active) {
        const mark = this.markWait();
        this.setState(COMMITTING);
        this.updateSink();
        let result = null;
        try {
            result = await this.answered(call());
        } catch {
            result = null;
        }

        if (this.disposed) {
            return;
        }

        this.setState(READY);
        this.updateSink();
        if (result) {
            const anchor = { r: result.top, c: result.left };
            const moved = active && this.cellAfterWait(active, mark);
            this.select(anchor, { r: result.bottom, c: result.right }, moved && !moved.lost ? moved : anchor);
            if (result.message) {
                this.notice(result.message);
            }
        }
        this.replay();
    }

    runFill(source, whole, toggle) {
        const active = { r: this.row, c: this.col };
        this.clearCopy();
        this.runAndSelect(
            () => this.dotnet.invokeMethodAsync('AutoFillAsync', source.top, source.left, source.bottom, source.right, whole.top, whole.left, whole.bottom, whole.right, toggle, this.version),
            active);
    }

    // execCommand keeps the browser's own undo (Ctrl+Z) working; setRangeText is the fallback
    insertText(text) {
        this.inserting = true;
        try {
            if (!document.execCommand('insertText', false, text)) {
                this.sink.setRangeText(text, this.sink.selectionStart, this.sink.selectionEnd, 'end');
                this.fit();
                this.onEditorInput(null);
            }
        } finally {
            this.inserting = false;
        }
    }

    async paste(text) {
        const row = this.row;
        const col = this.col;
        const rule = this.currentRule();
        if (rule.disabled) {
            return;
        }

        const result = checkInput(rule, text, this.map.messages, this.map.reading);
        if (!result.ok && rule.policy !== 'accept') {
            this.rejectPaste(rule, text, result.error);
            return;
        }

        if (this.opts.commitMode === 'optimistic' || !result.ok) {
            const [inline, data] = textArgs(text);
            this.sendChange('PasteAsync', row, col, inline, true, data, this.version);
            return;
        }

        this.lostWhileWaiting = false;
        this.setState(COMMITTING);
        this.updateSink();
        let response;
        try {
            const [inline, data] = textArgs(text);
            response = await this.answered(this.dotnet.invokeMethodAsync('PasteAsync', row, col, inline, false, data, this.version));
        } catch {
            response = { ok: false, error: this.map.messages.canceled, stored: false };
        }

        if (this.disposed) {
            return;
        }

        this.setState(READY);
        this.updateSink();
        if (response.ok || response.stored || this.lostWhileWaiting) {
            this.replay();
            return;
        }

        this.queue = [];
        if (this.isFocusOutside()) {
            const current = this.currentRule();
            if (current.policy !== 'revert') {
                const [inline, data] = textArgs(text);
                this.sendChange('PasteAsync', this.row, this.col, inline, true, data, this.version);
            }
            return;
        }

        this.rejectPaste(rule, text, response.error);
    }

    rejectPaste(rule, text, error) {
        if (rule.policy === 'stay' && this.canEdit(rule)) {
            this.startInput(text);
            this.showError(error);
        } else {
            this.notice(error);
        }
    }

    notice(message) {
        this.tip.textContent = message;
        this.tip.hidden = false;
        this.placeTip();
        this.syncNote();
    }

    // ---- Key handling ----

    // App keys (ReadyKeys, EditingKeys) come first; a null assignment leaves the key to the browser
    handleKey(k) {
        if (this.map.isEmpty) {
            return false;
        }

        const table = this.state === READY ? this.opts.readyKeys : this.opts.editingKeys;
        const combo = comboOf(k);
        if (table && Object.hasOwn(table, combo)) {
            const command = table[combo];
            return command ? this.runCommand(command, k.repeat) : false;
        }

        return this.builtinKey(k);
    }

    takesReadyKey(k) {
        const table = this.opts.readyKeys;
        const combo = comboOf(k);
        if (table && Object.hasOwn(table, combo)) {
            return Boolean(table[combo]);
        }

        return (k.ctrl && !k.alt && READY_CTRL_KEYS.has(k.key.toLowerCase())) || (k.shift && !k.alt && (k.key === 'F10')) || (k.key === 'ContextMenu');
    }

    builtinKey(k) {
        if (this.state === CUSTOM) {
            return true;
        }

        if (this.popupKind && this.isEditing() && this.popupKey(k)) {
            return true;
        }

        return this.state === READY ? this.readyKey(k) : this.editingKey(k);
    }

    // The browser's default action would be the pressed key's, so the command's key runs like a replayed one
    runCommand(name, repeat) {
        if (HIDE_COMMANDS[name]) {
            if (this.state === READY) {
                this.hideLines(name);
            }
            return true;
        }

        const key = COMMAND_KEYS[name];
        return key ? this.builtinKey({ key: key.key, shift: !!key.shift, ctrl: !!key.ctrl, alt: !!key.alt, repeat, replay: true }) : false;
    }

    readyKey(k) {
        const rule = this.currentRule();
        this.hideTip();
        if (k.ctrl && !k.alt) {
            switch (k.key.toLowerCase()) {
                case 'z':
                    this.history(k.shift);
                    return true;
                case 'y':
                    this.history(true);
                    return true;
                case 'a':
                    this.selectAll();
                    return true;
                case 'd':
                    this.fillFrom('FillDownAsync');
                    return true;
                case 'r':
                    this.fillFrom('FillRightAsync');
                    return true;
                case ';':
                    this.enterToday();
                    return true;
                case ':':
                    this.enterCurrentTime();
                    return true;
                case ' ':
                    this.selectLines(false);
                    return true;
                case 'enter':
                    this.fillWithActive();
                    return true;
                case 'home':
                    this.jumpHome(k.shift);
                    return true;
                case 'end':
                    this.jump('end', k.shift);
                    return true;
                case 'arrowup':
                case 'arrowdown':
                case 'arrowleft':
                case 'arrowright':
                    this.jump(k.key.substring(5).toLowerCase(), k.shift);
                    return true;
                default:
                    return false;
            }
        }

        if ((k.key === 'F10' && k.shift && !k.alt) || k.key === 'ContextMenu') {
            this.openMenuAtCell();
            return true;
        }

        if (k.shift && !k.alt && EXTEND_KEYS.has(k.key)) {
            this.extendByKey(k.key);
            return true;
        }

        if (k.shift && !k.alt && k.key === ' ') {
            this.selectLines(true);
            return true;
        }

        if (k.alt && (k.key === 'ArrowDown' || k.key === 'ArrowUp')) {
            if (k.key === 'ArrowDown') {
                this.openDrop();
            }
            return true;
        }

        switch (k.key) {
            case 'ArrowUp':
                return this.arrow('up');
            case 'ArrowDown':
                return this.arrow('down');
            case 'ArrowLeft':
                return this.arrow('left');
            case 'ArrowRight':
                return this.arrow('right');
            case 'Enter':
                if (k.alt) {
                    // Alt+Enter only means a line break while typing, so it is swallowed here
                    return true;
                }
                if (this.opts.readyEnter === 'edit' && this.canEdit(rule)) {
                    this.startEdit();
                } else if (this.opts.readyEnter === 'edit' && this.canOpenCustom(rule)) {
                    this.openCustom();
                } else {
                    this.enterMove(k.shift, !k.repeat);
                }
                return true;
            case 'Tab':
                if (k.replay && this.leavesOnTab(k.shift)) {
                    this.focusOutside(k.shift);
                    return true;
                }
                return this.tabMove(k.shift);
            case 'Home':
                this.moveTo(this.row, 0);
                return true;
            case 'End':
                this.moveTo(this.row, this.map.cols - 1);
                return true;
            case 'PageUp':
                this.page(-1);
                return true;
            case 'PageDown':
                this.page(1);
                return true;
            case 'F2':
                if (this.canEdit(rule)) {
                    this.startEdit();
                } else if (this.canOpenCustom(rule)) {
                    this.openCustom();
                }
                return true;
            case 'Escape':
                this.clearCopy();
                return true;
            case 'Delete':
                if (this.hasRange()) {
                    const range = this.selectionRange();
                    this.sendChange('ClearRangeAsync', range.top, range.left, range.bottom, range.right, this.version);
                } else if (!rule.disabled) {
                    this.sendChange('ClearAsync', this.row, this.col, this.version);
                }
                return true;
            case 'Backspace':
                if (this.canEdit(rule)) {
                    this.startInput('');
                }
                return true;
            case ' ':
                if (rule.kind === 'check') {
                    if (!rule.disabled) {
                        this.sendChange('ToggleAsync', this.row, this.col, this.version);
                    }
                    return true;
                }
                break;
            default:
                break;
        }

        if (k.replay && k.key.length === 1 && !k.ctrl && (!k.alt || IS_MAC)) {
            // Replayed characters never reached the sink, so start input with them explicitly
            if (this.canEdit(rule)) {
                this.startInput(k.key);
                this.onEditorInput(null, true);
                this.advanceIfFull();
            }
            return true;
        }

        // Printable keys keep their default action and land in the sink; the input event then starts input mode
        return false;
    }

    editingKey(k) {
        if (k.ctrl && !k.alt && k.key === ';') {
            this.insertText(formatDate(today(), this.map.reading));
            return true;
        }

        if (k.ctrl && !k.alt && k.key === ':') {
            this.insertText(formatTime(currentTime(), this.map.reading));
            return true;
        }

        if (k.alt && (k.key === 'ArrowDown' || k.key === 'ArrowUp')) {
            if (k.key === 'ArrowDown') {
                this.openDrop();
            } else {
                this.closePopup();
            }
            return true;
        }

        switch (k.key) {
            case 'Escape':
                if (this.liveCompletion()) {
                    this.closePopup();
                    this.dropCompletion();
                    return true;
                }
                this.finishEdit();
                return true;
            case 'Enter':
                if (k.alt) {
                    if (this.currentRule().multiline) {
                        this.insertText('\n');
                    }
                    return true;
                }
                if (k.ctrl) {
                    this.commitInPlace();
                    return true;
                }
                this.commit(() => this.enterMove(k.shift, !k.repeat));
                return true;
            case 'Tab':
                if (this.leavesOnTab(k.shift)) {
                    // Leaving the sheet: send the commit without waiting and let the browser move focus
                    this.commit(null, true);
                    if (k.replay) {
                        this.focusOutside(k.shift);
                        return true;
                    }
                    return false;
                }
                this.commit(() => this.tabMove(k.shift));
                return true;
            case 'F2':
                this.setState(this.state === INPUT ? EDIT : INPUT);
                return true;
            case 'ArrowUp':
            case 'ArrowDown':
            case 'ArrowLeft':
            case 'ArrowRight':
                if (this.state === INPUT) {
                    const dir = k.key.substring(5).toLowerCase();
                    this.commit(() => {
                        if (k.ctrl) {
                            this.jump(dir, k.shift);
                        } else if (k.shift) {
                            this.extendByKey(k.key);
                        } else {
                            this.arrow(dir);
                        }
                    });
                    return true;
                }
                if (k.replay) {
                    this.replayCaret(k);
                    return true;
                }
                return false;
            case 'PageUp':
            case 'PageDown':
                if (this.state === INPUT) {
                    const step = k.key === 'PageUp' ? -1 : 1;
                    this.commit(() => this.page(step));
                }
                return true;
            default:
                break;
        }

        if (k.replay && ((k.key === 'Backspace') || (k.key === 'Delete'))) {
            this.replayDelete(k.key === 'Backspace');
            return true;
        }

        if (k.replay && !k.alt && ((k.key === 'Home') || (k.key === 'End'))) {
            this.replayCaret(k);
            return true;
        }

        if (k.replay && k.key.length === 1 && !k.ctrl && (!k.alt || IS_MAC)) {
            this.sink.setRangeText(k.key, this.sink.selectionStart, this.sink.selectionEnd, 'end');
            this.fit();
            this.onEditorInput(null, true);
            this.advanceIfFull();
            return true;
        }

        return false;
    }

    // A replayed key gets no default action from the browser, so these keys are done here
    replayDelete(back) {
        const sink = this.sink;
        const start = sink.selectionStart;
        const end = sink.selectionEnd;
        if (start !== end) {
            sink.setRangeText('', start, end, 'end');
        } else if (back && (start > 0)) {
            sink.setRangeText('', start - deleteSize(sink.value, start, true), start, 'end');
        } else if (!back && (end < sink.value.length)) {
            sink.setRangeText('', end, end + deleteSize(sink.value, end, false), 'end');
        } else {
            return;
        }

        this.fit();
        this.onEditorInput(null);
    }

    replayCaret(k) {
        const sink = this.sink;
        const value = sink.value;
        const backward = sink.selectionDirection === 'backward';
        const anchor = backward ? sink.selectionEnd : sink.selectionStart;
        const focus = backward ? sink.selectionStart : sink.selectionEnd;
        const lineStart = lineStartOf(value, focus);
        const next = value.indexOf('\n', focus);
        const lineEnd = next < 0 ? value.length : next;
        let caret;
        if (!k.shift && (sink.selectionStart !== sink.selectionEnd) && ((k.key === 'ArrowLeft') || (k.key === 'ArrowRight'))) {
            caret = k.key === 'ArrowLeft' ? sink.selectionStart : sink.selectionEnd;
        } else if (k.key === 'Home') {
            caret = k.ctrl ? 0 : lineStart;
        } else if (k.key === 'End') {
            caret = k.ctrl ? value.length : lineEnd;
        } else if (k.key === 'ArrowLeft') {
            caret = Math.max(0, focus - deleteSize(value, focus, true));
        } else if (k.key === 'ArrowRight') {
            caret = Math.min(value.length, focus + deleteSize(value, focus, false));
        } else {
            caret = lineCaret(value, focus, k.key === 'ArrowUp');
        }

        if (k.shift) {
            sink.setSelectionRange(Math.min(anchor, caret), Math.max(anchor, caret), caret < anchor ? 'backward' : 'forward');
        } else {
            sink.setSelectionRange(caret, caret);
        }
    }

    // Returns true when handled; Enter and Tab only insert the value and fall through to the normal commit
    popupKey(k) {
        if (k.ctrl) {
            return false;
        }

        if (k.alt) {
            if (k.key === 'ArrowUp') {
                this.closePopup();
                return true;
            }
            if (k.key === 'ArrowDown') {
                if (this.popupKind === 'calendar' && !this.calendarNav) {
                    this.openCalendar(true);
                } else {
                    this.closePopup();
                }
                return true;
            }
            return false;
        }

        if (this.popupKind === 'calendar') {
            return this.calendarKey(k);
        }

        const last = this.popupItems.length - 1;
        switch (k.key) {
            case 'ArrowDown':
                this.moveHighlight(Math.min(this.popupIndex + 1, last));
                return true;
            case 'ArrowUp':
                this.moveHighlight(Math.max(this.popupIndex - 1, this.popupKind === 'suggest' ? -1 : 0));
                return true;
            case 'PageDown':
                this.moveHighlight(Math.min(Math.max(this.popupIndex, 0) + LIST_PAGE, last));
                return true;
            case 'PageUp':
                this.moveHighlight(Math.max(this.popupIndex - LIST_PAGE, 0));
                return true;
            case 'Enter':
            case 'Tab':
                if (this.popupIndex >= 0) {
                    this.takeHighlight();
                }
                return false;
            case 'Escape':
                this.closePopup();
                this.dropCompletion();
                return true;
            default:
                return false;
        }
    }

    takeHighlight() {
        const item = this.popupItems[this.popupIndex];
        if (this.popupMoved || (item.text !== this.sink.value)) {
            this.sink.value = item.text;
            this.picked = item.value;
        }
    }

    // Arrows pick a day only in a calendar opened with Alt+Down, not in the one shown while editing
    calendarKey(k) {
        if (!this.calendarNav) {
            return false;
        }

        const focus = this.calFocus ?? today();
        switch (k.key) {
            case 'ArrowLeft':
                this.moveCalendarFocus(addDays(focus, -1));
                return true;
            case 'ArrowRight':
                this.moveCalendarFocus(addDays(focus, 1));
                return true;
            case 'ArrowUp':
                this.moveCalendarFocus(addDays(focus, -7));
                return true;
            case 'ArrowDown':
                this.moveCalendarFocus(addDays(focus, 7));
                return true;
            case 'PageUp':
                this.moveCalendarFocus(addMonths(focus, -1));
                return true;
            case 'PageDown':
                this.moveCalendarFocus(addMonths(focus, 1));
                return true;
            case 'Enter':
            case 'Tab':
                if (inDateRange(focus, this.currentRule())) {
                    this.sink.value = formatDate(focus, this.map.reading);
                }
                return false;
            case 'Escape':
                this.closePopup();
                return true;
            default:
                return false;
        }
    }

    // ---- Movement ----

    arrow(dir) {
        const next = findNext(this.map, this.row, this.col, dir, this.opts.skipReadOnly === 'all', false);
        if (next) {
            this.moveTo(next.r, next.c);
        }
        return true;
    }

    enterMove(back, allowAdd = true) {
        const direction = this.opts.enterDirection;
        if (direction === 'none' || this.map.isEmpty) {
            return;
        }

        if (this.hasRange()) {
            this.moveInRange(direction === 'right' ? 'row' : 'col', back);
            return;
        }

        // Enter after Tabbing right returns to the column where the Tab run started, one row down (as in Excel)
        const start = direction === 'down' && !back && this.tabStartCol >= 0 ? this.tabStartCol : this.col;
        const next = enterTarget(this.map, this.opts, this.row, this.col, back, start);

        // Only an input cell adds a row, never a read-only cell or label, even with no input cell below
        if (next) {
            this.moveTo(next.r, next.c);
        } else if (!back && allowAdd && this.opts.lastRowEnter === 'add' && (direction === 'down' || this.opts.rowEnd === 'next') && !this.cyclesInGroup() && !this.map.isDisabled(this.row, this.col)) {
            this.addRow();
        }
    }

    cyclesInGroup() {
        return this.opts.groupEnd !== 'next' && this.currentGroup() !== null;
    }

    async addRow() {
        const row = this.row;
        const col = this.col;
        this.clearCopy();
        const mark = this.markWait();
        this.setState(COMMITTING);
        this.updateSink();
        let added = false;
        try {
            // C# runs this after the commits sent before it, so undo sees the commit first, then the row add
            added = await this.answered(this.dotnet.invokeMethodAsync('AddRowFromScriptAsync', row, col, this.version));
        } catch {
            added = false;
        }

        if (this.disposed) {
            return;
        }

        this.setState(READY);
        this.updateSink();
        // C# sends the updated sheet map before returning, so the new row is already known here
        const moved = this.cellAfterWait({ r: row, c: col }, mark);
        if (added && !moved.lost && this.row === moved.r && this.col === moved.c) {
            this.enterMove(false, false);
        }
        this.replay();
    }

    tabTarget(back) {
        return this.map.isEmpty ? null : tabTarget(this.map, this.opts, this.row, this.col, back);
    }

    currentGroup() {
        return this.map.isEmpty ? null : this.map.groupAt(this.row, this.col);
    }

    leavesOnTab(back) {
        return !this.hasRange() && !this.cyclesInGroup() && this.tabTarget(back) === null && this.opts.rowEnd === 'leave';
    }

    // The browser's Tab cannot follow the asynchronous commit of a custom editor, so the element is found in document order
    focusOutside(back) {
        const position = back ? Node.DOCUMENT_POSITION_PRECEDING : Node.DOCUMENT_POSITION_FOLLOWING;
        const targets = [...document.querySelectorAll(TABBABLE)].filter(x => x.tabIndex >= 0 && !this.root.contains(x) && (this.root.compareDocumentPosition(x) & position));
        for (const target of back ? targets.reverse() : targets) {
            target.focus();
            if (document.activeElement === target) {
                return;
            }
        }
    }

    // Returns false at the row end when set to leave the sheet, so the browser's default Tab moves focus out
    tabMove(back) {
        if (!this.map.isEmpty && this.hasRange()) {
            this.moveInRange('row', back);
            return true;
        }

        const group = this.currentGroup();
        const next = this.tabTarget(back);
        if (!next) {
            return this.cyclesInGroup() || this.opts.rowEnd !== 'leave';
        }

        const start = this.tabStartCol >= 0 ? this.tabStartCol : this.col;
        const sameRow = this.map.visibleCell(next.r, next.c).r === this.map.visibleCell(this.row, this.col).r;
        this.moveTo(next.r, next.c);
        if (!back && sameRow && this.opts.tabReturn && group === null && this.map.groupAt(next.r, next.c) === null) {
            this.tabStartCol = start;
        }
        return true;
    }

    moveInRange(order, back) {
        const next = nextInRange(this.map, this.selectionRange(), this.row, this.col, order, back, this.opts.skipReadOnly !== 'none');
        if (next) {
            this.moveTo(next.r, next.c, { keep: true });
        }
    }

    page(step) {
        if (this.map.isEmpty) {
            return;
        }

        const { bottom } = this.map.mergeAt(this.row, this.col) ?? { bottom: this.row };
        this.moveTo(pageTarget(this.map.rowTops, step > 0 ? bottom : this.row, step, this.pageHeight()), this.col);
    }

    pageHeight() {
        const height = (this.opts.autosize ? window.innerHeight : this.viewport.clientHeight - this.map.headerHeight) - this.frozenHeight;
        return Math.max(this.map.defaultRowHeight, height - this.map.defaultRowHeight);
    }

    moveTo(row, col, { scroll = true, keep = false } = {}) {
        this.closePopup();
        this.closeMenu();
        this.tip.hidden = true;
        if (this.map.isEmpty) {
            this.place();
            this.updateSink();
            return;
        }

        this.tabStartCol = -1;
        const near = this.map.visibleCell(clamp(row, 0, this.map.rows - 1), clamp(col, 0, this.map.cols - 1));
        const target = this.map.anchorOf(near.r, near.c);
        this.row = target.r;
        this.col = target.c;
        if (!keep) {
            this.collapse();
        }
        this.place();
        this.updateSink();
        if (scroll) {
            this.frame.scrollIntoView({ block: 'nearest', inline: 'nearest' });
            if (!this.note.hidden) {
                this.placeNote();
            }
        }
        this.notifyActive();
    }

    // ---- Additional key operations ----

    enterToday() {
        if (this.canEdit(this.currentRule())) {
            this.startInput(formatDate(today(), this.map.reading));
        }
    }

    enterCurrentTime() {
        if (this.canEdit(this.currentRule())) {
            this.startInput(formatTime(currentTime(), this.map.reading));
        }
    }

    commitInPlace() {
        if (!this.hasRange()) {
            this.commit(null);
            return;
        }

        const rule = this.currentRule();
        const text = this.sink.value;
        const picked = this.picked;
        const result = checkInput(rule, text, this.map.messages, this.map.reading, picked);
        if (!result.ok && rule.policy === 'stay') {
            this.showError(result.error);
            return;
        }

        this.finishEdit();
        this.fillRange(text, this.selectionRange(), picked);
    }

    fillWithActive() {
        if (!this.hasRange()) {
            return;
        }

        const range = this.selectionRange();
        const text = this.textAtOnce(this.row, this.col);
        if (text !== null) {
            this.fillRange(text, range);
            return;
        }

        const mark = this.markWait();
        this.holdForText(this.row, this.col).then((read) => {
            if (this.disposed) {
                return;
            }

            if ((read !== null) && (mark === this.generation) && !this.movedWhileRead()) {
                this.fillRange(read, range);
                return;
            }

            this.replay();
        });
    }

    fillRange(text, range, picked = null) {
        const [inline, data] = textArgs(text);
        this.runRange('FillAsync', range.top, range.left, range.bottom, range.right, inline, this.row, this.col, picked, data);
    }

    fillFrom(method) {
        const range = this.selectionRange();
        this.runRange(method, range.top, range.left, range.bottom, range.right);
    }

    async runRange(method, ...args) {
        this.clearCopy();
        this.setState(COMMITTING);
        this.updateSink();
        let result = null;
        try {
            result = await this.answered(this.dotnet.invokeMethodAsync(method, ...args, this.version));
        } catch {
            result = null;
        }

        if (this.disposed) {
            return;
        }

        this.setState(READY);
        this.updateSink();
        if (result?.message) {
            this.notice(result.message);
        }
        this.replay();
    }

    jumpHome(extend) {
        if (this.map.isEmpty) {
            return;
        }

        // With frozen panes, Ctrl+Home goes to the top-left cell of the unfrozen area, as in Excel
        const home = { r: Math.min(this.frozenRows, this.map.rows - 1), c: Math.min(this.frozenCols, this.map.cols - 1) };
        const first = this.opts.skipReadOnly === 'all' ? firstInputCell(this.map) : home;
        if (extend) {
            this.extendTo(first.r, first.c);
        } else {
            this.moveTo(first.r, first.c);
        }
    }

    async jump(direction, extend) {
        if (this.map.isEmpty) {
            return;
        }

        const from = extend ? this.extent : { r: this.row, c: this.col };
        this.setState(COMMITTING);
        this.updateSink();
        let target = null;
        try {
            target = await this.answered(this.dotnet.invokeMethodAsync('FindEdgeAsync', from.r, from.c, direction, this.version));
        } catch {
            target = null;
        }

        if (this.disposed) {
            return;
        }

        this.setState(READY);
        this.updateSink();
        if (target && extend) {
            const across = direction === 'left' || direction === 'right';
            const along = direction === 'up' || direction === 'down';
            this.extendTo(across ? this.extent.r : target[0], along ? this.extent.c : target[1]);
        } else if (target) {
            this.moveTo(target[0], target[1]);
        }
        this.replay();
    }

    // ---- Range selection ----

    selectionRange() {
        return this.map.expandRange(rangeOf(this.anchor, this.extent));
    }

    hasRange() {
        if (this.anchor.r === this.extent.r && this.anchor.c === this.extent.c) {
            return false;
        }

        const range = this.selectionRange();
        const own = this.map.mergeAt(this.row, this.col) ?? { top: this.row, left: this.col, bottom: this.row, right: this.col };
        return range.top !== own.top || range.left !== own.left || range.bottom !== own.bottom || range.right !== own.right;
    }

    collapse() {
        this.anchor = { r: this.row, c: this.col };
        this.extent = { r: this.row, c: this.col };
    }

    clampCell(cell) {
        return { r: clamp(cell.r, 0, Math.max(this.map.rows - 1, 0)), c: clamp(cell.c, 0, Math.max(this.map.cols - 1, 0)) };
    }

    select(anchor, extent, active = anchor, { scroll = true } = {}) {
        if (!this.map.isEmpty) {
            const from = this.clampCell(active);
            if (this.map.isHidden(from.r, from.c)) {
                const inside = this.map.visibleIn(this.map.expandRange(rangeOf(this.clampCell(anchor), this.clampCell(extent))), from);
                if (!inside) {
                    this.moveTo(from.r, from.c, { scroll });
                    return;
                }
                active = inside;
            }
        }

        this.moveTo(active.r, active.c, { scroll, keep: true });
        this.anchor = this.clampCell(anchor);
        this.extent = this.clampCell(extent);
        this.placeSelection();
        this.notifyActive();
    }

    selectAll() {
        if (this.map.isEmpty) {
            return;
        }

        this.select({ r: 0, c: 0 }, { r: this.map.rows - 1, c: this.map.cols - 1 }, { r: this.row, c: this.col }, { scroll: false });
    }

    extendByKey(key) {
        let { r, c } = this.extent;
        const start = this.map.visibleIn(rangeOf(this.anchor, this.extent), this.extent) ?? this.extent;
        if (key === 'ArrowLeft' || key === 'ArrowRight') {
            c = start.c;
        } else {
            r = start.r;
        }
        // From a merged corner, step from the merge's edge so the extent jumps over the whole merge
        const merge = this.map.mergeAt(r, c) ?? { top: r, left: c, bottom: r, right: c };
        switch (key) {
            case 'ArrowUp':
                r = nextLine(this.map.drawnTops, merge.top, -1);
                break;
            case 'ArrowDown':
                r = nextLine(this.map.drawnTops, merge.bottom, 1);
                break;
            case 'ArrowLeft':
                c = nextLine(this.map.drawnLefts, merge.left, -1);
                break;
            case 'ArrowRight':
                c = nextLine(this.map.drawnLefts, merge.right, 1);
                break;
            case 'Home':
                r = this.extent.r;
                c = this.map.visibleCell(0, 0).c;
                break;
            case 'End':
                r = this.extent.r;
                c = visibleLine(this.map.drawnLefts, this.map.cols - 1);
                break;
            case 'PageUp':
                r = pageTarget(this.map.rowTops, clamp(merge.top, 0, this.map.rows - 1), -1, this.pageHeight());
                break;
            default:
                r = pageTarget(this.map.rowTops, clamp(merge.bottom, 0, this.map.rows - 1), 1, this.pageHeight());
                break;
        }
        // Hidden rows and columns at the end stay selected when there is nothing further to show
        const held = this.extent;
        if (isEmptyLine(this.map.drawnTops, held.r) && (r === start.r || (r >= merge.top && r <= merge.bottom))) {
            r = held.r;
        }
        if (isEmptyLine(this.map.drawnLefts, held.c) && (c === start.c || (c >= merge.left && c <= merge.right))) {
            c = held.c;
        }
        this.extendTo(r, c);
    }

    extendTo(row, col, { scroll = true } = {}) {
        if (this.map.isEmpty) {
            return;
        }

        this.extent = this.clampCell({ r: row, c: col });
        this.placeSelection();
        if (scroll) {
            this.scrollToCell(this.extent.r, this.extent.c);
        }
        this.notifyActive();
    }

    selectHeader(head, shift) {
        if (this.map.isEmpty) {
            return;
        }

        const last = { r: this.map.rows - 1, c: this.map.cols - 1 };
        const here = { r: this.row, c: this.col };
        if (head.kind === 'all') {
            this.selectAll();
        } else if (head.kind === 'column' && shift) {
            this.select({ r: 0, c: this.anchor.c }, { r: last.r, c: head.index }, here, { scroll: false });
        } else if (head.kind === 'column') {
            this.select({ r: 0, c: head.index }, { r: last.r, c: head.index }, { r: this.visibleTopLeft().r, c: head.index }, { scroll: false });
        } else if (shift) {
            this.select({ r: this.anchor.r, c: 0 }, { r: head.index, c: last.c }, here, { scroll: false });
        } else {
            this.select({ r: head.index, c: 0 }, { r: head.index, c: last.c }, { r: head.index, c: this.visibleTopLeft().c }, { scroll: false });
        }
    }

    selectLines(rows) {
        if (this.map.isEmpty) {
            return;
        }

        const last = { r: this.map.rows - 1, c: this.map.cols - 1 };
        const here = { r: this.row, c: this.col };
        if (rows) {
            this.select({ r: this.anchor.r, c: 0 }, { r: this.extent.r, c: last.c }, here, { scroll: false });
        } else {
            this.select({ r: 0, c: this.anchor.c }, { r: last.r, c: this.extent.c }, here, { scroll: false });
        }
    }

    visibleTopLeft() {
        if (this.opts.autosize) {
            return { r: 0, c: 0 };
        }

        return {
            r: this.frozenRows > 0 ? 0 : indexAt(this.map.rowTops, this.viewport.scrollTop),
            c: this.frozenCols > 0 ? 0 : indexAt(this.map.colLefts, this.viewport.scrollLeft),
        };
    }

    placeSelection() {
        const shown = new Set();
        const range = !this.map.isEmpty && this.hasRange() ? this.map.visibleRange(this.selectionRange()) : null;
        if (range) {
            for (const piece of selectionPieces(range, this.frozenRows, this.frozenCols)) {
                this.drawSelection(this.selections[piece.pane], piece);
                shown.add(piece.pane);
            }
        }

        for (const [pane, element] of Object.entries(this.selections)) {
            element.hidden = !shown.has(pane);
        }
        this.placeCopyRange();
        this.placeHandle();
    }

    placeCopyRange() {
        const copied = this.copied;
        const shown = new Set();
        const range = copied && !this.map.isEmpty && (copied.bottom < this.map.rows) && (copied.right < this.map.cols) ? this.map.visibleRange(copied) : null;
        if (range) {
            for (const piece of selectionPieces(range, this.frozenRows, this.frozenCols)) {
                const element = this.copyRanges[piece.pane];
                this.drawSelection(element, piece);
                const style = element.style;
                style.clipPath = '';
                style.setProperty('--mussel-sheet-copy-edge-top', piece.edges.top ? '' : '0px');
                style.setProperty('--mussel-sheet-copy-edge-left', piece.edges.left ? '' : '0px');
                style.setProperty('--mussel-sheet-copy-edge-bottom', piece.edges.bottom ? '' : '0px');
                style.setProperty('--mussel-sheet-copy-edge-right', piece.edges.right ? '' : '0px');
                shown.add(piece.pane);
            }
        }

        for (const [pane, element] of Object.entries(this.copyRanges)) {
            element.hidden = !shown.has(pane);
        }
    }

    placeHandle() {
        const range = this.opts.allowFill && this.state === READY && !this.map.isEmpty ? this.map.visibleRange(this.fillSource()) : null;
        this.handle.hidden = !range;
        if (!range) {
            return;
        }

        moveInto(this.decorLayers[paneOf(range.bottom, range.right, this.frozenRows, this.frozenCols)], this.handle);
        const box = this.map.cellBox(range.bottom, range.right);
        const style = this.handle.style;
        style.left = `${box.x + box.w - 4}px`;
        style.top = `${box.y + box.h - 4}px`;
    }

    fillSource() {
        return this.hasRange()
            ? this.selectionRange()
            : this.map.mergeAt(this.row, this.col) ?? { top: this.row, left: this.col, bottom: this.row, right: this.col };
    }

    placeFillRange(target) {
        const shown = new Set();
        const range = target ? this.map.visibleRange(target) : null;
        if (range) {
            for (const piece of selectionPieces(range, this.frozenRows, this.frozenCols)) {
                const element = this.fillRanges[piece.pane];
                this.drawSelection(element, piece);
                element.style.clipPath = '';
                shown.add(piece.pane);
            }
        }

        for (const [pane, element] of Object.entries(this.fillRanges)) {
            element.hidden = !shown.has(pane);
        }
    }

    drawSelection(element, piece) {
        const first = this.map.cellBox(piece.top, piece.left);
        const last = this.map.cellBox(piece.bottom, piece.right);
        const edges = piece.edges;
        const left = first.x - (edges.left ? 1 : 0);
        const top = first.y - (edges.top ? 1 : 0);
        const width = last.x + last.w - left;
        const height = last.y + last.h - top;
        const style = element.style;
        style.left = `${left}px`;
        style.top = `${top}px`;
        style.width = `${width}px`;
        style.height = `${height}px`;
        style.borderTopWidth = edges.top ? '' : '0';
        style.borderLeftWidth = edges.left ? '' : '0';
        style.borderBottomWidth = edges.bottom ? '' : '0';
        style.borderRightWidth = edges.right ? '' : '0';
        const own = this.map.mergeAt(this.row, this.col) ?? { top: this.row, left: this.col, bottom: this.row, right: this.col };
        const inside = own.top <= piece.bottom && own.bottom >= piece.top && own.left <= piece.right && own.right >= piece.left;
        if (inside) {
            const active = this.map.cellRect(this.row, this.col);
            const x = active.x - left;
            const y = active.y - top;
            style.clipPath = `path(evenodd, "M0 0H${width}V${height}H0Z M${x} ${y}H${x + active.w}V${y + active.h}H${x}Z")`;
        } else {
            style.clipPath = '';
        }
    }

    // Scrolls an invisible probe positioned from the sheet map into view, so the cell itself need not be rendered
    scrollToCell(row, col) {
        const pane = paneOf(row, col, this.frozenRows, this.frozenCols);
        moveInto(this.decorLayers[pane], this.probe);
        const rect = this.map.cellRect(row, col);
        const style = this.probe.style;
        style.left = `${rect.x}px`;
        style.top = `${rect.y}px`;
        style.width = `${rect.w}px`;
        style.height = `${rect.h}px`;
        this.setScrollMargin(style, pane);
        this.probe.scrollIntoView({ block: 'nearest', inline: 'nearest' });
    }

    // Keeps unfrozen cells clear of the headers and the frozen part; frozen cells need no margin
    setScrollMargin(style, pane) {
        const rows = pane === 'main' || pane === 'l';
        const cols = pane === 'main' || pane === 't';
        style.scrollMarginTop = rows ? `${this.map.headerHeight + this.frozenHeight}px` : '0px';
        style.scrollMarginLeft = cols ? `${this.map.rowHeaderWidth + this.frozenWidth}px` : '0px';
    }

    // The input is not moved during an IME composition, which would break it; it moves once the composition ends
    attachToPane() {
        const pane = paneOf(this.row, this.col, this.frozenRows, this.frozenCols);
        this.pane = pane;
        moveInto(this.decorLayers[pane], this.frame);
        moveInto(this.decorLayers[pane], this.drop);
        moveInto(this.inputLayers[pane], this.tip);
        moveInto(this.inputLayers[pane], this.note);
        if (!this.composing) {
            moveInto(this.inputLayers[pane], this.sink);
        }
        return pane;
    }

    get frozenRows() {
        return Math.min(this.opts.frozenRows ?? 0, this.map.rows);
    }

    get frozenCols() {
        return Math.min(this.opts.frozenColumns ?? 0, this.map.cols);
    }

    get frozenHeight() {
        return this.map.rowTops[this.frozenRows];
    }

    get frozenWidth() {
        return this.map.colLefts[this.frozenCols];
    }

    // Positions come from the sheet map, not the DOM, so rows that are not rendered still work
    place() {
        this.applySizes();
        if (this.map.isEmpty) {
            this.frame.hidden = true;
            this.drop.hidden = true;
            this.placeSelection();
            this.placeCaps();
            this.syncNote();
            return;
        }

        const pane = this.attachToPane();
        this.frame.hidden = false;
        const rect = this.map.cellRect(this.row, this.col);
        // With no headers, the frame moves inside row 1 / column A so the sheet edge does not cut it
        const box = this.map.mergeAt(this.row, this.col) ?? { top: this.row, left: this.col };
        const edgeTop = this.map.rowTops[box.top] === 0 && this.map.headerHeight === 0;
        const edgeLeft = this.map.colLefts[box.left] === 0 && this.map.rowHeaderWidth === 0;
        this.sink.classList.toggle('mussel-sheet-edge-t', edgeTop);
        this.sink.classList.toggle('mussel-sheet-edge-l', edgeLeft);
        const frame = this.frame.style;
        frame.left = `${rect.x - (edgeLeft ? 0 : 1)}px`;
        frame.top = `${rect.y - (edgeTop ? 0 : 1)}px`;
        frame.width = `${rect.w + (edgeLeft ? 0 : 1)}px`;
        frame.height = `${rect.h + (edgeTop ? 0 : 1)}px`;
        this.setScrollMargin(frame, pane);
        const sink = this.sink.style;
        sink.left = `${rect.x}px`;
        sink.top = `${rect.y}px`;
        sink.width = `${rect.w - 1}px`;
        sink.height = `${rect.h - 1}px`;
        const multiline = !!this.currentRule().multiline;
        this.sink.classList.toggle('mussel-sheet-ml', multiline);
        sink.lineHeight = multiline ? '' : `${rect.h - 1}px`;
        this.cellWidth = rect.w - 1;
        this.cellHeight = rect.h - 1;
        this.fit();
        this.placeDrop(rect);
        this.placeSelection();
        if (!this.tip.hidden) {
            this.placeTip();
        }
        this.syncNote();
        this.placeFloatings();
    }

    placeDrop(rect) {
        const rule = this.currentRule();
        const show = this.state !== CUSTOM && !rule.disabled
            && (rule.kind === 'list' || rule.kind === 'date' || this.canOpenCustom(rule));
        this.drop.hidden = !show;
        if (show) {
            const style = this.drop.style;
            style.left = `${rect.x + rect.w}px`;
            style.top = `${rect.y}px`;
            style.height = `${rect.h - 1}px`;
            style.lineHeight = `${rect.h - 1}px`;
        }
    }

    updateSink() {
        if (this.map.isEmpty) {
            this.sink.readOnly = true;
            return;
        }

        const rule = this.currentRule();
        this.sink.readOnly = this.state === COMMITTING || !this.canEdit(rule);
        this.applyHint(rule);
    }

    applyHint(rule) {
        const mode = rule.ime === 'half' && this.canEdit(rule) ? HALFWIDTH_INPUT_MODE : null;
        if (this.sink.getAttribute('inputmode') === mode) {
            return;
        }

        if (mode) {
            this.sink.setAttribute('inputmode', mode);
        } else {
            this.sink.removeAttribute('inputmode');
        }

        // Some browsers ignore an inputmode change while the element is focused, so re-focus it while ready
        if (this.state === READY && document.activeElement === this.sink) {
            this.sink.blur();
            this.focus();
        }
    }

    notifyActive() {
        clearTimeout(this.activeTimer);
        this.activeTimer = setTimeout(() => {
            const key = this.selectionKey();
            if (this.notified === key) {
                return;
            }
            this.notified = key;
            const range = this.selectionRange();
            this.send('OnActiveCellChangedAsync', this.row, this.col, range.top, range.left, range.bottom, range.right, this.version);
        }, ACTIVE_NOTIFY_DELAY_MS);
    }

    // ---- Editing ----

    startInput(text) {
        this.setState(INPUT);
        this.sink.value = text;
        this.showEditor();
        this.sink.setSelectionRange(text.length, text.length);
    }

    // Editing starts at once when the text is at hand, so replayed keys that follow go to the editor
    startEdit(then = null) {
        const row = this.row;
        const col = this.col;
        this.lostWhileWaiting = false;
        const text = this.textAtOnce(row, col);
        if (text !== null) {
            this.enterEdit(row, col, text, then);
            return;
        }

        this.holdForText(row, col).then((read) => {
            if (!this.disposed) {
                this.enterEdit(row, col, read, then);
            }
        });
    }

    enterEdit(row, col, text, then) {
        if ((text !== null) && (row === this.row) && (col === this.col) && (this.state === READY) && !this.lostWhileWaiting && this.canEdit(this.currentRule())) {
            this.setState(EDIT);
            this.sink.value = text;
            this.showEditor();
            this.sink.setSelectionRange(text.length, text.length);
            if (this.currentRule().kind === 'date') {
                this.openCalendar(false);
            }
        }
        then?.();
        this.replay();
    }

    textAtOnce(row, col) {
        const cell = this.cellElement(row, col);
        return cell && (this.changing === 0) && this.drawnIsCurrent() ? (cell.dataset.edit ?? cell.textContent) : null;
    }

    // Keys and calls that arrive while C# answers wait as during a commit
    async holdForText(row, col) {
        const ready = this.textAtOnce(row, col);
        if (ready !== null) {
            return ready;
        }

        this.setState(COMMITTING);
        this.updateSink();
        const text = await this.answered(this.readText(row, col)).catch(() => null);
        if (!this.disposed) {
            this.setState(READY);
            this.updateSink();
        }
        return text;
    }

    editText(row, col) {
        return this.readText(row, col).catch(() => '');
    }

    readText(row, col) {
        const cell = this.cellElement(row, col);
        if (cell && (this.changing === 0) && this.drawnIsCurrent()) {
            return Promise.resolve(cell.dataset.edit ?? cell.textContent);
        }

        this.waitRead = true;
        return this.dotnet.invokeMethodAsync('GetEditTextAsync', row, col, this.version);
    }

    // Checks in JS, then moves and sends without waiting, or waits for C# if set; forceOptimistic is for leaving
    async commit(moveAction, forceOptimistic = false, advance = false) {
        const row = this.row;
        const col = this.col;
        const text = this.sink.value;
        const picked = this.picked;
        const previous = this.state;
        const rule = this.map.rule(row, col);
        const result = checkInput(rule, text, this.map.messages, this.map.reading, picked);
        if (!result.ok && rule.policy === 'stay' && !forceOptimistic) {
            this.showError(result.error);
            return;
        }

        if (!result.ok && rule.policy === 'revert') {
            this.finishEdit();
            moveAction?.();
            return;
        }

        if (forceOptimistic || this.opts.commitMode === 'optimistic' || !result.ok) {
            // Send the commit before moving, so a move that adds a row is recorded after it
            this.finishEdit();
            const [inline, data] = textArgs(text);
            this.sendChange('CommitAsync', row, col, inline, true, false, picked, data, this.version);
            moveAction?.();
            return;
        }

        this.closePopup();
        this.lostWhileWaiting = false;
        this.goneWhileWaiting = false;
        this.setState(COMMITTING);
        this.updateSink();
        let response;
        try {
            const [inline, data] = textArgs(text);
            response = await this.answered(this.dotnet.invokeMethodAsync('CommitAsync', row, col, inline, false, advance, picked, data, this.version));
        } catch {
            response = { ok: false, error: this.map.messages.canceled, stored: false };
        }

        if (this.disposed) {
            return;
        }

        if (!response.ok && !response.stored && this.lostWhileWaiting) {
            this.finishEdit();
            this.replay();
            return;
        }

        if (response.ok || response.stored || ((rule.policy === 'revert') && !advance)) {
            this.finishEdit();
            if (!this.goneWhileWaiting) {
                moveAction?.();
            }
            this.replay();
            return;
        }

        this.queue = [];
        this.setState(previous);
        this.updateSink();
        // Focus that left the sheet while C# answered stores the edit with a mark, as leaving does
        if (this.isFocusOutside()) {
            this.commit(null, true);
            return;
        }

        this.showError(response.error);
    }

    replay() {
        this.leaveHidden();
        const queued = this.queue;
        this.queue = [];
        for (const k of queued) {
            if (this.state === COMMITTING) {
                this.queue.push(k);
                continue;
            }
            if (k.call) {
                k.call();
            } else {
                this.handleKey({ ...k, replay: true });
            }
        }
    }

    async history(redo) {
        this.clearCopy();
        this.setState(COMMITTING);
        this.updateSink();
        let target = null;
        try {
            target = await this.answered(this.dotnet.invokeMethodAsync('UndoFromScriptAsync', redo, this.version));
        } catch {
            target = null;
        }

        if (this.disposed) {
            return;
        }

        this.setState(READY);
        this.updateSink();
        if (target) {
            this.select({ r: target[0], c: target[1] }, { r: target[2], c: target[3] });
        }
        this.replay();
    }

    selectionKey() {
        const range = this.selectionRange();
        return [this.row, this.col, range.top, range.left, range.bottom, range.right].join(',');
    }

    finishEdit() {
        this.closePopup();
        this.applyFont(null);
        this.finishing = true;
        this.sink.value = '';
        this.finishing = false;
        this.picked = null;
        this.composing = false;
        this.sink.placeholder = '';
        this.sink.classList.remove('mussel-sheet-editing', 'mussel-sheet-invalid');
        this.sink.removeAttribute('title');
        this.tip.hidden = true;
        this.setState(READY);
        this.updateSink();
        this.place();
    }

    showEditor() {
        const rule = this.currentRule();
        this.sink.placeholder = rule.mask ? maskDisplay(rule.mask) : '';
        this.applyFont(rule.font);
        this.sink.classList.add('mussel-sheet-editing');
        this.fit();
    }

    // null clears it: the ready sink is transparent, and a leftover inline color would make it visible
    applyFont(font) {
        const style = this.sink.style;
        style.fontWeight = font?.bold ? '600' : '';
        style.fontStyle = font?.italic ? 'italic' : '';
        style.textDecorationLine = [font?.underline ? 'underline' : '', font?.strikethrough ? 'line-through' : ''].filter(Boolean).join(' ');
        style.fontSize = font?.size ? `${font.size}px` : '';
        style.color = font?.color ?? '';
    }

    fit() {
        this.sink.style.width = `${this.cellWidth}px`;
        this.sink.style.height = `${this.cellHeight}px`;
        if (!this.sink.classList.contains('mussel-sheet-editing')) {
            return;
        }

        if (this.sink.classList.contains('mussel-sheet-ml')) {
            const lines = this.sink.scrollHeight;
            if (lines > this.cellHeight) {
                this.sink.style.height = `${lines}px`;
            }
            this.placeCaps();
            return;
        }

        if (this.sink.scrollWidth > this.cellWidth) {
            this.sink.style.width = `${this.sink.scrollWidth + 2}px`;
        }
        this.placeCaps();
    }

    showError(message) {
        this.closePopup();
        this.sink.classList.add('mussel-sheet-invalid');
        this.sink.title = message;
        this.tip.textContent = message;
        this.tip.hidden = false;
        this.placeTip();
        this.syncNote();
        this.placeCaps();
    }

    placeTip() {
        const rect = this.map.cellRect(this.row, this.col);
        this.tip.style.left = `${this.messageLeft(this.tip, rect)}px`;
        this.tip.style.top = `${rect.y + rect.h + 2}px`;
    }

    messageLeft(message, rect) {
        if (this.opts.autosize) {
            return rect.x;
        }

        const frozen = this.col < this.frozenCols;
        const left = frozen ? 0 : this.viewport.scrollLeft;
        const first = left + this.map.rowHeaderWidth + (frozen ? 0 : this.frozenWidth);
        return Math.min(rect.x, Math.max(first, left + this.viewport.clientWidth - message.offsetWidth));
    }

    hideTip() {
        if (!this.tip.hidden) {
            this.tip.hidden = true;
            this.syncNote();
        }
    }

    syncNote() {
        const text = this.map.isEmpty ? null : this.currentRule().note;
        const show = !!text && this.tip.hidden && !this.popupKind && !this.menuOpen
            && this.state !== CUSTOM && document.activeElement === this.sink;
        if (show) {
            this.note.textContent = text;
            this.note.hidden = false;
            this.placeNote();
            this.sink.setAttribute('aria-describedby', this.note.id);
        } else if (!this.note.hidden) {
            this.note.hidden = true;
            this.sink.removeAttribute('aria-describedby');
        }
    }

    placeNote() {
        const rect = this.map.cellRect(this.row, this.col);
        const style = this.note.style;
        style.maxHeight = '';
        const height = this.note.offsetHeight;
        const below = rect.y + rect.h + 2;
        const frozen = this.row < this.frozenRows;
        const top = frozen ? 0 : this.viewport.scrollTop;
        const roomBelow = top + this.viewport.clientHeight - below;
        const roomAbove = rect.y - 2 - top - this.map.headerHeight - (frozen ? 0 : this.frozenHeight);
        const flip = !this.opts.autosize && roomBelow < height && roomAbove > Math.max(roomBelow, 0);
        style.left = `${this.messageLeft(this.note, rect)}px`;
        style.top = `${flip ? rect.y - 2 - Math.min(height, roomAbove) : below}px`;
        if (flip) {
            style.maxHeight = `${roomAbove}px`;
        }
    }

    // ---- Lists, suggestions and calendar ----

    openDrop() {
        const rule = this.currentRule();
        if (rule.disabled) {
            return;
        }

        if (this.canOpenCustom(rule)) {
            this.openCustom();
            return;
        }

        if (rule.kind !== 'list' && rule.kind !== 'date' && rule.kind !== 'autocomplete') {
            return;
        }

        const all = this.state === READY;
        const open = () => {
            if (rule.kind === 'list') {
                this.openList(true);
            } else if (rule.kind === 'date') {
                this.openCalendar(true);
            } else {
                this.updateSuggestions(true, all);
            }
        };

        if (this.state === READY) {
            this.startEdit(() => {
                if (this.isEditing()) {
                    open();
                }
            });
        } else if (this.isEditing()) {
            open();
        }
    }

    openList(all) {
        const items = this.currentRule().items ?? [];
        const text = this.sink.value;
        const shown = all ? items.slice() : filterItems(items, text);
        if (!shown.length) {
            this.closePopup();
            return;
        }

        const current = currentItem(shown, text, this.picked);
        this.popupKind = 'list';
        this.popupItems = shown;
        this.popupIndex = all ? current : Math.max(current, 0);
        this.popupMoved = false;
        this.renderList();
        this.showPopup();
        if (all && (current >= 0) && (this.picked === null) && shown.some((x, i) => (i > current) && (x.text === shown[current].text))) {
            this.highlightHeldItem(shown);
        }
    }

    async highlightHeldItem(items) {
        const text = this.sink.value;
        const held = await this.dotnet.invokeMethodAsync('GetItemAsync', this.row, this.col, this.version).catch(() => null);
        const index = held === null ? -1 : currentItem(items, text, held);
        if ((index >= 0) && (this.popupItems === items) && !this.popupMoved) {
            this.highlight(index);
        }
    }

    scheduleSuggest() {
        clearTimeout(this.suggestTimer);
        this.suggestTimer = setTimeout(() => this.updateSuggestions(false), SUGGEST_DELAY_MS);
    }

    async updateSuggestions(force, all = false) {
        clearTimeout(this.suggestTimer);
        const row = this.row;
        const col = this.col;
        const rule = this.map.rule(row, col);
        const text = this.typedText();
        const query = all ? '' : text;
        if (!this.isEditing() || rule.kind !== 'autocomplete') {
            return;
        }

        if (!force && !trimText(text)) {
            this.closePopup();
            return;
        }

        if (rule.suggest && (query.length > INLINE_TEXT_LIMIT)) {
            this.closePopup();
            return;
        }

        let items;
        if (rule.suggest) {
            const seq = ++this.suggestSeq;
            let result = null;
            try {
                result = await this.dotnet.invokeMethodAsync('GetSuggestionsAsync', row, col, query, this.version);
            } catch {
                result = null;
            }

            if (seq !== this.suggestSeq || this.disposed || row !== this.row || col !== this.col || !this.isEditing() || this.typedText() !== text) {
                return;
            }
            items = (result ?? []).map(x => ({ value: null, text: x }));
        } else {
            items = filterItems(rule.items ?? [], query);
        }

        if (!items.length) {
            this.closePopup();
            return;
        }

        this.popupKind = 'suggest';
        this.popupItems = items;
        this.popupIndex = all ? -1 : this.suggestIndex(rule, items, text);
        this.popupMoved = false;
        this.renderList();
        this.showPopup();
    }

    typedText() {
        return this.completion ? this.completion.typed : this.sink.value;
    }

    liveCompletion() {
        if (this.completion && !this.isIntact(this.completion)) {
            this.completion = null;
        }
        return this.completion;
    }

    isIntact(c) {
        const sink = this.sink;
        return (sink.value === c.shown) && (sink.selectionStart === c.head) && (sink.selectionEnd === c.shown.length);
    }

    caretAtEnd() {
        const sink = this.sink;
        return (sink.selectionStart === sink.selectionEnd) && (sink.selectionEnd === sink.value.length);
    }

    completesAt(rule, text) {
        return autoCompletes(this.opts, rule) && !this.composing && this.caretAtEnd()
            && !(rule.autoAdvance && reachesLimit(rule, prepareText(rule, text, this.map.reading)));
    }

    followSuggestInput(typed) {
        const before = this.completion;
        if (before && this.isIntact(before)) {
            return;
        }

        const text = this.foldCompletion();
        this.completable = typed;
        const rule = this.currentRule();
        if (typed && !rule.suggest && this.completesAt(rule, text)) {
            const items = filterItems(rule.items ?? [], text);
            const index = this.completeWith(items, text);
            if (this.popupKind === 'suggest') {
                this.highlight(index < 0 ? -1 : this.popupItems.indexOf(items[index]));
            }
            return;
        }

        this.showTyped(text);
        if (before && (this.popupKind === 'suggest')) {
            this.highlight(-1);
        }
    }

    foldCompletion() {
        const c = this.completion;
        const value = this.sink.value;
        this.completion = null;
        if (!c || (c.typed.length !== c.head)) {
            return value;
        }

        let same = 0;
        while ((same < c.head) && (value[same] === c.shown[same])) {
            same++;
        }
        return c.typed.slice(0, same) + value.slice(same);
    }

    suggestIndex(rule, items, text) {
        if (!autoCompletes(this.opts, rule)) {
            return -1;
        }

        const c = this.liveCompletion();
        if (c) {
            return items.findIndex(x => x.text === c.shown);
        }

        if (rule.suggest && this.completable && this.completesAt(rule, text)) {
            return this.completeWith(items, text);
        }
        return -1;
    }

    completeWith(items, text) {
        const found = completionOf(items, text);
        if (!found) {
            this.showTyped(text);
            return -1;
        }

        this.showCompletion(items[found.index].text, text, found.head);
        return found.index;
    }

    showCompletion(shown, typed, head) {
        this.sink.value = shown;
        this.sink.setSelectionRange(head, shown.length);
        this.completion = { typed, shown, head };
        this.fit();
    }

    showTyped(text) {
        const sink = this.sink;
        if (sink.value === text) {
            return;
        }

        const start = sink.selectionStart;
        const end = sink.selectionEnd;
        const same = text.length === sink.value.length;
        sink.value = text;
        if (same) {
            sink.setSelectionRange(start, end);
        }
        this.fit();
    }

    dropCompletion() {
        const c = this.liveCompletion();
        if (!c) {
            return false;
        }

        this.completion = null;
        this.completable = false;
        this.picked = null;
        this.showTyped(c.typed);
        if (this.popupKind === 'suggest') {
            this.highlight(-1);
        }
        return true;
    }

    moveHighlight(index) {
        this.highlight(index);
        this.popupMoved = true;
        if ((this.popupKind !== 'suggest') || !autoCompletes(this.opts, this.currentRule()) || this.composing) {
            return;
        }

        const c = this.liveCompletion();
        if (!c && !this.caretAtEnd()) {
            return;
        }

        const typed = c ? c.typed : this.sink.value;
        const item = this.popupItems[index];
        const found = item ? completionOf([item], typed) : null;
        this.completion = null;
        this.picked = found ? item.value : null;
        if (found) {
            this.showCompletion(item.text, typed, found.head);
        } else {
            this.showTyped(typed);
        }
    }

    renderList() {
        const list = createElement('div', 'mussel-sheet-list');
        list.setAttribute('role', 'listbox');
        this.popupItems.forEach((item, i) => {
            const element = createElement('div', i === this.popupIndex ? 'mussel-sheet-item mussel-sheet-focus' : 'mussel-sheet-item');
            element.setAttribute('role', 'option');
            element.textContent = item.text;
            element.dataset.i = String(i);
            list.append(element);
        });
        this.popup.replaceChildren(list);
    }

    highlight(index) {
        this.popupIndex = index;
        const items = this.popup.querySelectorAll('.mussel-sheet-item');
        items.forEach((element, i) => element.classList.toggle('mussel-sheet-focus', i === index));
        items[index]?.scrollIntoView({ block: 'nearest' });
    }

    openCalendar(nav) {
        const rule = this.currentRule();
        this.calSelected = parseDate(this.sink.value, this.map.reading);
        this.calendarNav = nav;
        this.calFocus = null;
        if (nav) {
            const start = this.calSelected ?? today();
            this.calFocus = inDateRange(start, rule) ? start : this.nearestInRange(start, rule);
        }

        const base = this.calFocus ?? this.calSelected ?? today();
        this.calMonth = { y: base.y, m: base.m };
        this.popupKind = 'calendar';
        this.renderCalendar();
        this.showPopup();
    }

    nearestInRange(date, rule) {
        if (rule.minimum && BOUND_DATE.test(rule.minimum) && dateKey(date) < rule.minimum) {
            return parseKey(rule.minimum);
        }

        return rule.maximum && BOUND_DATE.test(rule.maximum) ? parseKey(rule.maximum) : date;
    }

    followCalendar() {
        const date = parseDate(this.sink.value, this.map.reading);
        this.calSelected = date;
        if (date) {
            this.calMonth = { y: date.y, m: date.m };
            if (this.calendarNav) {
                this.calFocus = date;
            }
        }
        this.renderCalendar();
    }

    moveCalendarFocus(date) {
        this.calFocus = date;
        this.calMonth = { y: date.y, m: date.m };
        this.renderCalendar();
    }

    shiftMonth(step) {
        const next = addMonths({ ...this.calMonth, d: 1 }, step);
        this.calMonth = { y: next.y, m: next.m };
        if (this.calFocus) {
            this.calFocus = addMonths(this.calFocus, step);
        }
        this.renderCalendar();
    }

    renderCalendar() {
        const rule = this.currentRule();
        const { y, m } = this.calMonth;
        const calendar = createElement('div', 'mussel-sheet-cal');
        const head = createElement('div', 'mussel-sheet-cal-head');
        const title = createElement('span', 'mussel-sheet-cal-title');
        const info = this.map.calendar;
        const messages = this.map.messages;
        title.textContent = formatYearMonth(info.yearMonth, y, m, info);
        head.append(createButton('mussel-sheet-cal-prev', '‹', messages.calendarPrevious), title, createButton('mussel-sheet-cal-next', '›', messages.calendarNext));

        const grid = createElement('div', 'mussel-sheet-cal-grid');
        for (let i = 0; i < 7; i++) {
            const weekday = (info.firstDay + i) % 7;
            const element = createElement('span', weekday === 0 ? 'mussel-sheet-cal-wd mussel-sheet-sun' : weekday === 6 ? 'mussel-sheet-cal-wd mussel-sheet-sat' : 'mussel-sheet-cal-wd');
            element.textContent = info.dayNames[weekday];
            grid.append(element);
        }

        const todayKey = dateKey(today());
        const days = [];
        monthGrid(y, m, info.firstDay).forEach(date => {
            const day = createElement('span', 'mussel-sheet-cal-day');
            days.push(day);
            const key = dateKey(date);
            day.textContent = String(date.d);
            day.dataset.date = key;
            const classes = day.classList;
            classes.toggle('mussel-sheet-other', date.m !== m);
            classes.toggle('mussel-sheet-sun', dayOfWeek(date) === 0);
            classes.toggle('mussel-sheet-sat', dayOfWeek(date) === 6);
            classes.toggle('mussel-sheet-today', key === todayKey);
            classes.toggle('mussel-sheet-selected', this.calSelected !== null && sameDate(date, this.calSelected));
            classes.toggle('mussel-sheet-focus', this.calFocus !== null && sameDate(date, this.calFocus));
            classes.toggle('mussel-sheet-disabled', !inDateRange(date, rule));
            grid.append(day);
        });

        const foot = createElement('div', 'mussel-sheet-cal-foot');
        foot.append(createButton('mussel-sheet-cal-today', messages.calendarToday));
        calendar.append(head, grid, foot);
        this.popup.replaceChildren(calendar);
        this.markDays(`${y}-${m}`, days);
    }

    markDays(month, days) {
        if (!this.opts.dayMarks || (days.length === 0)) {
            return;
        }

        let marks = this.dayMarks.get(month);
        if (!marks) {
            marks = this.answered(this.dotnet.invokeMethodAsync('GetDayMarksAsync', days[0].dataset.date, days.length)).catch(() => null);
            this.dayMarks.set(month, marks);
        }

        marks.then(list => {
            if (!Array.isArray(list) || !days[0].isConnected) {
                return;
            }

            days.forEach((day, index) => {
                const mark = list[index];
                if (!mark) {
                    return;
                }

                if (mark.label) {
                    day.title = mark.label;
                }

                const classes = day.classList;
                if (classes.contains('mussel-sheet-other')) {
                    return;
                }

                classes.toggle('mussel-sheet-off', Boolean(mark.off));
                if (mark.color && !classes.contains('mussel-sheet-today') && !classes.contains('mussel-sheet-selected')) {
                    day.style.color = mark.color;
                }
            });
        });
    }

    pickItem(index) {
        const item = this.popupItems[index];
        if (item && this.isEditing()) {
            this.sink.value = item.text;
            this.picked = item.value;
            this.commit(null);
        }
    }

    pickDate(date) {
        if (this.isEditing() && inDateRange(date, this.currentRule())) {
            this.sink.value = formatDate(date, this.map.reading);
            this.commit(null);
        }
    }

    showPopup() {
        showFloating(this.popup);
        this.placePopup();
        this.syncNote();
    }

    closePopup() {
        clearTimeout(this.suggestTimer);
        this.suggestSeq++;
        if (!this.popupKind) {
            return;
        }

        this.popupKind = null;
        this.popupItems = [];
        this.popupIndex = -1;
        this.popupMoved = false;
        this.calendarNav = false;
        this.dayMarks.clear();
        hideFloating(this.popup);
        this.popup.replaceChildren();
        this.syncNote();
    }

    placePopup() {
        if (!this.popupKind) {
            return;
        }

        const cell = this.cellClientRect();
        const style = this.popup.style;
        style.minWidth = `${Math.round(cell.width)}px`;
        const box = this.popup.getBoundingClientRect();
        let top = cell.bottom + 1;
        if (top + box.height > window.innerHeight && cell.top - box.height - 1 >= 0) {
            top = cell.top - box.height - 1;
        }
        style.left = `${Math.round(clamp(cell.left, 0, Math.max(0, window.innerWidth - box.width)))}px`;
        style.top = `${Math.round(top)}px`;
    }

    placeCustom() {
        if (!this.custom || this.map.isEmpty) {
            return;
        }

        const cell = this.cellClientRect();
        const style = this.custom.style;
        style.minWidth = `${Math.round(cell.width)}px`;
        const box = this.custom.getBoundingClientRect();
        style.left = `${Math.round(clamp(cell.left, 0, Math.max(0, window.innerWidth - box.width)))}px`;
        style.top = `${Math.round(clamp(cell.top, 0, Math.max(0, window.innerHeight - box.height)))}px`;
    }

    placeFloatings() {
        this.placePopup();
        this.placeCustom();
        this.placeCaps();
    }

    // As in Excel, the frame of row 1 / column A also covers the header line, in a layer above the headers
    placeCaps() {
        this.capTop.hidden = true;
        this.capLeft.hidden = true;
        if (this.map.isEmpty || this.frame.hidden) {
            return;
        }

        const box = this.map.mergeAt(this.row, this.col) ?? { top: this.row, left: this.col };
        const showTop = this.map.rowTops[box.top] === 0 && this.frozenRows === 0 && this.map.headerHeight > 0;
        const showLeft = this.map.colLefts[box.left] === 0 && this.frozenCols === 0 && this.map.rowHeaderWidth > 0;
        if (!showTop && !showLeft) {
            return;
        }

        const ring = this.ringBox();
        const shift = this.stickyShift();
        const invalid = this.isEditing() && this.sink.classList.contains('mussel-sheet-invalid');
        if (showTop && shift.top < 0.5) {
            // A frozen-column cell uses the container that sticks both ways; others skip the part under the frozen area
            const fixed = this.pane === 'l';
            const hidden = shift.left + this.map.rowHeaderWidth + (fixed ? 0 : this.frozenWidth);
            const start = fixed || ring.x >= hidden - 1 ? ring.x : hidden;
            const end = ring.x + ring.w;
            if (end > start) {
                moveInto(fixed ? this.inputLayers.tl : this.inputLayers.t, this.capTop);
                this.showCap(this.capTop, start, this.map.headerHeight - 1, end - start, 1, invalid);
            }
        }

        if (showLeft && shift.left < 0.5) {
            moveInto(this.pane === 't' ? this.decorLayers.tl : this.decorLayers.l, this.capLeft);
            this.showCap(this.capLeft, this.map.rowHeaderWidth - 1, ring.y, 1, ring.h, invalid);
        }
    }

    showCap(cap, x, y, w, h, invalid) {
        const style = cap.style;
        style.left = `${x}px`;
        style.top = `${y}px`;
        style.width = `${w}px`;
        style.height = `${h}px`;
        cap.classList.toggle('mussel-sheet-invalid', invalid);
        cap.hidden = false;
    }

    ringBox() {
        if (this.isEditing()) {
            const sink = this.sink;
            return { x: sink.offsetLeft - 1, y: sink.offsetTop - 1, w: sink.offsetWidth + 2, h: sink.offsetHeight + 2 };
        }

        const frame = this.frame.style;
        return { x: parseFloat(frame.left), y: parseFloat(frame.top), w: parseFloat(frame.width), h: parseFloat(frame.height) };
    }

    stickyShift() {
        const content = this.content.getBoundingClientRect();
        return {
            top: this.top.getBoundingClientRect().top - content.top,
            left: this.inputLayers.l.getBoundingClientRect().left - content.left,
        };
    }

    cellClientRect() {
        const r = this.frame.getBoundingClientRect();
        return { left: r.left + 1, top: r.top + 1, right: r.right - 1, bottom: r.bottom - 1, width: r.width - 2, height: r.height - 2 };
    }

    onPopupMouseDown(e) {
        e.preventDefault();
        if (e.button !== 0) {
            return;
        }

        const item = e.target.closest('.mussel-sheet-item');
        if (item) {
            this.pickItem(Number(item.dataset.i));
            return;
        }

        const day = e.target.closest('.mussel-sheet-cal-day');
        if (day) {
            this.pickDate(parseKey(day.dataset.date));
        } else if (e.target.closest('.mussel-sheet-cal-prev')) {
            this.shiftMonth(-1);
        } else if (e.target.closest('.mussel-sheet-cal-next')) {
            this.shiftMonth(1);
        } else if (e.target.closest('.mussel-sheet-cal-today')) {
            this.pickDate(today());
        }
    }

    // ---- Custom editor ----

    canOpenCustom(rule) {
        return rule.kind === 'custom' && !rule.disabled && this.opts.customEditor;
    }

    async openCustom() {
        const rule = this.currentRule();
        if (this.state !== READY || !this.canOpenCustom(rule)) {
            return;
        }

        this.setState(CUSTOM);
        this.drop.hidden = true;
        let opened = false;
        try {
            opened = await this.answered(this.dotnet.invokeMethodAsync('OpenCustomEditorAsync', this.row, this.col, this.version));
        } catch {
            opened = false;
        }

        if (this.disposed) {
            return;
        }

        if (!opened && this.state === CUSTOM && !this.custom) {
            this.setState(READY);
            this.updateSink();
            this.place();
            this.leaveHidden();
        }
    }

    showCustom(element) {
        if (this.disposed || !element) {
            return;
        }

        this.detachCustom();
        this.setState(CUSTOM);
        this.custom = element;
        this.customHandlers = {
            focusout: e => this.onCustomFocusOut(e),
        };
        for (const [type, handler] of Object.entries(this.customHandlers)) {
            element.addEventListener(type, handler);
        }
        this.customKeys = e => {
            if (this.custom?.contains(e.target)) {
                this.onCustomKeyDown(e);
            }
        };
        window.addEventListener('keydown', this.customKeys);

        this.drop.hidden = true;
        showFloating(element);
        this.placeCustom();
        this.focusCustom(null);
    }

    focusCustom(previous) {
        const element = this.custom;
        if (!element) {
            return;
        }

        const target = previous && element.contains(previous) ? previous : element.querySelector('[autofocus]') ?? element.querySelector(FOCUSABLE) ?? element;
        target.focus({ preventScroll: true });
    }

    // Keys the template already handled and Enter on a button or link are left to the editor
    onCustomKeyDown(e) {
        if (e.isComposing || e.keyCode === 229 || e.defaultPrevented) {
            return;
        }

        const back = e.shiftKey;
        switch (e.key) {
            case 'Escape':
                e.preventDefault();
                this.cancelCustom();
                break;
            case 'Enter':
                if (e.altKey || e.ctrlKey || e.metaKey || e.target.closest?.('button, a, [role="button"], input[type="button"], input[type="submit"], input[type="reset"]')) {
                    return;
                }
                e.preventDefault();
                this.commitCustom(() => this.enterMove(back, !e.repeat));
                break;
            case 'Tab':
                e.preventDefault();
                this.commitCustom(this.leavesOnTab(back) ? () => this.focusOutside(back) : () => this.tabMove(back));
                break;
            default:
                break;
        }
    }

    onCustomFocusOut(e) {
        if (this.state === CUSTOM && e.relatedTarget && !this.root.contains(e.relatedTarget)) {
            this.commitCustom(null, true);
        }
    }

    async commitCustom(moveAction, forceOptimistic = false) {
        if (this.state !== CUSTOM || this.customBusy) {
            return;
        }

        // Blur the focused input first so its change event reaches C# before the commit
        const active = document.activeElement;
        const typed = this.custom && active !== this.custom && this.custom.contains(active) ? active : null;
        typed?.blur();

        this.customBusy = true;
        let result;
        try {
            result = await this.answered(this.dotnet.invokeMethodAsync('CommitCustomEditorAsync', forceOptimistic));
        } catch (e) {
            result = e instanceof NoAnswerError ? null : { closed: true, error: null };
        } finally {
            this.customBusy = false;
        }

        if (this.disposed) {
            return;
        }

        if (this.state !== CUSTOM) {
            this.replay();
            return;
        }

        if (!result) {
            this.queue = [];
            if (!this.isFocusOutside()) {
                this.focusCustom(typed);
            }
            return;
        }

        if (!result.closed) {
            this.queue = [];
            if (this.isFocusOutside()) {
                this.commitCustom(null, true);
                return;
            }

            this.custom?.classList.add('mussel-sheet-invalid');
            this.focusCustom(typed);
            return;
        }

        this.finishCustom();
        moveAction?.();
        this.replay();
    }

    cancelCustom() {
        if ((this.state !== CUSTOM) || this.customBusy) {
            return;
        }

        this.send('CancelCustomEditorAsync');
        this.finishCustom();
        this.leaveHidden();
    }

    finishCustom() {
        const element = this.custom;
        this.detachCustom();
        if (element) {
            element.classList.remove('mussel-sheet-invalid');
            hideFloating(element);
        }

        if (this.state === CUSTOM) {
            this.setState(READY);
        }
        this.updateSink();
        this.place();
        if (!this.isFocusOutside()) {
            this.focus();
        }
    }

    detachCustom() {
        if (this.custom && this.customHandlers) {
            for (const [type, handler] of Object.entries(this.customHandlers)) {
                this.custom.removeEventListener(type, handler);
            }
        }
        if (this.customKeys) {
            window.removeEventListener('keydown', this.customKeys);
        }
        this.custom = null;
        this.customHandlers = null;
        this.customKeys = null;
    }

    // ---- Context menu ----

    // Over the live editor, popups and the custom editor, the browser's own menu (text cut, paste) is kept
    onContextMenu(e) {
        if (this.menu.contains(e.target)) {
            e.preventDefault();
            return;
        }

        if (this.popup.contains(e.target) || this.custom?.contains(e.target) || this.map.isEmpty || this.state === CUSTOM) {
            return;
        }

        if (this.isEditing() && e.target === this.sink) {
            return;
        }

        const byKey = e.button !== 2;
        const head = byKey ? null : this.headerAt(e.target);
        const onActive = byKey || e.target === this.sink || e.target === this.drop;
        const cell = onActive ? { r: this.row, c: this.col } : this.cellOf(e.target);
        if (!head && !cell) {
            return;
        }

        e.preventDefault();
        if (byKey && this.menuOpen) {
            // The browser follows a keyboard-opened menu with a contextmenu event of its own; ignore it
            return;
        }

        if (!onActive && !this.drawnIsCurrent()) {
            return;
        }

        const open = () => {
            const kind = this.selectForMenu(head, cell);
            if (byKey) {
                this.openMenuAtCell(kind);
            } else {
                this.openMenu(kind, e.clientX, e.clientY);
            }
        };

        if (this.isEditing()) {
            this.commit(open);
        } else if (this.state === READY) {
            open();
        }
    }

    cellOf(target) {
        const cell = target.closest?.('.mussel-sheet-cell');
        return cell ? { r: Number(cell.closest('.mussel-sheet-row').dataset.r), c: Number(cell.dataset.c) } : null;
    }

    selectForMenu(head, cell) {
        const range = this.selectionRange();
        const size = { rows: this.map.rows, cols: this.map.cols };
        if (head?.kind === 'row' || head?.kind === 'column') {
            const inside = head.kind === 'row'
                ? range.left === 0 && range.right === size.cols - 1 && head.index >= range.top && head.index <= range.bottom
                : range.top === 0 && range.bottom === size.rows - 1 && head.index >= range.left && head.index <= range.right;
            if (!inside) {
                this.selectHeader(head, false);
            }
            return head.kind;
        }

        if (head?.kind === 'all') {
            this.selectAll();
            return 'cell';
        }

        if (cell.r < range.top || cell.r > range.bottom || cell.c < range.left || cell.c > range.right) {
            this.moveTo(cell.r, cell.c, { scroll: false });
        }
        return menuKind(this.selectionRange(), size);
    }

    openMenuAtCell(kind = menuKind(this.selectionRange(), { rows: this.map.rows, cols: this.map.cols })) {
        if (this.map.isEmpty) {
            return;
        }

        const cell = this.cellClientRect();
        this.openMenu(kind, cell.left, cell.bottom);
        this.highlightMenu(nextMenuIndex(this.menuItems, -1, 1));
    }

    openMenu(kind, x, y) {
        this.closePopup();
        this.tip.hidden = true;
        const range = this.selectionRange();
        this.menuItems = menuEntries(kind, range, this.map.sizeFor(range), this.opts, this.hasEditable(range), this.map.messages);
        this.menuIndex = -1;
        this.renderMenu();
        this.menuOpen = true;
        showFloating(this.menu);
        this.placeMenu(x, y);
        this.syncNote();
    }

    hasEditable(range) {
        for (let r = range.top; r <= range.bottom; r++) {
            for (let c = range.left; c <= range.right; c++) {
                if (!this.map.isDisabled(r, c)) {
                    return true;
                }
            }
        }
        return false;
    }

    renderMenu() {
        const elements = this.menuItems.map((entry, i) => {
            if (!entry) {
                const separator = createElement('div', 'mussel-sheet-menu-sep');
                separator.setAttribute('role', 'separator');
                return separator;
            }

            const item = createElement('div', 'mussel-sheet-menu-item');
            item.setAttribute('role', 'menuitem');
            item.dataset.i = String(i);
            item.dataset.action = entry.action;
            if (entry.name) {
                item.dataset.name = entry.name;
            }
            if (entry.disabled) {
                item.setAttribute('aria-disabled', 'true');
            }
            const label = createElement('span', 'mussel-sheet-menu-label');
            label.textContent = entry.label;
            item.append(label);
            if (entry.key) {
                const key = createElement('span', 'mussel-sheet-menu-key');
                key.textContent = entry.key;
                item.append(key);
            }
            return item;
        });
        this.menu.replaceChildren(...elements);
    }

    placeMenu(x, y) {
        const box = this.menu.getBoundingClientRect();
        const left = x + box.width > window.innerWidth ? x - box.width : x;
        const top = y + box.height > window.innerHeight ? y - box.height : y;
        this.menu.style.left = `${Math.round(clamp(left, 0, Math.max(0, window.innerWidth - box.width)))}px`;
        this.menu.style.top = `${Math.round(clamp(top, 0, Math.max(0, window.innerHeight - box.height)))}px`;
    }

    highlightMenu(index) {
        this.menuIndex = index;
        for (const item of this.menu.querySelectorAll('.mussel-sheet-menu-item')) {
            item.classList.toggle('mussel-sheet-focus', Number(item.dataset.i) === index);
        }
    }

    closeMenu() {
        if (!this.menuOpen) {
            return;
        }

        this.menuOpen = false;
        this.menuItems = [];
        this.menuIndex = -1;
        hideFloating(this.menu);
        this.menu.replaceChildren();
        this.syncNote();
    }

    menuKey(k) {
        switch (k.key) {
            case 'ArrowDown':
            case 'ArrowUp':
                this.highlightMenu(nextMenuIndex(this.menuItems, this.menuIndex, k.key === 'ArrowDown' ? 1 : -1));
                return true;
            case 'Home':
            case 'End':
                this.highlightMenu(nextMenuIndex(this.menuItems, -1, k.key === 'Home' ? 1 : -1));
                return true;
            case 'Enter':
            case ' ':
                if (this.menuIndex >= 0) {
                    this.runMenu(this.menuIndex);
                } else {
                    this.closeMenu();
                }
                return true;
            case 'Escape':
            case 'Tab':
                this.closeMenu();
                return true;
            case 'Shift':
            case 'Control':
            case 'Alt':
            case 'Meta':
            case 'ContextMenu':
                return true;
            case 'F10':
                return k.shift;
            default:
                this.closeMenu();
                return false;
        }
    }

    onMenuClick(e) {
        const item = e.target.closest('.mussel-sheet-menu-item');
        if (item) {
            this.runMenu(Number(item.dataset.i));
        }
    }

    onMenuMouseOver(e) {
        const item = e.target.closest('.mussel-sheet-menu-item');
        if (item && !item.hasAttribute('aria-disabled')) {
            this.highlightMenu(Number(item.dataset.i));
        }
    }

    onDocumentMouseDown(e) {
        if (this.menuOpen && !this.menu.contains(e.target)) {
            this.closeMenu();
        }
    }

    runMenu(index) {
        const entry = this.menuItems[index];
        if (!entry || entry.disabled || this.state !== READY) {
            return;
        }

        this.closeMenu();
        switch (entry.action) {
            case 'cut':
                this.menuCopy(true);
                break;
            case 'copy':
                this.menuCopy(false);
                break;
            case 'paste':
                this.menuPaste();
                break;
            case 'pasteRowsAbove':
                this.menuPaste('above');
                break;
            case 'pasteRowsBelow':
                this.menuPaste('below');
                break;
            case 'app': {
                const range = this.selectionRange();
                this.sendChange('OnMenuItemAsync', entry.name, range.top, range.left, range.bottom, range.right, this.row, this.col, this.version);
                break;
            }
            case 'hideRows':
            case 'unhideRows':
            case 'hideColumns':
            case 'unhideColumns':
                this.hideLines(entry.action);
                break;
            default:
                this.changeStructure(entry.action);
                break;
        }
    }

    // Without the async clipboard (such as http off localhost), execCommand raises the copy and cut events
    menuCopy(cut) {
        if (!navigator.clipboard?.write && !navigator.clipboard?.writeText) {
            document.execCommand(cut ? 'cut' : 'copy');
            return;
        }

        this.sink.dispatchEvent(new Event(CLIPBOARD_WRITE_EVENT, { bubbles: true }));
        if (cut) {
            this.clearCopy();
        }

        const range = this.selectionRange();
        const copied = this.fillSource();
        const action = cut ? this.cutAction() : null;
        let written;
        if (this.hasRange()) {
            const values = this.renderedValues(range);
            written = this.writeClipboard(values ? Promise.resolve({ text: toTsv(values), html: this.htmlOf(values, range) }) : (cut ? this.readRange(range) : this.rangeText(range)));
        } else {
            const cell = { top: this.row, left: this.col };
            written = this.writeClipboard((cut ? this.readText(this.row, this.col) : this.editText(this.row, this.col)).then(text => ({ text: copiedCell(text), html: this.htmlOf([[text]], cell) })));
        }

        if (cut) {
            this.cutWhenWritten(written, action);
        } else {
            this.outlineWhenWritten(written, copied);
        }
    }

    // Reading the clipboard needs permission; when it cannot be read, the user is told to press Ctrl+V
    async menuPaste(insert = null) {
        const generation = this.generation;
        let text = null;
        try {
            text = await navigator.clipboard.readText();
        } catch {
            text = null;
        }

        if (this.disposed || this.state !== READY || generation !== this.generation) {
            return;
        }

        if (text === null) {
            this.notice(insert ? this.map.messages.menuPasteRowsFailed : this.map.messages.menuPasteFailed);
            return;
        }

        this.pasteText(text, insert);
    }

    // C# applies the change and sends the map before returning the range; queued keys replay after it
    async changeStructure(action) {
        const range = this.selectionRange();
        const row = this.row;
        const col = this.col;
        this.clearCopy();
        this.setState(COMMITTING);
        this.updateSink();
        let result = null;
        try {
            result = await this.answered(this.dotnet.invokeMethodAsync('ChangeStructureAsync', action, range.top, range.left, range.bottom, range.right, row, col, this.version));
        } catch {
            result = null;
        }

        if (this.disposed) {
            return;
        }

        this.setState(READY);
        this.updateSink();
        if (result) {
            this.select({ r: result[0], c: result[1] }, { r: result[2], c: result[3] }, { r: result[4], c: result[5] });
        }
        this.replay();
    }

    async hideLines(name) {
        const { axis, hidden } = HIDE_COMMANDS[name];
        const rows = axis === 'row';
        const range = this.selectionRange();
        const size = this.map.sizeFor(range);
        const possible = hidden ? (rows ? size.keepsRows : size.keepsCols) : (rows ? size.hidesRows : size.hidesCols);
        if (!(rows ? this.opts.allowHideRows : this.opts.allowHideColumns) || !possible) {
            return;
        }

        const [first, last] = rows ? [range.top, range.bottom] : [range.left, range.right];
        this.clearCopy();
        this.setState(COMMITTING);
        this.updateSink();
        await this.answered(this.dotnet.invokeMethodAsync('HideAsync', axis, first, last, hidden, this.version)).catch(() => { });
        if (this.disposed) {
            return;
        }

        this.setState(READY);
        this.updateSink();
        this.replay();
    }

    // ---- Mouse ----

    onMouseDown(e) {
        if (this.popup.contains(e.target) || this.menu.contains(e.target) || this.custom?.contains(e.target)) {
            return;
        }

        // A right-click must not take focus from the sink; the menu is opened by the contextmenu event
        if (e.button === 2 && this.state !== CUSTOM && e.target !== this.viewport && e.target !== this.sink) {
            e.preventDefault();
            this.focus();
            return;
        }

        if (e.button !== 0 || e.target === this.viewport || e.target === this.sink) {
            // Scrollbars (target is the viewport) and the live editor (caret placement) are left to the browser
            return;
        }

        e.preventDefault();
        if (e.target === this.drop) {
            this.focus();
            this.onDropClick();
            return;
        }

        if (e.target === this.handle) {
            this.focus();
            if (this.state === READY) {
                this.startDrag('fill');
                this.drag.source = this.fillSource();
                this.drag.target = null;
            }
            return;
        }

        const cell = e.target.closest('.mussel-sheet-cell');
        if (this.state === CUSTOM) {
            if (cell) {
                const row = Number(cell.closest('.mussel-sheet-row').dataset.r);
                const col = Number(cell.dataset.c);
                this.commitCustom(this.drawnIsCurrent() ? () => this.moveTo(row, col) : null);
            }
            return;
        }

        this.focus();
        if (!this.drawnIsCurrent()) {
            return;
        }

        const edge = this.edgeAt(e);
        if (edge) {
            this.onEdgeDown(edge, e);
            return;
        }

        const head = this.headerAt(e.target);
        if (head) {
            this.onHeaderDown(head, e.shiftKey);
            return;
        }

        if (!cell) {
            return;
        }

        // Server can draw new rows a round trip before their map comes
        const row = Number(cell.closest('.mussel-sheet-row').dataset.r);
        const col = Number(cell.dataset.c);
        if ((row >= this.map.rows) || (col >= this.map.cols)) {
            return;
        }

        const rule = this.map.rule(row, col);
        const toggle = !e.shiftKey && rule.kind === 'check' && !rule.disabled && e.target.closest('.mussel-sheet-cb, .mussel-sheet-ct') !== null;
        if (this.isEditing()) {
            if (row !== this.row || col !== this.col) {
                const mark = this.markWait();
                this.commit(() => {
                    if (!toggle) {
                        this.moveTo(row, col);
                        return;
                    }

                    const target = this.cellAfterWait({ r: row, c: col }, mark);
                    this.moveTo(target.r, target.c);
                    if (!target.lost) {
                        this.sendChange('ToggleAsync', target.r, target.c, this.version);
                    }
                });
            }
            return;
        }

        if (this.state !== READY) {
            return;
        }

        if (e.shiftKey) {
            this.extendTo(row, col, { scroll: false });
            return;
        }

        this.moveTo(row, col);
        if (toggle) {
            this.sendChange('ToggleAsync', row, col, this.version);
            return;
        }
        this.startDrag('cells');
    }

    headerAt(target) {
        const column = target.closest('.mussel-sheet-colhead-cell');
        if (column) {
            return { kind: 'column', index: Number(column.dataset.c) };
        }

        const row = target.closest('.mussel-sheet-rowhead');
        if (row) {
            return { kind: 'row', index: Number(row.parentElement.dataset.r) };
        }

        return target.closest('.mussel-sheet-corner') ? { kind: 'all', index: 0 } : null;
    }

    onHeaderDown(head, shift) {
        if (this.isEditing()) {
            this.commit(() => this.selectHeader(head, shift));
            return;
        }

        if (this.state !== READY) {
            return;
        }

        this.selectHeader(head, shift);
        if ((head.kind !== 'all') && !this.map.isEmpty) {
            this.startDrag(head.kind === 'column' ? 'columns' : 'rows');
        }
    }

    edgeAt(e) {
        const axis = { column: 'col', row: 'row' }[this.headerAt(e.target)?.kind];
        if (!axis || !(axis === 'col' ? this.opts.allowResizeColumns : this.opts.allowResizeRows) || this.state === CUSTOM || !this.drawnIsCurrent()) {
            return null;
        }

        const at = this.pointAt(e.clientX, e.clientY);
        const index = axis === 'col' ? edgeIndex(this.map.colLefts, this.frozenCols, ...at.x) : edgeIndex(this.map.rowTops, this.frozenRows, ...at.y);
        return index < 0 ? null : { axis, index };
    }

    onMouseMove(e) {
        if (!this.drag) {
            this.markEdge(this.edgeAt(e));
        }
    }

    onMouseLeave() {
        if (!this.drag) {
            this.markEdge(null);
        }
    }

    markEdge(edge) {
        if (edge) {
            this.root.dataset.resize = edge.axis;
        } else {
            delete this.root.dataset.resize;
        }
    }

    onEdgeDown(edge, e) {
        const editing = this.isEditing();
        if (!editing && this.state !== READY) {
            return;
        }

        const { axis, index } = edge;
        const totals = axis === 'col' ? this.map.colLefts : this.map.rowTops;
        const start = totals[index + 1] - totals[index];
        this.startDrag('size');
        this.drag.from = axis === 'col' ? e.clientX : e.clientY;
        this.drag.line = { axis, index, start, size: start };
        this.sizes.push(this.drag.line);
        this.markEdge(edge);
        this.root.dataset.resizing = '';
        if (editing) {
            this.commit(null);
            if (this.isEditing()) {
                this.endDrag();
            }
        }
    }

    startDrag(mode) {
        this.endDrag();
        const move = e => this.onDragMove(e);
        const up = e => this.endDrag(e);
        const scroll = () => this.dragTo();
        window.addEventListener('mousemove', move);
        window.addEventListener('mouseup', up);
        window.addEventListener('scroll', scroll, true);
        this.drag = { mode, move, up, scroll, x: null, y: null, timer: setInterval(() => this.autoScroll(), AUTO_SCROLL_MS) };
    }

    onDragMove(e) {
        if (!this.drag) {
            return;
        }

        if (e.buttons === 0) {
            this.endDrag();
            return;
        }

        this.drag.x = e.clientX;
        this.drag.y = e.clientY;
        this.dragTo();
    }

    dragTo() {
        const { mode, x, y } = this.drag;
        if (x === null) {
            return;
        }

        if (mode === 'size') {
            this.dragSize();
            return;
        }

        let at = this.cellAt(x, y);
        if (mode === 'fill' || mode === 'cells') {
            at = { r: visibleLine(this.map.drawnTops, at.r), c: visibleLine(this.map.drawnLefts, at.c) };
        }

        if (mode === 'fill') {
            const target = fillTarget(this.drag.source, at, this.opts.fillDirection);
            if (!sameRange(target, this.drag.target)) {
                this.drag.target = target;
                this.placeFillRange(target);
            }
            return;
        }

        const extent = mode === 'columns'
            ? { r: this.map.rows - 1, c: at.c }
            : mode === 'rows' ? { r: at.r, c: this.map.cols - 1 } : at;
        if (extent.r !== this.extent.r || extent.c !== this.extent.c) {
            this.extent = extent;
            this.placeSelection();
            this.notifyActive();
        }
    }

    dragSize() {
        const { line, from, x, y } = this.drag;
        const moved = (line.axis === 'col' ? x : y) - from;
        if (line.size === line.start && Math.abs(moved) < SIZE_DRAG_START) {
            return;
        }

        const minimum = Math.min(line.axis === 'col' ? this.opts.minColumnWidth : this.opts.minRowHeight, line.start);
        const size = Math.max(minimum, Math.round(line.start + moved));
        if (size !== line.size) {
            line.size = size;
            this.place();
            this.checkViewport(false);
        }
    }

    endSize(line, e) {
        delete this.root.dataset.resizing;
        this.markEdge(e && this.viewport.contains(e.target) ? this.edgeAt(e) : null);
        if (!e || line.size === line.start) {
            this.dropSize(line);
            return;
        }

        const [first, last] = this.linesWith(line);
        this.sendChange('ResizeAsync', line.axis, first, last, line.index, line.size, this.version).then(() => this.dropSize(line));
    }

    linesWith({ axis, index }) {
        const { top, left, bottom, right } = this.selectionRange();
        const whole = axis === 'col' ? top === 0 && bottom === this.map.rows - 1 : left === 0 && right === this.map.cols - 1;
        const [first, last] = axis === 'col' ? [left, right] : [top, bottom];
        return whole && index >= first && index <= last ? [first, last] : [index, index];
    }

    dropSize(line) {
        if (this.disposed || !this.sizes.includes(line)) {
            return;
        }

        this.sizes = this.sizes.filter(x => x !== line);
        this.place();
        this.checkViewport(line.size !== line.start);
    }

    moveFill(shifts, replaced) {
        if (this.drag?.mode !== 'fill') {
            return;
        }

        this.drag.source = replaced ? null : shifts.reduce((range, shift) => range && shiftRange(range, shift), this.drag.source);
        if (this.drag.source) {
            this.dragTo();
        } else {
            this.endDrag();
        }
    }

    moveSizes(shifts, replaced) {
        const kept = [];
        for (const line of this.sizes) {
            const { r, c, lost } = shifts.filter(x => x.axis === line.axis).reduce(shiftCell, { r: line.index, c: line.index });
            line.index = line.axis === 'col' ? c : r;
            if (!lost && !replaced && !isEmptyLine(line.axis === 'col' ? this.map.drawnLefts : this.map.drawnTops, line.index)) {
                kept.push(line);
            }
        }

        this.sizes = kept;
        if (this.drag?.mode === 'size' && !kept.includes(this.drag.line)) {
            this.endDrag();
        }
    }

    applySizes() {
        this.map.resize(this.sizes);
        let css = '';
        if (this.sizes.length > 0) {
            const scope = [...this.root.classList].find(x => /^mussel-sheet-[0-9]+$/.test(x));
            const drawn = this.content.querySelectorAll('.mussel-sheet-colhead > .mussel-sheet-rest > .mussel-sheet-colhead-cell');
            css = sizeCss(scope, this.map, this.sizes, this.frozenCols, Number(drawn[0]?.dataset.c ?? 0), Number(drawn[drawn.length - 1]?.dataset.c ?? -1));
        }
        if (this.sizeStyle.textContent !== css) {
            this.sizeStyle.textContent = css;
        }
    }

    autoScroll() {
        if (!this.drag || this.drag.x === null || this.drag.mode === 'size' || this.opts.autosize) {
            return;
        }

        const box = this.viewport.getBoundingClientRect();
        const left = box.left + this.map.rowHeaderWidth + this.frozenWidth;
        const top = box.top + this.map.headerHeight + this.frozenHeight;
        const { x, y } = this.drag;
        const dx = x < left ? x - left : Math.max(0, x - box.right);
        const dy = y < top ? y - top : Math.max(0, y - box.bottom);
        if (dx === 0 && dy === 0) {
            return;
        }

        this.viewport.scrollBy(this.drag.mode === 'rows' ? 0 : clamp(dx, -40, 40), this.drag.mode === 'columns' ? 0 : clamp(dy, -40, 40));
        this.dragTo();
    }

    endDrag(e = null) {
        if (!this.drag) {
            return;
        }

        if (e && (this.drag.x !== null)) {
            this.drag.x = e.clientX;
            this.drag.y = e.clientY;
            this.dragTo();
        }

        const { mode, source, target, line } = this.drag;
        clearInterval(this.drag.timer);
        window.removeEventListener('mousemove', this.drag.move);
        window.removeEventListener('mouseup', this.drag.up);
        window.removeEventListener('scroll', this.drag.scroll, true);
        this.drag = null;
        if (mode === 'fill') {
            this.placeFillRange(null);
            if (e && target && this.state === READY) {
                this.runFill(source, target, e.ctrlKey || e.altKey);
            }
        } else if (mode === 'size') {
            this.endSize(line, e);
        }
    }

    pointAt(clientX, clientY) {
        const box = this.content.getBoundingClientRect();
        const top = this.top ? this.top.getBoundingClientRect().top : box.top;
        const left = this.inputLayers.l.getBoundingClientRect().left;
        const x = clientX - this.map.rowHeaderWidth;
        const y = clientY - this.map.headerHeight;
        return { x: [x - left, x - box.left], y: [y - top, y - box.top] };
    }

    cellAt(clientX, clientY) {
        const at = this.pointAt(clientX, clientY);
        return {
            r: frozenIndex(this.map.rowTops, this.frozenRows, ...at.y),
            c: frozenIndex(this.map.colLefts, this.frozenCols, ...at.x),
        };
    }

    onDropClick() {
        if (this.state === READY) {
            this.openDrop();
        } else if (this.isEditing()) {
            if (this.popupKind && (this.popupKind !== 'calendar' || this.calendarNav)) {
                this.closePopup();
            } else {
                this.openDrop();
            }
        }
    }

    onDoubleClick(e) {
        if (e.target === this.handle) {
            if (this.state === READY && this.opts.fillDirection !== 'horizontal') {
                const source = this.fillSource();
                const active = { r: this.row, c: this.col };
                this.clearCopy();
                this.runAndSelect(() => this.dotnet.invokeMethodAsync('AutoFillDownAsync', source.top, source.left, source.bottom, source.right, this.version), active);
            }
            return;
        }

        const edge = this.state === READY ? this.edgeAt(e) : null;
        if (edge) {
            this.sendChange('FitAsync', edge.axis, ...this.linesWith(edge), this.version);
            return;
        }

        const cell = e.target.closest?.('.mussel-sheet-cell');
        if (!cell || this.state !== READY) {
            return;
        }

        const row = Number(cell.closest('.mussel-sheet-row').dataset.r);
        const col = Number(cell.dataset.c);
        if (!this.drawnIsCurrent() || row !== this.row || col !== this.col) {
            return;
        }

        const rule = this.currentRule();
        if (this.canEdit(rule)) {
            this.startEdit();
        } else if (this.canOpenCustom(rule)) {
            this.openCustom();
        }
    }

    // ---- Row and column virtualization ----

    onScroll() {
        this.checkViewport(false);
        this.placeFloatings();
    }

    checkViewport(force) {
        const v = this.shownArea();
        const c = this.covered;
        if (force || v.top < c.top || v.bottom > c.bottom || v.left < c.left || v.right > c.right) {
            this.notifyViewport();
        }
    }

    shownArea() {
        const v = this.viewport;
        const down = this.map.rowTops[this.map.rows] - this.map.drawnTops[this.map.rows];
        const across = this.map.colLefts[this.map.cols] - this.map.drawnLefts[this.map.cols];
        return {
            top: v.scrollTop - Math.max(down, 0),
            bottom: v.scrollTop + v.clientHeight - Math.min(down, 0),
            left: v.scrollLeft - Math.max(across, 0),
            right: v.scrollLeft + v.clientWidth - Math.min(across, 0),
        };
    }

    // Only one call in flight; if the position changed meanwhile, the latest one is sent after it finishes
    async notifyViewport() {
        if (this.disposed) {
            return;
        }

        if (this.viewBusy) {
            this.viewPending = true;
            return;
        }

        this.viewBusy = true;
        try {
            do {
                this.viewPending = false;
                const { top, bottom, left, right } = this.shownArea();
                try {
                    await this.answered(this.dotnet.invokeMethodAsync('OnViewportChanged', Math.round(top), Math.round(bottom - top), Math.round(left), Math.round(right - left)));
                } catch {
                }
            } while (this.viewPending && !this.disposed);
        } finally {
            this.viewBusy = false;
        }
    }

    // ---- Helpers ----

    setState(state) {
        if ((state === COMMITTING) && (this.state !== COMMITTING)) {
            this.waitShifts = [];
        }
        if ((state === INPUT) || (state === EDIT) || (state === CUSTOM)) {
            this.clearCopy();
        }
        if ((state !== INPUT) && (state !== EDIT)) {
            this.completion = null;
            this.completable = false;
        }
        this.state = state;
        this.layer.dataset.mode = state;
        this.syncNote();
        this.placeHandle();
    }

    isEditing() {
        return this.state === INPUT || this.state === EDIT;
    }

    markWait() {
        this.waitShifts = [];
        this.waitRead = false;
        return this.generation;
    }

    movedWhileRead() {
        return this.waitRead && (this.waitShifts.length > 0);
    }

    answered(promise) {
        let timer = 0;
        const limit = new Promise((_, reject) => {
            timer = setTimeout(() => reject(new NoAnswerError('No answer')), this.answerLimit);
        });
        return Promise.race([promise, limit]).finally(() => clearTimeout(timer));
    }

    cellAfterWait(cell, mark) {
        return mark === this.generation ? this.waitShifts.reduce(shiftCell, cell) : { ...cell, lost: true };
    }

    rangeAfterWait(range, mark) {
        return mark === this.generation ? this.waitShifts.reduce((part, shift) => part && shiftRange(part, shift), range) : null;
    }

    isFocusOutside() {
        const active = document.activeElement;
        return Boolean(active) && (active !== document.body) && !this.root.contains(active);
    }

    currentRule() {
        return this.map.rule(this.row, this.col);
    }

    canEdit(rule) {
        return !rule.disabled && rule.kind !== 'check' && rule.kind !== 'custom';
    }

    drawnIsCurrent() {
        return Number(this.content.dataset.version) === this.version;
    }

    cellElement(row, col) {
        return this.root.querySelector(`.mussel-sheet-row[data-r="${row}"] .mussel-sheet-cell[data-c="${col}"]`);
    }

    // Fire and forget: failures such as a dropped connection are ignored
    send(method, ...args) {
        this.dotnet.invokeMethodAsync(method, ...args).catch(() => { });
    }

    sendChange(method, ...args) {
        if (method !== 'PasteAsync') {
            this.clearCopy();
        }
        this.changing++;
        return this.answered(this.dotnet.invokeMethodAsync(method, ...args)).catch(() => { }).finally(() => {
            this.changing--;
        });
    }
}
