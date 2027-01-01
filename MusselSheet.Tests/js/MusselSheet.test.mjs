import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
    shiftCell,
    shiftRange,
    compileReading,
    normalizeText,
    prepareText,
    checkInput,
    formatMask,
    maskDisplay,
    isAllowed,
    filterItems,
    completionOf,
    autoCompletes,
    pageTarget,
    parseDate,
    matchDate,
    matchTime,
    parseNumber,
    formatDate,
    formatTime,
    addDays,
    addMonths,
    monthGrid,
    formatYearMonth,
    findNext,
    firstInputCell,
    countBytes,
    countDigits,
    reachesLimit,
    clipboardCell,
    copiedCell,
    normalizeLines,
    parseClipboard,
    toTsv,
    toHtml,
    rangeOf,
    nextInRange,
    nextInGroup,
    firstInGroup,
    nextAcrossGroups,
    enterTarget,
    tabTarget,
    indexAt,
    menuKind,
    menuEntries,
    comboOf,
    nextMenuIndex,
    paneOf,
    selectionPieces,
    fillTarget,
    frozenIndex,
    edgeIndex,
    resizedTotals,
    sizeCss,
    SheetMap,
    lineStartOf,
    deleteSize,
    currentItem,
    shiftSelection,
    lineCaret,
} from '../../MusselSheet/wwwroot/MusselSheet.js';

// What C# produces for each language: AddedLanguageTests checks that this file is up to date
const LANGUAGES = JSON.parse(readFileSync(new URL('./languages.json', import.meta.url), 'utf8'));

const SETS = LANGUAGES.sets;
const JA = compileReading(LANGUAGES['ja-JP']);
const TW = compileReading(LANGUAGES['zh-TW']);
const TH = compileReading(LANGUAGES['th-TH']);
const KO = compileReading(LANGUAGES['ko-KR']);
const AR = compileReading(LANGUAGES['ar-SA']);
const EN = compileReading(LANGUAGES['en-US']);
const FR = compileReading(LANGUAGES['fr-FR']);
const RU = compileReading(LANGUAGES['ru-RU']);
const US = compileReading({ order: 'mdy', editDate: 'M/d/yyyy' });
const DE = compileReading({ decimal: ',', group: '.', order: 'dmy', editDate: 'dd.MM.yyyy' });

const messages = {
    required: '入力してください',
    number: '数値を入力してください',
    date: '日付を yyyy/MM/dd の形で入力してください',
    time: '時刻を HH:mm の形で入力してください',
    check: 'true か false を入力してください',
    list: '一覧の中から選んでください',
    between: '{0} から {1} の範囲で入力してください',
    atLeast: '{0} 以上で入力してください',
    atMost: '{0} 以下で入力してください',
    maxLength: '{0} 文字以内で入力してください',
    maxByteLength: '{0} バイト以内で入力してください(全角は2バイト)',
    maxDigits: '{0} 桁以内で入力してください',
    pattern: '入力の形式が正しくありません',
    mask: '{0} の形で入力してください',
};

function rule(kind, extra = {}) {
    return {
        kind,
        disabled: false,
        policy: 'stay',
        required: false,
        minimum: null,
        maximum: null,
        minimumText: null,
        maximumText: null,
        maxLength: null,
        maxByteLength: null,
        pattern: null,
        items: null,
        message: null,
        ime: null,
        mask: null,
        restriction: null,
        restrictionMessage: null,
        suggest: false,
        ...extra,
    };
}

function items(...pairs) {
    return pairs.map(([value, text]) => ({ value, text: text ?? value }));
}

function error(r, text, reading) {
    return checkInput(r, text, messages, reading).error;
}

test('numbers, dates and times turn full-width characters half-width and trim surrounding spaces', () => {
    assert.equal(normalizeText('１，２３４', 'number'), '1,234');
    assert.equal(normalizeText('－５', 'number'), '-5');
    assert.equal(normalizeText('−５', 'number'), '-5');
    assert.equal(normalizeText('ー５', 'number'), 'ー5');
    assert.equal(normalizeText('ー５', 'number', JA), '-5');
    assert.equal(normalizeText('‐５', 'number', JA), '-5');
    assert.equal(normalizeText('―５', 'number', JA), '-5');
    assert.equal(normalizeText('　２０２６／１１／０１ ', 'date'), '2026/11/01');
    assert.equal(normalizeText('２０２６・１２・２４', 'date', JA), '2026/12/24');
    assert.equal(normalizeText('２０２６・１２・２４', 'date'), '2026・12・24');
    assert.equal(normalizeText('1・5', 'number'), '1・5');
    assert.equal(normalizeText('９：０５', 'time'), '9:05');
    assert.equal(normalizeText('　あ　', 'text'), '　あ　');
    assert.equal(normalizeText('  営業部 ', 'list'), '営業部');
});

test('numbers allow group separators and reject text without digits', () => {
    const number = rule('number');
    assert.equal(error(number, '1,234'), null);
    assert.equal(error(number, '１２３４'), null);
    assert.equal(error(number, '-1.5'), null);
    assert.equal(error(number, '.5'), null);
    assert.equal(error(number, 'abc'), messages.number);
    assert.equal(error(number, '5.'), messages.number);
    assert.equal(error(number, '-'), messages.number);
    assert.equal(checkInput(number, '１，２３４', messages).text, '1,234');
});

test('a required cell makes empty input an error', () => {
    assert.equal(error(rule('text', { required: true }), ''), messages.required);
    assert.equal(error(rule('number', { required: true }), '　'), messages.required);
    assert.equal(error(rule('text'), ''), null);
});

test('minimum and maximum are shown with their message text', () => {
    const range = rule('number', { minimum: '0', maximum: '100', minimumText: '0', maximumText: '100' });
    assert.equal(error(range, '100'), null);
    assert.equal(error(range, '101'), '0 から 100 の範囲で入力してください');
    assert.equal(error(rule('number', { minimum: '10', minimumText: '10' }), '9'), '10 以上で入力してください');
    assert.equal(error(rule('number', { maximum: '1000', maximumText: '1,000' }), '1,001'), '1,000 以下で入力してください');
});

test('dates accept only existing days and are compared with the range', () => {
    const date = rule('date', { minimum: '2026-01-01', minimumText: '2026/01/01' });
    assert.equal(error(date, '2026/1/5'), null);
    assert.equal(error(date, '2026-02-28'), null);
    assert.equal(error(date, '2026/02/30'), messages.date);
    assert.equal(error(date, '26/1/5'), null);
    assert.equal(error(date, '1/2/3'), messages.date);
    assert.equal(error(date, '2025/12/31'), '2026/01/01 以上で入力してください');
    assert.equal(error(rule('date'), '2024/02/29'), null);
    assert.equal(error(rule('date'), '2100/02/29'), messages.date);
});

test('times accept H:mm and H:mm:ss', () => {
    const time = rule('time', { maximum: '18:00:00', maximumText: '18:00' });
    assert.equal(error(time, '9:05'), null);
    assert.equal(error(time, '09:05:30'), null);
    assert.equal(error(time, '24:00'), messages.time);
    assert.equal(error(time, '18:01'), '18:00 以下で入力してください');
});

test('checks take true or false, and lists with items take only those items', () => {
    assert.equal(error(rule('check'), 'TRUE'), null);
    assert.equal(error(rule('check'), 'yes'), messages.check);
    const list = rule('list', { items: items(['S', '営業部'], ['G', '総務部']) });
    assert.equal(error(list, '営業部'), null);
    assert.equal(error(list, 's'), null);
    assert.equal(error(list, '開発部'), messages.list);
    assert.equal(error(rule('list'), '何でも'), null);
    assert.equal(error(rule('autocomplete', { items: items(['東京']) }), '大阪'), null);
});

test('autocomplete enters the value of a matching item, and character restrictions apply only to free text', () => {
    const city = rule('autocomplete', { items: items(['13', '東京']), restriction: SETS.fullwidth, restrictionMessage: '全角で' });
    assert.equal(error(city, '東京'), null);
    assert.equal(error(city, '13'), null);
    assert.equal(error(city, '名古屋'), null);
    assert.equal(error(city, 'abc'), '全角で');
});

test('character restrictions allow only the characters of their set', () => {
    assert.equal(isAllowed('ヤマダ　タロウ・ー', SETS.katakana), true);
    assert.equal(isAllowed('ヤマダ太郎', SETS.katakana), false);
    assert.equal(isAllowed('やまだ ー', SETS.hiragana), true);
    assert.equal(isAllowed('ﾔﾏﾀﾞ', SETS.halfwidthKatakana), true);
    assert.equal(isAllowed('ＡＢＣあ', SETS.fullwidth), true);
    assert.equal(isAllowed('ABCあ', SETS.fullwidth), false);
    assert.equal(isAllowed('ABC ﾔ', SETS.halfwidth), true);
    assert.equal(isAllowed('A1b2', SETS.alphanumeric), true);
    assert.equal(isAllowed('A1-2', SETS.alphanumeric), false);
    assert.equal(isAllowed('0123', SETS.digits), true);
    assert.equal(isAllowed('12a', SETS.digits), false);
    assert.equal(isAllowed('何でも', null), true);
});

test('character restrictions apply only to kinds entered as text', () => {
    const kana = rule('text', { restriction: SETS.katakana, restrictionMessage: 'カタカナで' });
    assert.equal(error(kana, 'ヤマダ タロウ', JA), null);
    assert.equal(checkInput(kana, 'やまだ ﾀﾛｳ', messages, JA).text, 'やまだ ﾀﾛｳ');
    assert.equal(error(kana, 'やまだ', JA), 'カタカナで');
    assert.equal(error(kana, '山田', JA), 'カタカナで');
    assert.equal(error(rule('text', { restriction: SETS.digits, restrictionMessage: '数字で' }), '12a', JA), '数字で');
    assert.equal(error(rule('number', { restriction: SETS.katakana, restrictionMessage: 'カタカナで' }), '12', JA), null);
});

test('masks let separators be left out or typed differently, and shape the text before the commit', () => {
    assert.equal(formatMask('1234567', '999-9999'), '123-4567');
    assert.equal(formatMask('123-4567', '999-9999'), '123-4567');
    assert.equal(formatMask('123 4567', '999-9999'), '123-4567');
    assert.equal(formatMask('12-34567', '999-9999'), null);
    assert.equal(formatMask('123456', '999-9999'), null);
    assert.equal(formatMask('12345678', '999-9999'), null);
    assert.equal(formatMask('AB12', 'AA-99'), 'AB-12');
    assert.equal(formatMask('A112', 'X-X99'), 'A-112');
    assert.equal(formatMask('12', '\\9-99'), '9-12');
    assert.equal(maskDisplay('\\9-99'), '9-99');
    const zip = rule('mask', { mask: '999-9999' });
    assert.equal(prepareText(zip, '１２３４５６７'), '123-4567');
    assert.equal(error(zip, '１２３ー４５６７', JA), null);
    assert.equal(error(zip, '１２３－４５６７'), null);
    assert.equal(error(zip, '12345'), '999-9999 の形で入力してください');
    assert.equal(error(zip, ''), null);
});

test('suggestions put prefix matches first and other matches after them', () => {
    const list = items(['G', '総務部'], ['S', '営業部'], ['D', '開発部'], ['E', '営業推進部']);
    assert.deepEqual(filterItems(list, '営業').map(x => x.text), ['営業部', '営業推進部']);
    assert.deepEqual(filterItems(list, '部').map(x => x.text), ['総務部', '営業部', '開発部', '営業推進部']);
    assert.deepEqual(filterItems(list, 'd').map(x => x.text), ['開発部']);
    assert.deepEqual(filterItems(list, '推進').map(x => x.text), ['営業推進部']);
    assert.equal(filterItems(list, '  ').length, 4);
    const cities = items(['tokyo', 'Tokyo'], ['ＯＳＡＫＡ', 'ＯＳＡＫＡ']);
    assert.deepEqual(filterItems(cities, 'ｔｏｋ').map(x => x.value), ['tokyo']);
    assert.deepEqual(filterItems(cities, 'osa').map(x => x.value), ['ＯＳＡＫＡ']);
});

test('auto complete takes the first candidate whose display text starts with the typed text, in any case and width', () => {
    const list = items(['B', 'Banana'], ['apx', 'Other'], ['A', 'apple'], ['P', 'Apricot']);
    assert.deepEqual(completionOf(list, 'ap'), { index: 2, head: 2 });
    assert.deepEqual(completionOf(list, 'ＡＰＲ'), { index: 3, head: 3 });
    assert.deepEqual(completionOf(items(['T', 'Tokyo']), 'tokyo'), { index: 0, head: 5 });
    assert.equal(completionOf(list, 'pl'), null);
    assert.equal(completionOf(list, ''), null);
    assert.equal(completionOf(list, ' ap'), null);
    assert.deepEqual(completionOf(items(['x', `${String.fromCharCode(0x200e)}apple`]), 'ap'), { index: 0, head: 3 });
});

test('auto complete works only in auto complete cells and stops when AutoCompleteEnabled is false', () => {
    assert.equal(autoCompletes({ autoComplete: true }, { kind: 'autocomplete' }), true);
    assert.equal(autoCompletes({ autoComplete: false }, { kind: 'autocomplete' }), false);
    assert.equal(autoCompletes({ autoComplete: true }, { kind: 'list' }), false);
    assert.equal(autoCompletes({ autoComplete: true }, { kind: 'text' }), false);
});

test('PageUp and PageDown count by row heights', () => {
    const tops = [0, 24, 48, 248, 272, 296, 320];
    assert.equal(pageTarget(tops, 0, 1, 100), 2);
    assert.equal(pageTarget(tops, 2, 1, 100), 3);
    assert.equal(pageTarget(tops, 5, -1, 100), 2);
    assert.equal(pageTarget(tops, 4, 1, 1000), 5);
    assert.equal(pageTarget(tops, 0, -1, 100), 0);
});

test('calendar dates are parsed, formatted and stepped', () => {
    assert.deepEqual(parseDate('２０２６／１１／５'), { y: 2026, m: 11, d: 5 });
    assert.deepEqual(parseDate('２０２６・１２・２４', JA), { y: 2026, m: 12, d: 24 });
    assert.equal(parseDate('2026/02/30'), null);
    assert.equal(formatDate({ y: 2026, m: 3, d: 1 }), '2026/03/01');
    assert.deepEqual(addDays({ y: 2026, m: 3, d: 1 }, -1), { y: 2026, m: 2, d: 28 });
    assert.deepEqual(addDays({ y: 2024, m: 2, d: 28 }, 1), { y: 2024, m: 2, d: 29 });
    assert.deepEqual(addDays({ y: 2026, m: 12, d: 31 }, 1), { y: 2027, m: 1, d: 1 });
    assert.deepEqual(addMonths({ y: 2026, m: 1, d: 31 }, 1), { y: 2026, m: 2, d: 28 });
    assert.deepEqual(addMonths({ y: 2026, m: 1, d: 15 }, -1), { y: 2025, m: 12, d: 15 });
    const grid = monthGrid(2026, 11);
    assert.equal(grid.length, 42);
    assert.deepEqual(grid[0], { y: 2026, m: 11, d: 1 });
    assert.deepEqual(grid[41], { y: 2026, m: 12, d: 12 });
    assert.deepEqual(monthGrid(2026, 10)[0], { y: 2026, m: 9, d: 27 });
});

test('lengths count a surrogate pair as one character, and byte lengths count full-width characters as two', () => {
    assert.equal(error(rule('text', { maxLength: 3 }), '𠮷野家'), null);
    assert.equal(error(rule('text', { maxLength: 2 }), '𠮷野家'), '2 文字以内で入力してください');
    assert.equal(countBytes('ｱｲｳ'), 3);
    assert.equal(countBytes('あい'), 4);
    assert.equal(countBytes('A1あ'), 4);
    assert.equal(error(rule('text', { maxByteLength: 4 }), 'あいう'), '4 バイト以内で入力してください(全角は2バイト)');
});

test('patterns must match the whole text, and an unusable pattern checks nothing', () => {
    const zip = rule('text', { pattern: '[0-9]{3}-[0-9]{4}' });
    assert.equal(error(zip, '123-4567'), null);
    assert.equal(error(zip, 'x123-4567'), messages.pattern);
    assert.equal(error(rule('text', { pattern: '(' }), 'abc'), null);
});

test('the error message of the cell settings is used when there is one', () => {
    const custom = rule('number', { message: '0〜100 で入力してください', minimum: '0', maximum: '100', minimumText: '0', maximumText: '100' });
    assert.equal(error(custom, 'abc'), '0〜100 で入力してください');
    assert.equal(error(custom, '200'), '0〜100 で入力してください');
});

const sample = {
    rows: 4,
    cols: 4,
    isDisabled: (r, c) => c === 0 || c === 3 || r === 2,
};

function walk(start, dir, skip, wrap) {
    const cells = [];
    let current = start;
    for (;;) {
        current = findNext(sample, current.r, current.c, dir, skip, wrap);
        if (!current) {
            return cells;
        }
        cells.push(`${current.r},${current.c}`);
    }
}

test('moving right past the end of a row goes on in Z order, skipping disabled cells and subtotal rows', () => {
    assert.deepEqual(walk({ r: 0, c: 1 }, 'right', true, true), ['0,2', '1,1', '1,2', '3,1', '3,2']);
    assert.deepEqual(walk({ r: 3, c: 2 }, 'left', true, true), ['3,1', '1,2', '1,1', '0,2', '0,1']);
});

test('moving down goes to the next input cell in the column and stops at its end', () => {
    assert.deepEqual(walk({ r: 0, c: 1 }, 'down', true, false), ['1,1', '3,1']);
});

test('without skipping, moves stop on disabled cells and at the edge of the table', () => {
    assert.deepEqual(findNext(sample, 1, 1, 'down', false, false), { r: 2, c: 1 });
    assert.equal(findNext(sample, 0, 3, 'right', false, false), null);
    assert.equal(findNext(sample, 0, 0, 'up', false, false), null);
});

test('the first input cell is the first enabled cell, or the top left when none is enabled', () => {
    assert.deepEqual(firstInputCell(sample), { r: 0, c: 1 });
    assert.deepEqual(firstInputCell({ rows: 2, cols: 2, isDisabled: () => true }), { r: 0, c: 0 });
});

function hiddenSheet({ rows = 6, cols = 5, hiddenRows = [], hiddenCols = [], merges = [], rules = [rule('text')], pattern = null } = {}) {
    return new SheetMap({
        rows,
        columns: cols,
        headerHeight: 24,
        rowHeaderWidth: 40,
        columnWidths: Array.from({ length: cols }, (_, c) => hiddenCols.includes(c) ? 0 : 100),
        defaultRowHeight: 24,
        customRowHeights: hiddenRows.flatMap(r => [r, 0]),
        hiddenRows: hiddenRows.flatMap(r => [r, r]),
        hiddenColumns: hiddenCols.flatMap(c => [c, c]),
        rules,
        patterns: [pattern ?? new Array(cols).fill(0)],
        rowPatterns: new Array(rows).fill(0),
        messages,
        merges,
    });
}

function walkMap(map, start, dir, wrap) {
    const cells = [];
    for (let at = findNext(map, start.r, start.c, dir, false, wrap); at; at = findNext(map, at.r, at.c, dir, false, wrap)) {
        cells.push(`${at.r},${at.c}`);
    }
    return cells;
}

test('moves pass over hidden rows and columns', () => {
    const map = hiddenSheet({ rows: 4, cols: 4, hiddenRows: [1, 3], hiddenCols: [0, 2] });
    assert.deepEqual(walkMap(map, { r: 0, c: 1 }, 'down', false), ['2,1']);
    assert.deepEqual(walkMap(map, { r: 2, c: 1 }, 'up', false), ['0,1']);
    assert.deepEqual(walkMap(map, { r: 0, c: 1 }, 'right', false), ['0,3']);
    assert.deepEqual(walkMap(map, { r: 0, c: 1 }, 'right', true), ['0,3', '2,1', '2,3']);
    assert.deepEqual(walkMap(map, { r: 2, c: 3 }, 'left', true), ['2,1', '0,3', '0,1']);
    assert.deepEqual(firstInputCell(map), { r: 0, c: 1 });

    const readOnly = hiddenSheet({ hiddenRows: [0], hiddenCols: [0, 1], rules: [rule('text', { disabled: true })] });
    assert.deepEqual(firstInputCell(readOnly), { r: 1, c: 2 });
});

test('a move from a row or column hidden meanwhile goes on along the nearest visible one', () => {
    const map = hiddenSheet({ rows: 5, cols: 4, hiddenRows: [1, 4], hiddenCols: [2] });
    assert.deepEqual(findNext(map, 1, 0, 'down', false, false), { r: 2, c: 0 });
    assert.deepEqual(findNext(map, 1, 0, 'right', false, true), { r: 2, c: 1 });
    assert.deepEqual(findNext(map, 0, 2, 'down', false, false), { r: 2, c: 3 });
    assert.deepEqual(findNext(map, 4, 1, 'right', false, false), { r: 3, c: 3 });
});

test('a merge is a stop while one of its rows and columns shows', () => {
    const map = hiddenSheet({ hiddenRows: [1], hiddenCols: [1], merges: [1, 1, 2, 2] });
    assert.equal(map.isHidden(1, 1), false);
    assert.equal(map.isHidden(2, 2), false);
    assert.equal(map.isHidden(1, 0), true);
    assert.deepEqual(findNext(map, 0, 2, 'down', false, false), { r: 1, c: 1 });
    assert.deepEqual(findNext(map, 1, 1, 'down', false, false), { r: 3, c: 2 });
    assert.deepEqual(findNext(map, 1, 1, 'up', false, false), { r: 0, c: 2 });
    assert.deepEqual(findNext(map, 1, 1, 'right', false, false), { r: 2, c: 3 });
    assert.deepEqual(findNext(map, 1, 1, 'left', false, false), { r: 2, c: 0 });
    assert.deepEqual(walkMap(map, { r: 2, c: 0 }, 'right', true).slice(0, 3), ['1,1', '2,3', '2,4']);
    assert.deepEqual(walkMap(map, { r: 2, c: 3 }, 'left', true).slice(0, 2), ['1,1', '2,0']);

    const gone = hiddenSheet({ hiddenRows: [1, 2], merges: [1, 1, 2, 2] });
    assert.equal(gone.isHidden(1, 1), true);
    assert.deepEqual(findNext(gone, 0, 1, 'down', false, false), { r: 3, c: 1 });

    const narrow = hiddenSheet({ hiddenCols: [1, 2], merges: [1, 1, 2, 2] });
    assert.equal(narrow.isHidden(1, 1), true);
});

test('moves in a range and in a group pass over hidden rows and columns, and stop on merges that show', () => {
    const map = hiddenSheet({ hiddenRows: [1], hiddenCols: [1], merges: [1, 1, 2, 2] });
    const range = { top: 0, left: 0, bottom: 2, right: 2 };
    const cells = [];
    for (let at = { r: 0, c: 0 }; cells.length < 5; cells.push(`${at.r},${at.c}`)) {
        at = nextInRange(map, range, at.r, at.c, 'row', false, false);
    }
    assert.deepEqual(cells, ['0,2', '2,0', '1,1', '0,0', '0,2']);
    assert.deepEqual(nextInRange(map, range, 1, 1, 'row', true, false), { r: 2, c: 0 });

    const grouped = hiddenSheet({ rows: 1, cols: 5, hiddenCols: [0, 2], rules: [rule('text', { group: 'g' })] });
    assert.deepEqual(firstInGroup(grouped, 'g', 'row', false, false), { r: 0, c: 1 });
    assert.deepEqual(nextInGroup(grouped, 'g', 0, 1, 'row', false, false), { r: 0, c: 3 });
    assert.deepEqual(nextInGroup(grouped, 'g', 0, 1, 'row', true, false), { r: 0, c: 4 });
});

test('a merge whose group is only on its hidden first column is still a stop of the group', () => {
    const map = hiddenSheet({ rows: 1, cols: 4, hiddenCols: [1], merges: [0, 1, 0, 2], rules: [rule('text'), rule('text', { group: 'g' })], pattern: [1, 1, 0, 0] });
    assert.deepEqual(map.groupBounds.get('g'), { top: 0, left: 0, bottom: 0, right: 1 });
    assert.deepEqual(nextInGroup(map, 'g', 0, 0, 'row', false, false), { r: 0, c: 1 });
    assert.deepEqual(nextInGroup(map, 'g', 0, 1, 'row', false, false), { r: 0, c: 0 });
    assert.deepEqual(firstInGroup(map, 'g', 'row', true, false), { r: 0, c: 1 });
});

test('PageUp and PageDown stop on visible rows', () => {
    const map = hiddenSheet({ rows: 8, hiddenRows: [0, 2, 3, 7] });
    assert.equal(pageTarget(map.rowTops, 1, 1, 10), 4);
    assert.equal(pageTarget(map.rowTops, 4, 1, 1000), 6);
    assert.equal(pageTarget(map.rowTops, 6, 1, 1000), 6);
    assert.equal(pageTarget(map.rowTops, 4, -1, 10), 1);
    assert.equal(pageTarget(map.rowTops, 6, -1, 1000), 1);
});

test('the nearest visible cell is the next one, or the last one before it at the end', () => {
    const map = hiddenSheet({ hiddenRows: [0, 2, 5], hiddenCols: [3, 4] });
    assert.deepEqual(map.visibleCell(0, 0), { r: 1, c: 0 });
    assert.deepEqual(map.visibleCell(2, 3), { r: 3, c: 2 });
    assert.deepEqual(map.visibleCell(5, 1), { r: 4, c: 1 });
    assert.deepEqual(map.visibleIn({ top: 1, left: 0, bottom: 2, right: 4 }, { r: 2, c: 4 }), { r: 1, c: 2 });
    assert.equal(map.visibleIn({ top: 2, left: 0, bottom: 2, right: 4 }, { r: 2, c: 0 }), null);
    assert.deepEqual(map.visibleRange({ top: 0, left: 1, bottom: 5, right: 4 }), { top: 1, left: 1, bottom: 4, right: 2 });
    assert.equal(map.visibleRange({ top: 1, left: 3, bottom: 1, right: 4 }), null);
});

test('a cell of a hidden merge leads to the nearest visible cell on its own row or column', () => {
    const tall = hiddenSheet({ hiddenCols: [0], merges: [1, 0, 4, 0] });
    assert.deepEqual(tall.visibleCell(4, 0), { r: 4, c: 1 });
    const wide = hiddenSheet({ hiddenRows: [0], merges: [0, 1, 0, 4] });
    assert.deepEqual(wide.visibleCell(0, 3), { r: 1, c: 3 });
    const partly = hiddenSheet({ hiddenRows: [1], merges: [1, 1, 3, 2] });
    assert.deepEqual(partly.visibleCell(3, 2), { r: 2, c: 1 });
});

test('a move to the next row does not search the merges of hidden rows', () => {
    const rows = 300;
    const between = Array.from({ length: rows - 2 }, (_, i) => i + 1);
    for (const merges of [between.flatMap(r => [r, 1, r, 2]), [1, 1, rows - 1, 2]]) {
        const map = hiddenSheet({ rows, hiddenRows: between, merges });
        const search = map.visibleCell;
        let searches = 0;
        map.visibleCell = (r, c) => {
            searches++;
            return search.call(map, r, c);
        };
        assert.deepEqual(findNext(map, 0, 4, 'right', false, true), { r: rows - 1, c: 0 });
        assert.equal(searches, 1);
    }
});

test('a sheet with every row or column hidden is treated as empty', () => {
    assert.equal(hiddenSheet({ rows: 2, hiddenRows: [0, 1] }).isEmpty, true);
    assert.equal(hiddenSheet({ cols: 2, hiddenCols: [0, 1] }).isEmpty, true);
    assert.equal(hiddenSheet({ rows: 2, hiddenRows: [0] }).isEmpty, false);
});

test('cell positions come from the headers and the height of each row and the width of each column', () => {
    const map = new SheetMap({
        rows: 3,
        columns: 2,
        headerHeight: 24,
        rowHeaderWidth: 40,
        columnWidths: [100, 120],
        defaultRowHeight: 24,
        customRowHeights: [1, 40],
        rules: [rule('text')],
        patterns: [[0, 0]],
        rowPatterns: [0, 0, 0],
        messages,
    });
    assert.deepEqual(map.cellRect(0, 0), { x: 40, y: 24, w: 100, h: 24 });
    assert.deepEqual(map.cellRect(1, 1), { x: 140, y: 48, w: 120, h: 40 });
    assert.deepEqual(map.cellRect(2, 0), { x: 40, y: 88, w: 100, h: 24 });
    assert.equal(map.rule(2, 1).kind, 'text');
});

test('a paste into one cell takes only the first cell of a table, handling the trailing line break and quotes that Excel writes', () => {
    assert.equal(clipboardCell('営業部\r\n'), '営業部');
    assert.equal(clipboardCell('1,234'), '1,234');
    assert.equal(clipboardCell('a\tb\r\nc\td\r\n'), 'a');
    assert.equal(clipboardCell('"1行目\n2行目"\tb\r\n'), '1行目2行目');
    assert.equal(clipboardCell('"引用符""あり"'), '引用符"あり');
    assert.equal(clipboardCell('"閉じていない'), '"閉じていない');
    assert.equal(clipboardCell('"途中"の引用符\tb'), '"途中"の引用符');
    assert.equal(clipboardCell(''), '');
    assert.equal(clipboardCell('\r\n'), '');
});

test('clipboard tables are split the way Excel writes TSV, as in C# ClipboardFormat', () => {
    assert.deepEqual(parseClipboard('a\tb\r\nc\td\r\n'), [['a', 'b'], ['c', 'd']]);
    assert.deepEqual(parseClipboard('営業部\r\n'), [['営業部']]);
    assert.deepEqual(parseClipboard('"1行目\n2行目"\tb\r\n'), [['1行目\n2行目', 'b']]);
    assert.deepEqual(parseClipboard('"引用符""あり"'), [['引用符"あり']]);
    assert.deepEqual(parseClipboard('"閉じていない'), [['"閉じていない']]);
    assert.deepEqual(parseClipboard('"途中"の引用符\tb'), [['"途中"の引用符', 'b']]);
    assert.deepEqual(parseClipboard('\r\n'), [['']]);
    assert.deepEqual(parseClipboard('a\t\tc'), [['a', '', 'c']]);
    assert.deepEqual(parseClipboard('a\n\nb'), [['a'], [''], ['b']]);
    assert.deepEqual(parseClipboard('a\rb'), [['a'], ['b']]);
    assert.deepEqual(parseClipboard(''), []);
});

test('one copied cell is quoted as in a range, and an empty one is a line break that pastes back as an empty value', () => {
    assert.equal(copiedCell('abc'), 'abc');
    assert.equal(copiedCell('a\tb'), '"a\tb"');
    assert.equal(copiedCell('"x'), '"""x"');
    assert.equal(copiedCell(''), '\r\n');
    assert.deepEqual(parseClipboard(copiedCell('')), [['']]);
});

test('TSV and HTML tables are written as in C# ClipboardFormat', () => {
    const rows = [['a', 'b'], ['c\td', '"x'], ['中"の引用符', '']];
    const tsv = toTsv(rows);
    assert.equal(tsv, 'a\tb\r\n"c\td"\t"""x"\r\n中"の引用符\t\r\n');
    assert.deepEqual(parseClipboard(tsv), rows);
    const style = '<style>.istext{mso-number-format:"\\@";}br{mso-data-placement:same-cell;}</style>';
    assert.equal(
        toHtml([['<a>&\'"', '0123']], (r, c) => c === 1),
        `${style}<table><tr><td>&lt;a&gt;&amp;&#39;&quot;</td><td class="istext" style='mso-number-format:"\\@"'>0123</td></tr></table>`);
    assert.equal(toHtml([['1行目\n2行目']], () => false), `${style}<table><tr><td>1行目<br>2行目</td></tr></table>`);
    const run = spaces => `<span style="mso-spacerun:yes">${spaces}</span>`;
    for (const [text, expected] of [
        ['a b', 'a b'],
        ['a   b', `a${run('&nbsp;&nbsp; ')}b`],
        [' a\r\n  b ', `${run(' ')}a<br>${run('&nbsp; ')}b${run(' ')}`],
        ['a \nb\tc', `a${run(' ')}<br>b&#9;c`],
        ['a\u3000\u3000b', 'a\u3000\u3000b']
    ]) {
        assert.equal(toHtml([[text]], () => false), `${style}<table><tr><td>${expected}</td></tr></table>`);
    }
});

test('Enter and Tab in a range go on to the next column or row at its edge and wrap from the last cell to the first, skipping disabled cells', () => {
    const grid = { rows: 5, cols: 5, isDisabled: (r, c) => r === 1 && c === 1 };
    const range = { top: 0, left: 0, bottom: 1, right: 1 };
    assert.deepEqual(nextInRange(grid, range, 0, 0, 'col', false, true), { r: 1, c: 0 });
    assert.deepEqual(nextInRange(grid, range, 1, 0, 'col', false, true), { r: 0, c: 1 });
    assert.deepEqual(nextInRange(grid, range, 0, 1, 'col', false, true), { r: 0, c: 0 });
    assert.deepEqual(nextInRange(grid, range, 0, 1, 'col', false, false), { r: 1, c: 1 });
    assert.deepEqual(nextInRange(grid, range, 0, 1, 'row', false, true), { r: 1, c: 0 });
    assert.deepEqual(nextInRange(grid, range, 0, 0, 'row', true, true), { r: 1, c: 0 });
    const blocked = { rows: 2, cols: 2, isDisabled: (r, c) => !(r === 0 && c === 0) };
    assert.equal(nextInRange(blocked, range, 0, 0, 'row', false, true), null);
});

test('positions map to row and column numbers, clamped at the edges, and two corners make a range', () => {
    const totals = [0, 24, 48, 88];
    assert.equal(indexAt(totals, -5), 0);
    assert.equal(indexAt(totals, 0), 0);
    assert.equal(indexAt(totals, 23.9), 0);
    assert.equal(indexAt(totals, 24), 1);
    assert.equal(indexAt(totals, 87), 2);
    assert.equal(indexAt(totals, 500), 2);
    assert.equal(indexAt([0], 10), 0);
    assert.deepEqual(rangeOf({ r: 3, c: 1 }, { r: 1, c: 4 }), { top: 1, left: 1, bottom: 3, right: 4 });
});

test('line breaks become LF in multiline text and are removed in other cells, as in C# NormalizeLines', () => {
    assert.equal(normalizeLines('a\r\nb\rc\nd', true), 'a\nb\nc\nd');
    assert.equal(normalizeLines('a\r\nb\rc\nd', false), 'abcd');
    assert.equal(prepareText(rule('text', { multiline: true }), '1行目\r\n2行目'), '1行目\n2行目');
    assert.equal(prepareText(rule('text'), '1行目\r\n2行目'), '1行目2行目');
    assert.equal(clipboardCell('"a\r\nb"\tc\r\n', true), 'a\nb');
    assert.equal(clipboardCell('"a\r\nb"\tc\r\n'), 'ab');
});

const menuMessages = {
    menuCut: '切り取り',
    menuCopy: 'コピー',
    menuPaste: '貼り付け',
    menuPasteRowsAbove: '上に行を挿入して貼り付け',
    menuPasteRowsBelow: '下に行を挿入して貼り付け',
    menuInsertRowsAbove: '上に {0} 行挿入',
    menuInsertRowsBelow: '下に {0} 行挿入',
    menuDeleteRows: '{0} 行を削除',
    menuInsertColumnsLeft: '左に {0} 列挿入',
    menuInsertColumnsRight: '右に {0} 列挿入',
    menuDeleteColumns: '{0} 列を削除',
    menuHideRows: '{0} 行を非表示',
    menuUnhideRows: '行を再表示',
    menuHideColumns: '{0} 列を非表示',
    menuUnhideColumns: '列を再表示',
};

const allowAll = { allowInsertRows: true, allowDeleteRows: true, allowInsertColumns: true, allowDeleteColumns: true };

test('the context menu is for rows or columns when whole rows or columns are selected, and for cells otherwise', () => {
    const size = { rows: 10, cols: 4 };
    assert.equal(menuKind({ top: 2, left: 1, bottom: 2, right: 1 }, size), 'cell');
    assert.equal(menuKind({ top: 2, left: 0, bottom: 3, right: 3 }, size), 'row');
    assert.equal(menuKind({ top: 0, left: 1, bottom: 9, right: 2 }, size), 'column');
    assert.equal(menuKind({ top: 0, left: 0, bottom: 9, right: 3 }, size), 'cell');
    assert.equal(menuKind({ top: 1, left: 1, bottom: 3, right: 2 }, size), 'cell');
});

test('the context menu shows the clipboard items and the allowed row and column inserts and deletes, with the selected count', () => {
    const size = { rows: 10, cols: 4 };
    const range = { top: 2, left: 1, bottom: 4, right: 1 };
    const actions = entries => entries.map(x => x?.action ?? '-');

    const none = menuEntries('cell', range, size, {}, true, menuMessages);
    assert.deepEqual(actions(none), ['cut', 'copy', 'paste']);

    const all = menuEntries('cell', range, size, allowAll, true, menuMessages);
    assert.deepEqual(actions(all), ['cut', 'copy', 'paste', 'pasteRowsAbove', 'pasteRowsBelow', '-', 'insertRowsAbove', 'insertRowsBelow', 'deleteRows', '-', 'insertColumnsLeft', 'insertColumnsRight', 'deleteColumns']);
    assert.equal(all[3].label, '上に行を挿入して貼り付け');
    assert.equal(all[4].label, '下に行を挿入して貼り付け');
    assert.equal(all[6].label, '上に 3 行挿入');
    assert.equal(all[8].label, '3 行を削除');
    assert.equal(all[10].label, '左に 1 列挿入');
    assert.ok(all[1].key.endsWith('C'));

    assert.deepEqual(actions(menuEntries('row', range, size, allowAll, true, menuMessages)).slice(3), ['pasteRowsAbove', 'pasteRowsBelow', '-', 'insertRowsAbove', 'insertRowsBelow', 'deleteRows']);
    assert.deepEqual(actions(menuEntries('row', range, size, { allowDeleteRows: true }, true, menuMessages)).slice(3), ['-', 'deleteRows']);
    assert.deepEqual(actions(menuEntries('column', range, size, allowAll, true, menuMessages)).slice(3), ['-', 'insertColumnsLeft', 'insertColumnsRight', 'deleteColumns']);
});

test('cut and paste are off for a range without input cells, and delete is off when every row or column is selected', () => {
    const size = { rows: 3, cols: 2 };
    const entries = menuEntries('cell', { top: 0, left: 0, bottom: 2, right: 0 }, size, allowAll, false, menuMessages);
    const disabled = entries.filter(x => x?.disabled).map(x => x.action);
    assert.deepEqual(disabled, ['cut', 'paste', 'pasteRowsAbove', 'pasteRowsBelow', 'deleteRows']);
});

test('hiding is off when nothing would show, and unhiding is off without hidden rows or columns in the selection', () => {
    const allowHide = { allowHideRows: true, allowHideColumns: true, allowDeleteRows: true, allowDeleteColumns: true };
    const map = hiddenSheet({ rows: 4, cols: 4, hiddenRows: [1, 3], hiddenCols: [0] });
    const enabled = range => menuEntries(menuKind(range, map), range, map.sizeFor(range), allowHide, true, menuMessages).slice(3).filter(x => x && !x.disabled).map(x => x.label);
    assert.deepEqual(enabled({ top: 0, left: 1, bottom: 0, right: 1 }), ['1 行を削除', '1 行を非表示', '1 列を削除', '1 列を非表示']);
    assert.deepEqual(enabled({ top: 0, left: 0, bottom: 2, right: 3 }), ['行を再表示']);
    assert.deepEqual(enabled({ top: 2, left: 0, bottom: 3, right: 3 }), ['2 行を削除', '2 行を非表示', '行を再表示']);
    assert.deepEqual(enabled({ top: 0, left: 1, bottom: 3, right: 3 }), []);
    assert.deepEqual(enabled({ top: 0, left: 0, bottom: 3, right: 1 }), ['2 列を削除', '2 列を非表示', '列を再表示']);

    const hidden = menuEntries('row', { top: 0, left: 0, bottom: 0, right: 3 }, map.sizeFor({ top: 0, left: 0, bottom: 0, right: 3 }), { allowHideRows: true, hiddenMenuItems: ['HideRows'] }, true, menuMessages);
    assert.deepEqual(hidden.slice(4).map(x => x.action), ['unhideRows']);
});

test('menu keys skip separators and disabled items and wrap around at the ends', () => {
    const entries = [{ action: 'cut', disabled: true }, { action: 'copy' }, { action: 'paste', disabled: true }, null, { action: 'insertRowsAbove' }];
    assert.equal(nextMenuIndex(entries, -1, 1), 1);
    assert.equal(nextMenuIndex(entries, -1, -1), 4);
    assert.equal(nextMenuIndex(entries, 1, 1), 4);
    assert.equal(nextMenuIndex(entries, 4, 1), 1);
    assert.equal(nextMenuIndex(entries, 1, -1), 4);
    assert.equal(nextMenuIndex([{ action: 'cut', disabled: true }, null], -1, 1), -1);
});

test('with frozen rows and columns, each cell belongs to a pane', () => {
    assert.equal(paneOf(0, 0, 1, 1), 'tl');
    assert.equal(paneOf(0, 5, 1, 1), 't');
    assert.equal(paneOf(3, 0, 1, 1), 'l');
    assert.equal(paneOf(3, 5, 1, 1), 'main');
    assert.equal(paneOf(0, 0, 0, 0), 'main');
});

test('a selection is split at the frozen edges and framed only on its outer sides', () => {
    const pieces = selectionPieces({ top: 0, left: 1, bottom: 4, right: 3 }, 1, 2);
    assert.deepEqual(pieces.map(x => [x.pane, x.top, x.left, x.bottom, x.right]), [
        ['tl', 0, 1, 0, 1],
        ['t', 0, 2, 0, 3],
        ['l', 1, 1, 4, 1],
        ['main', 1, 2, 4, 3],
    ]);
    assert.deepEqual(pieces[0].edges, { top: true, left: true, bottom: false, right: false });
    assert.deepEqual(pieces[3].edges, { top: false, left: false, bottom: true, right: true });

    const single = selectionPieces({ top: 2, left: 2, bottom: 3, right: 3 }, 0, 0);
    assert.deepEqual(single.map(x => x.pane), ['main']);
    assert.deepEqual(single[0].edges, { top: true, left: true, bottom: true, right: true });

    assert.deepEqual(selectionPieces({ top: 0, left: 3, bottom: 0, right: 4 }, 2, 1).map(x => x.pane), ['t']);
});

test('positions over frozen rows and columns map to numbers where they stick', () => {
    const totals = [0, 24, 48, 72, 96];
    assert.equal(frozenIndex(totals, 2, 10, 500), 0);
    assert.equal(frozenIndex(totals, 2, 30, 500), 1);
    assert.equal(frozenIndex(totals, 2, -5, 500), 0);
    assert.equal(frozenIndex(totals, 2, 60, 80), 3);
    assert.equal(frozenIndex(totals, 2, 60, 10), 2);
    assert.equal(frozenIndex(totals, 2, 60, 999), 3);
    assert.equal(frozenIndex(totals, 0, 10, 50), 2);
});

test('an edge on the headers is taken within 4 pixels, and within a third of a narrow row or column', () => {
    const at = x => edgeIndex([0, 100, 200, 206, 300], 0, x, x);
    assert.deepEqual([50, 95, 96, 100, 103, 104].map(at), [-1, -1, 0, 0, 0, -1]);
    assert.deepEqual([199, 201, 202, 203, 204, 206].map(at), [1, 1, -1, -1, 2, 2]);
    assert.deepEqual([0, 296, 300, 305].map(at), [-1, 3, 3, -1]);
    assert.equal(edgeIndex([0], 0, 5, 5), -1);
});

test('an edge shared with hidden rows or columns belongs to the one that shows', () => {
    const at = x => edgeIndex([0, 100, 100, 100, 200, 200], 0, x, x);
    assert.deepEqual([97, 101, 198, 200].map(at), [0, 0, 3, 3]);
    assert.equal(edgeIndex([0, 0, 100], 0, 1, 1), -1);
});

test('where scrolled rows or columns go under the frozen ones, the edge is of the last frozen one', () => {
    const totals = [0, 100, 200, 300, 400, 500];
    const at = (x, scroll) => edgeIndex(totals, 2, x, x + scroll);
    assert.deepEqual([98, 101, 198, 202, 204, 248, 253].map(x => at(x, 150)), [0, 0, 1, 1, -1, 3, 3]);
    assert.deepEqual([199, 201, 298].map(x => at(x, 100)), [1, 1, 3]);
    assert.deepEqual([200, 201, 202, 203].map(x => at(x, 97)), [1, -1, 2, 2]);
    assert.deepEqual([1, 48].map(x => edgeIndex(totals, 0, x, x + 150)), [-1, 1]);
});

test('a size being dragged moves the rows or columns after it', () => {
    const totals = [0, 100, 200, 300];
    assert.equal(resizedTotals(totals, []), totals);
    assert.deepEqual(resizedTotals(totals, [{ index: 1, size: 130 }]), [0, 100, 230, 330]);
    assert.deepEqual(resizedTotals(totals, [{ index: 0, size: 40 }, { index: 2, size: 150 }]), [0, 40, 140, 290]);
    assert.deepEqual(resizedTotals(totals, [{ index: 1, size: 130 }, { index: 1, size: 50 }]), [0, 100, 150, 250]);
    assert.deepEqual(totals, [0, 100, 200, 300]);
});

function mergedSheet() {
    return new SheetMap({
        rows: 7,
        columns: 4,
        headerHeight: 24,
        rowHeaderWidth: 40,
        columnWidths: [100, 100, 100, 100],
        defaultRowHeight: 24,
        customRowHeights: [],
        rules: [rule('text'), rule('label', { disabled: true })],
        patterns: [[1, 0, 0, 0], [1, 1, 1, 0], [0, 0, 0, 0]],
        rowPatterns: [0, 0, 1, 0, 0, 0, 2],
        messages,
        merges: [0, 0, 0, 3, 1, 1, 1, 3, 2, 0, 2, 2, 3, 0, 5, 0, 3, 1, 5, 3],
    });
}

test('a merged range is found from any of its cells, only its top-left cell takes input, and its position is the whole range', () => {
    const map = mergedSheet();
    assert.deepEqual(map.mergeAt(5, 2), { top: 3, left: 1, bottom: 5, right: 3 });
    assert.equal(map.mergeAt(6, 0), null);
    assert.equal(map.isCovered(3, 1), false);
    assert.equal(map.isCovered(4, 2), true);
    assert.equal(map.isDisabled(4, 2), true);
    assert.equal(map.isDisabled(3, 1), false);
    assert.deepEqual(map.anchorOf(1, 3), { r: 1, c: 1 });
    assert.deepEqual(map.cellRect(4, 2), { x: 140, y: 96, w: 300, h: 72 });
    assert.deepEqual(map.cellBox(4, 2), { x: 240, y: 120, w: 100, h: 24 });
});

function rulesOf(map, sizes, ...drawn) {
    map.resize(sizes);
    return sizeCss('s', map, sizes, ...drawn).split(/(?<=\})/);
}

test('the style for a column being dragged lays out the widths, the frozen columns, the drawn columns and the merges over it', () => {
    const map = mergedSheet();
    const sizes = [{ axis: 'col', index: 1, size: 130 }];
    assert.deepEqual(rulesOf(map, sizes, 2, 2, 3), [
        '.s .mussel-sheet-content{width:470px!important}',
        '.s .mussel-sheet-row,.s .mussel-sheet-colhead{grid-template-columns:40px 100px 130px 200px}',
        '.s .mussel-sheet-row>.mussel-sheet-cell[data-c="0"],.s .mussel-sheet-colhead-cell[data-c="0"]{left:40px}',
        '.s .mussel-sheet-row>.mussel-sheet-cell[data-c="1"],.s .mussel-sheet-colhead-cell[data-c="1"]{left:140px}',
        '.s .mussel-sheet-rest{padding-left:0px;grid-template-columns:100px 100px}',
        '.s .m0{--mussel-sheet-merge-w:430px;--mussel-sheet-merge-h:24px}',
        '.s .m1{--mussel-sheet-merge-w:330px;--mussel-sheet-merge-h:24px}',
        '.s .m2{--mussel-sheet-merge-w:330px;--mussel-sheet-merge-h:24px}',
        '.s .m4{--mussel-sheet-merge-w:330px;--mussel-sheet-merge-h:72px}',
    ]);
    assert.equal(rulesOf(map, sizes, 0, 1, 2)[2], '.s .mussel-sheet-rest{padding-left:100px;grid-template-columns:130px 100px}');
    assert.equal(rulesOf(map, sizes, 0, 0, -1)[2], '.s .m0{--mussel-sheet-merge-w:430px;--mussel-sheet-merge-h:24px}');
});

test('the style for a row being dragged lays out its height and the merges over it', () => {
    assert.deepEqual(rulesOf(mergedSheet(), [{ axis: 'row', index: 4, size: 50 }], 0, 0, 3), [
        '.s .mussel-sheet-row[data-r="4"]{height:50px!important;line-height:49px!important;--mussel-sheet-row-h:50px!important}',
        '.s .m3{--mussel-sheet-merge-w:100px;--mussel-sheet-merge-h:98px}',
        '.s .m4{--mussel-sheet-merge-w:300px;--mussel-sheet-merge-h:98px}',
    ]);
});

test('a selection grows to cover merged ranges it partly overlaps', () => {
    const map = mergedSheet();
    assert.deepEqual(map.expandRange({ top: 1, left: 2, bottom: 2, right: 2 }), { top: 1, left: 0, bottom: 2, right: 3 });
    assert.deepEqual(map.expandRange({ top: 6, left: 0, bottom: 6, right: 1 }), { top: 6, left: 0, bottom: 6, right: 1 });
    assert.deepEqual(map.expandRange({ top: 5, left: 0, bottom: 5, right: 0 }), { top: 3, left: 0, bottom: 5, right: 0 });
    assert.deepEqual(map.expandRange({ top: 5, left: 0, bottom: 5, right: 1 }), { top: 3, left: 0, bottom: 5, right: 3 });
});

test('a merged range moves as one cell, entered at its top left and left from its edge', () => {
    const map = mergedSheet();
    assert.deepEqual(findNext(map, 1, 1, 'down', true, false), { r: 3, c: 1 });
    assert.deepEqual(findNext(map, 3, 1, 'down', true, false), { r: 6, c: 1 });
    assert.deepEqual(findNext(map, 1, 2, 'down', false, false), { r: 2, c: 0 });
    assert.deepEqual(findNext(map, 2, 0, 'down', false, false), { r: 3, c: 0 });
    assert.deepEqual(findNext(map, 1, 1, 'right', true, true), { r: 2, c: 3 });
    assert.deepEqual(findNext(map, 2, 3, 'right', true, true), { r: 3, c: 1 });
    assert.deepEqual(findNext(map, 3, 1, 'right', true, true), { r: 6, c: 0 });
    assert.deepEqual(findNext(map, 3, 0, 'right', false, false), { r: 3, c: 1 });
    assert.equal(findNext(map, 3, 1, 'right', false, false), null);
});

test('Enter and Tab in a range do not stop on merged cells other than the top left', () => {
    const map = mergedSheet();
    const range = { top: 1, left: 1, bottom: 3, right: 3 };
    assert.deepEqual(nextInRange(map, range, 1, 1, 'row', false, false), { r: 2, c: 3 });
    assert.deepEqual(nextInRange(map, range, 2, 3, 'row', false, false), { r: 3, c: 1 });
});

test('quick date input puts a month and day without a year in this year, and accepts two-digit years, digits only and kanji forms', () => {
    const base = { y: 2026, m: 11, d: 2 };
    const cases = [
        ['11/5', 2026, 11, 5], ['1-5', 2026, 1, 5], ['11.5', 2026, 11, 5],
        ['25/11/5', 2025, 11, 5], ['29-1-1', 2029, 1, 1], ['30.1.1', 1930, 1, 1],
        ['1105', 2026, 11, 5], ['251105', 2025, 11, 5], ['20251105', 2025, 11, 5],
        ['11月5日', 2026, 11, 5], ['2025年11月5日', 2025, 11, 5], ['25年1月15日', 2025, 1, 15],
    ];
    for (const [text, y, m, d] of cases) {
        assert.deepEqual(matchDate(text, base, JA), { y, m, d }, text);
    }
    for (const text of ['5', '115', '1/2/3', '2/29', '1305', '11月5', '2025/11']) {
        assert.equal(matchDate(text, base, JA), null, text);
    }
    assert.equal(parseDate('１１・５', JA).m, 11);
    assert.equal(checkInput(rule('date'), '１１月５日', messages, JA).error, null);
    assert.equal(checkInput(rule('date'), '5', messages).error, messages.date);
});

function groupedSheet() {
    return new SheetMap({
        rows: 4,
        columns: 4,
        headerHeight: 24,
        rowHeaderWidth: 40,
        columnWidths: [100, 100, 100, 100],
        defaultRowHeight: 24,
        customRowHeights: [],
        rules: [rule('text'), rule('text', { group: '見出し' }), rule('label', { disabled: true }), rule('text', { group: '備考' })],
        patterns: [[2, 1, 1, 2], [0, 0, 0, 3], [0, 0, 0, 2]],
        rowPatterns: [0, 1, 1, 2],
        messages,
    });
}

test('inside a move group, moves wrap as in a selected range', () => {
    const map = groupedSheet();
    assert.deepEqual(map.groupBounds.get('見出し'), { top: 0, left: 1, bottom: 0, right: 2 });
    assert.deepEqual(map.groupBounds.get('備考'), { top: 1, left: 3, bottom: 2, right: 3 });
    assert.equal(map.groupAt(1, 0), null);

    assert.deepEqual(nextInGroup(map, '見出し', 0, 1, 'row', false, true), { r: 0, c: 2 });
    assert.deepEqual(nextInGroup(map, '見出し', 0, 2, 'row', false, true), { r: 0, c: 1 });
    assert.deepEqual(nextInGroup(map, '見出し', 0, 1, 'row', true, true), { r: 0, c: 2 });
    assert.deepEqual(nextInGroup(map, '備考', 1, 3, 'col', false, true), { r: 2, c: 3 });
    assert.deepEqual(nextInGroup(map, '備考', 2, 3, 'col', false, true), { r: 1, c: 3 });
    assert.equal(nextInGroup(map, 'なし', 0, 0, 'row', false, true), null);
});

function recordSheet() {
    return new SheetMap({
        rows: 5,
        columns: 3,
        headerHeight: 24,
        rowHeaderWidth: 40,
        columnWidths: [100, 100, 100],
        defaultRowHeight: 24,
        customRowHeights: [],
        rules: [rule('text'), rule('text', { group: 'r0' }), rule('text', { group: 'r1' }), rule('text', { group: 'r1', tabStop: false }), rule('label', { disabled: true, group: 'r0' })],
        patterns: [[0, 0, 0], [2, 2, 0], [2, 3, 0], [1, 4, 0], [1, 1, 0]],
        rowPatterns: [0, 3, 4, 1, 2],
        messages,
    });
}

test('the max length of a number counts only the digits typed, leading zeros included', () => {
    const number = rule('number', { maxLength: 5 });
    assert.equal(countDigits('-1,234.5'), 5);
    assert.equal(error(number, '-1,234.5'), null);
    assert.equal(error(number, '01234'), null);
    assert.equal(error(number, '001234'), '5 桁以内で入力してください');
    assert.equal(error(number, '１２３４５６'), '5 桁以内で入力してください');
    assert.equal(error(rule('number', { maxByteLength: 2 }), '123'), null);
});

test('a cell reaches its limit exactly at the max length, the max byte length or a filled mask, and not past it', () => {
    assert.equal(reachesLimit(rule('text', { maxLength: 3 }), 'ab'), false);
    assert.equal(reachesLimit(rule('text', { maxLength: 3 }), 'a𠮷c'), true);
    assert.equal(reachesLimit(rule('text', { maxLength: 3 }), 'abcd'), false);
    assert.equal(reachesLimit(rule('text', { maxByteLength: 4 }), 'aあa'), true);
    assert.equal(reachesLimit(rule('text', { maxByteLength: 4 }), 'aaaあ'), false);
    assert.equal(reachesLimit(rule('text', { maxLength: 10, maxByteLength: 4 }), 'ああ'), true);
    assert.equal(reachesLimit(rule('mask', { mask: '999-9999' }), '100-0001'), true);
    assert.equal(reachesLimit(rule('mask', { mask: '999-9999' }), '100-000'), false);
    assert.equal(reachesLimit(rule('number', { maxLength: 4 }), '-1,234'), true);
    assert.equal(reachesLimit(rule('number', { maxLength: 4 }), '0123'), true);
    assert.equal(reachesLimit(rule('number', { maxLength: 4 }), '12.345'), false);
    assert.equal(reachesLimit(rule('text'), 'abc'), false);
    assert.equal(reachesLimit(rule('date', { maxLength: 4 }), '1105'), false);
    assert.equal(reachesLimit(rule('list', { maxLength: 2 }), 'ab'), false);
});

test('move groups are ordered by the top-left corner of their bounds, row first', () => {
    const map = recordSheet();
    assert.deepEqual(map.groupOrder, ['r0', 'r1']);
    assert.deepEqual(groupedSheet().groupOrder, ['見出し', '備考']);
});

test('the first cell of a group follows the order of the move, and going back starts from its last cell', () => {
    const map = recordSheet();
    assert.deepEqual(firstInGroup(map, 'r0', 'col', false, true), { r: 1, c: 0 });
    assert.deepEqual(firstInGroup(map, 'r0', 'row', true, true), { r: 2, c: 1 });
    assert.deepEqual(firstInGroup(map, 'r0', 'row', true, false), { r: 2, c: 1 });
    assert.deepEqual(firstInGroup(map, 'r1', 'row', true, true), { r: 4, c: 0 });
    assert.deepEqual(firstInGroup(map, 'r1', 'col', true, true), { r: 3, c: 1 });
    assert.equal(firstInGroup(map, 'なし', 'row', false, true), null);
});

test('with NextGroup the last cell of a group moves to the first cell of the next group, and back to the last cell of the previous one', () => {
    const map = recordSheet();
    assert.deepEqual(nextAcrossGroups(map, 'r0', 1, 0, 'col', false, true), { r: 2, c: 0 });
    assert.deepEqual(nextAcrossGroups(map, 'r0', 2, 0, 'col', false, true), { r: 2, c: 1 });
    assert.deepEqual(nextAcrossGroups(map, 'r0', 2, 1, 'col', false, true), { r: 3, c: 0 });
    assert.deepEqual(nextAcrossGroups(map, 'r1', 3, 0, 'col', true, true), { r: 2, c: 1 });
    assert.equal(nextAcrossGroups(map, 'r1', 4, 1, 'col', false, true), null);
    assert.equal(nextAcrossGroups(map, 'r0', 1, 0, 'col', true, true), null);
    assert.deepEqual(nextInGroup(map, 'r0', 2, 1, 'col', false, true), { r: 1, c: 0 });
});

test('a TabStop of false is passed over by moves in a range and in a group', () => {
    const map = recordSheet();
    assert.equal(map.isPassed(4, 1), true);
    assert.equal(map.isPassed(4, 0), false);
    assert.equal(nextAcrossGroups(map, 'r1', 4, 0, 'row', false, true), null);
    assert.deepEqual(nextInGroup(map, 'r1', 4, 0, 'row', false, true), { r: 3, c: 0 });
    const range = { top: 4, left: 0, bottom: 4, right: 2 };
    assert.deepEqual(nextInRange(map, range, 4, 0, 'row', false, false), { r: 4, c: 2 });
    assert.deepEqual(nextInRange(map, range, 4, 2, 'row', true, false), { r: 4, c: 0 });
    assert.equal(nextInRange(map, range, 4, 2, 'row', false, false, false), null);
    assert.deepEqual(findNext(map, 4, 0, 'right', false, false), { r: 4, c: 1 });
});

// ---- Move order ----

function flowSheet({ rows, cols, cells, merges = [], hiddenRows = [], hiddenCols = [] }) {
    const heights = hiddenRows.flatMap(r => [r, 0]);
    const rules = [];
    const patterns = Array.from({ length: rows }, (_, r) => Array.from({ length: cols }, (_, c) => rules.push(rule('text', cells[`${r},${c}`] ?? {})) - 1));
    return new SheetMap({
        rows,
        columns: cols,
        headerHeight: 24,
        rowHeaderWidth: 40,
        columnWidths: Array.from({ length: cols }, (_, c) => hiddenCols.includes(c) ? 0 : 100),
        defaultRowHeight: 24,
        customRowHeights: heights,
        rules,
        patterns,
        rowPatterns: patterns.map((_, r) => r),
        merges,
        messages,
    });
}

const FLOW = { enterDirection: 'right', rowEnd: 'next', skipReadOnly: 'enterTab', groupEnd: 'cycle' };

function pathOf(move, start, back = false) {
    const path = [];
    for (let cell = start; cell && path.length < 100; cell = move(cell.r, cell.c, back)) {
        const name = `${cell.r},${cell.c}`;
        if (path.includes(name)) {
            break;
        }
        path.push(name);
    }
    return path;
}

test('the numbers of a row set the order of Tab and Enter to the right in that row, before the cells without one, and back the same way', () => {
    const map = flowSheet({ rows: 2, cols: 4, cells: { '0,0': { order: 2 }, '0,2': { order: 1 }, '1,3': { order: -1 }, '1,1': { disabled: true, order: -2 } } });
    const path = ['0,2', '0,0', '0,1', '0,3', '1,3', '1,0', '1,2'];
    for (const move of [(r, c, back) => tabTarget(map, FLOW, r, c, back), (r, c, back) => enterTarget(map, FLOW, r, c, back)]) {
        assert.deepEqual(pathOf(move, { r: 0, c: 2 }), path);
        assert.deepEqual(pathOf(move, { r: 1, c: 2 }, true), [...path].reverse());
    }
});

test('a row ends at its last number, and rows without one move as before', () => {
    const map = flowSheet({ rows: 2, cols: 3, cells: { '0,0': { order: 3 }, '0,1': { order: 1 }, '0,2': { order: 2 } } });
    const stop = { ...FLOW, rowEnd: 'stop' };
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, stop, r, c, back), { r: 0, c: 1 }), ['0,1', '0,2', '0,0']);
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, stop, r, c, back), { r: 0, c: 0 }, true), ['0,0', '0,2', '0,1']);
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, stop, r, c, back), { r: 1, c: 0 }), ['1,0', '1,1', '1,2']);
});

test('Enter down keeps its column outside a group, whatever the numbers are', () => {
    const map = flowSheet({ rows: 3, cols: 2, cells: { '0,0': { order: 2 }, '0,1': { order: 1 }, '1,1': { order: 5 }, '2,1': { order: 4 } } });
    const down = { ...FLOW, enterDirection: 'down' };
    assert.deepEqual(pathOf((r, c, back) => enterTarget(map, down, r, c, back), { r: 0, c: 1 }), ['0,1', '1,1', '2,1']);
});

test('the numbers of a group order the whole group, and equal ones follow the direction of the move', () => {
    const g = order => ({ group: 'g', order });
    const map = flowSheet({ rows: 2, cols: 3, cells: { '0,0': g(2), '0,1': g(1), '1,0': g(1), '1,1': g(1), '0,2': g(), '1,2': g() } });
    const down = { ...FLOW, enterDirection: 'down' };
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, down, r, c, back), { r: 0, c: 1 }), ['0,1', '1,0', '1,1', '0,0', '0,2', '1,2']);
    assert.deepEqual(pathOf((r, c, back) => enterTarget(map, down, r, c, back), { r: 1, c: 0 }), ['1,0', '0,1', '1,1', '0,0', '0,2', '1,2']);
    assert.deepEqual(enterTarget(map, down, 1, 2, false), { r: 1, c: 0 });
    assert.deepEqual(enterTarget(map, down, 1, 0, true), { r: 1, c: 2 });
});

test('a group whose only stop is the current cell does not move', () => {
    const map = flowSheet({ rows: 1, cols: 2, cells: { '0,0': { group: 'g', order: 1 }, '0,1': { group: 'g', order: 2, disabled: true } } });
    assert.equal(tabTarget(map, FLOW, 0, 0, false), null);
    assert.deepEqual(tabTarget(map, FLOW, 0, 1, false), { r: 0, c: 0 });
});

test('with NextGroup, numbers do not change where a group is entered from and left to', () => {
    const g = (group, order) => ({ group, order });
    const cells = { '1,0': g('a', 4), '1,1': g('a', 3), '2,0': g('a', 2), '2,1': g('a', 1), '1,3': g('b', 1), '2,3': g('b') };
    const map = flowSheet({ rows: 4, cols: 4, cells: { ...cells, '1,2': { disabled: true }, '2,2': { disabled: true } } });
    const next = { ...FLOW, groupEnd: 'next' };
    const path = ['0,0', '0,1', '0,2', '0,3', '2,1', '2,0', '1,1', '1,0', '1,3', '2,3', '3,0', '3,1', '3,2', '3,3'];
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, next, r, c, back), { r: 0, c: 0 }), path);
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, next, r, c, back), { r: 3, c: 3 }, true), [...path].reverse());

    const down = { ...next, enterDirection: 'down' };
    const column = ['0,0', '2,1', '2,0', '1,1', '1,0', '1,3', '2,3', '3,3'];
    assert.deepEqual(pathOf((r, c, back) => enterTarget(map, down, r, c, back), { r: 0, c: 0 }), column);
    assert.deepEqual(pathOf((r, c, back) => enterTarget(map, down, r, c, back), { r: 3, c: 3 }, true), [...column].reverse());
});

test('with NextGroup, the way back enters the last group from the cell its numbers left to', () => {
    const g = (group, order) => ({ group, order });
    const cells = { '0,0': g('a'), '2,0': g('a'), '2,1': g('a'), '2,2': g('a'), '2,3': g('a'), '0,3': g('b', 2), '1,3': g('b', 1) };
    const map = flowSheet({ rows: 4, cols: 4, cells });
    const next = { ...FLOW, groupEnd: 'next' };
    const path = ['0,0', '2,0', '2,1', '2,2', '2,3', '1,3', '0,3', '3,0'];
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, next, r, c, back), { r: 0, c: 0 }).slice(0, path.length), path);
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, next, r, c, back), { r: 3, c: 0 }, true).slice(0, path.length), [...path].reverse());
});

test('with NextGroup, a group in a row with numbers is entered after the numbered cells, as a cell without a number', () => {
    const map = flowSheet({ rows: 2, cols: 4, cells: { '0,0': { order: 1 }, '0,1': { group: 'g', order: 0 }, '0,3': { order: 2 } } });
    const next = { ...FLOW, groupEnd: 'next' };
    const path = ['0,0', '0,3', '0,1', '0,2', '1,0'];
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, next, r, c, back), { r: 0, c: 0 }).slice(0, path.length), path);
    assert.deepEqual(pathOf((r, c, back) => tabTarget(map, next, r, c, back), { r: 1, c: 0 }, true), [...path].reverse());
});

test('without row wrap, a row without numbers still moves into a merge from the row above', () => {
    const map = flowSheet({ rows: 3, cols: 3, cells: { '2,2': { order: 1 } }, merges: [0, 1, 1, 1] });
    const stop = { ...FLOW, rowEnd: 'stop' };
    assert.deepEqual(tabTarget(map, stop, 1, 0, false), { r: 0, c: 1 });
    assert.deepEqual(tabTarget(map, stop, 2, 2, false), { r: 2, c: 0 });
});

test('the order agrees with a plain sort on random sheets with merges, hidden lines, read-only cells and groups', () => {
    let state = 1;
    const next = below => {
        state = (state * 48271) % 2147483647;
        return state % below;
    };
    for (let round = 0; round < 3000; round++) {
        const [rows, cols] = [1 + next(5), 1 + next(6)];
        const cells = {};
        for (let r = 0; r < rows; r++) {
            for (let c = 0; c < cols; c++) {
                cells[`${r},${c}`] = {
                    ...(next(3) === 0 && { group: 'ab'[next(2)] }),
                    ...(next(2) === 0 && { order: next(4) - 1 }),
                    ...(next(5) === 0 && { disabled: true }),
                    ...(next(6) === 0 && { tabStop: false }),
                };
            }
        }

        const merges = [];
        const covered = new Set();
        for (let i = 0; i < 2; i++) {
            const [top, left] = [next(rows), next(cols)];
            const [bottom, right] = [Math.min(rows - 1, top + next(3)), Math.min(cols - 1, left + next(3))];
            const inside = Array.from({ length: (bottom - top + 1) * (right - left + 1) }, (_, x) => `${top + Math.floor(x / (right - left + 1))},${left + x % (right - left + 1)}`);
            if (inside.length > 1 && !inside.some(x => covered.has(x))) {
                merges.push(top, left, bottom, right);
                inside.forEach(x => covered.add(x));
            }
        }

        const hiddenRows = Array.from({ length: rows }, (_, r) => r).filter(() => next(6) === 0);
        const hiddenCols = Array.from({ length: cols }, (_, c) => c).filter(() => next(6) === 0);
        const map = flowSheet({ rows, cols, cells, merges, hiddenRows, hiddenCols });
        if (map.isEmpty) {
            continue;
        }

        const stops = [];
        for (let r = 0; r < rows; r++) {
            for (let c = 0; c < cols; c++) {
                const shown = map.visibleCell(r, c);
                if (map.isHidden(r, c) || map.isCovered(r, c)) {
                    continue;
                }

                const { group = null, order = Infinity, disabled = false, tabStop = true } = cells[`${r},${c}`];
                stops.push({ r, c, shown, group, order, disabled, open: tabStop });
            }
        }

        const number = (a, b) => a === b ? 0 : a < b ? -1 : 1;
        const byRow = (a, b) => number(a.shown.r, b.shown.r) || number(a.order, b.order) || number(a.shown.c, b.shown.c);
        const inGroup = down => (a, b) => number(a.order, b.order) || (down ? number(a.shown.c, b.shown.c) || number(a.shown.r, b.shown.r) : number(a.shown.r, b.shown.r) || number(a.shown.c, b.shown.c));
        for (const skipReadOnly of ['enterTab', 'none']) {
            for (const back of [false, true]) {
                for (const down of [false, true]) {
                    const opts = { ...FLOW, skipReadOnly, enterDirection: down ? 'down' : 'right' };
                    for (const cell of stops) {
                        if (cell.group === null && (down || !map.ordersRows)) {
                            continue;
                        }

                        const sort = cell.group === null ? byRow : inGroup(down);
                        const others = stops.filter(x => x.group === cell.group && x.open && (skipReadOnly === 'none' || !x.disabled) && x !== cell).sort(sort);
                        const after = back ? others.filter(x => sort(x, cell) < 0).at(-1) : others.find(x => sort(x, cell) > 0);
                        const expected = after ?? (cell.group === null ? undefined : back ? others.at(-1) : others[0]);
                        const actual = enterTarget(map, opts, cell.r, cell.c, back);
                        assert.deepEqual(actual, expected ? { r: expected.r, c: expected.c } : null, `round ${round} ${cell.r},${cell.c} back ${back} down ${down}`);
                    }
                }
            }
        }
    }
});

test('from a cell without a move group, moves pass over grouped cells as before', () => {
    const map = groupedSheet();
    const free = (r, c) => map.groupAt(r, c) === null;
    assert.deepEqual(findNext(map, 1, 2, 'right', true, true, free), { r: 2, c: 0 });
    assert.deepEqual(findNext(map, 1, 2, 'right', true, true), { r: 1, c: 3 });
    assert.equal(findNext(map, 1, 1, 'up', true, false, free), null);
    assert.equal(findNext(map, 3, 2, 'right', true, true, free), null);
});

test('the calendar follows the culture for the first day of the week and the year and month text', () => {
    assert.deepEqual(monthGrid(2026, 11, 1)[0], { y: 2026, m: 10, d: 26 });
    assert.deepEqual(monthGrid(2026, 11)[0], { y: 2026, m: 11, d: 1 });
    const names = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
    const calendar = { monthNames: names, abbreviatedMonthNames: names.map(x => x.slice(0, 3)), era: 'A.D.' };
    assert.equal(formatYearMonth('yyyy年M月', 2026, 11, calendar), '2026年11月');
    assert.equal(formatYearMonth('MMMM yyyy', 2026, 11, calendar), 'November 2026');
    assert.equal(formatYearMonth("yyyy'/'MM", 2026, 3, calendar), '2026/03');
    assert.equal(formatYearMonth('MMM yyyy g', 2026, 11, calendar), 'Nov 2026 A.D.');
});

test('numbers follow the sheet culture for the decimal and group separators, and dates for the field order', () => {
    const base = { y: 2026, m: 11, d: 2 };
    assert.deepEqual(matchDate('11/5/2025', base, US), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('11/5/25', base, US), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('11/5', base, US), { y: 2026, m: 11, d: 5 });
    assert.deepEqual(matchDate('11052025', base, US), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('2025-11-05', base, US), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('05.11.2025', base, DE), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('5.11', base, DE), { y: 2026, m: 11, d: 5 });
    assert.deepEqual(matchDate('0511', base, DE), { y: 2026, m: 11, d: 5 });
    assert.equal(matchDate('11月5日', base, US), null);
    assert.equal(parseDate('2025・11・5', US), null);
    assert.equal(parseNumber('1,234.5', US), 1234.5);
    assert.equal(parseNumber('1.234,5', DE), 1234.5);
    assert.equal(parseNumber('1,5', DE), 1.5);
    assert.equal(parseNumber('1.5', DE), 15);
    assert.equal(parseNumber(',5', DE), 0.5);
    assert.equal(parseNumber('5,', DE), null);
    assert.equal(parseNumber('1 234,5', compileReading({ decimal: ',', group: '\u202f', order: 'dmy', editDate: 'dd/MM/yyyy' })), 1234.5);
    assert.equal(checkInput(rule('number'), '1.234,5', messages, DE).error, null);
    assert.equal(formatDate({ y: 2025, m: 11, d: 5 }, US), '11/5/2025');
    assert.equal(formatDate({ y: 2025, m: 11, d: 5 }, DE), '05.11.2025');
    assert.equal(formatDate({ y: 2025, m: 11, d: 5 }), '2025/11/05');
});

test('the current time is written as two-digit hours and minutes with the time separator of the sheet culture', () => {
    assert.equal(formatTime({ h: 9, m: 5 }), '09:05');
    assert.equal(formatTime({ h: 23, m: 59 }, US), '23:59');
    assert.equal(formatTime({ h: 9, m: 5 }, compileReading({ time: '.' })), '09.05');
    assert.equal(formatTime({ h: 0, m: 0 }, compileReading({ time: '' })), '00:00');
});

test('keys are written in the order Ctrl, Alt, Shift, with the key in upper case and a space as SPACE', () => {
    assert.equal(comboOf({ key: 'd', ctrl: true, alt: false, shift: false }), 'Ctrl+D');
    assert.equal(comboOf({ key: 'Enter', ctrl: true, alt: false, shift: true }), 'Ctrl+Shift+ENTER');
    assert.equal(comboOf({ key: 'F4', ctrl: false, alt: false, shift: false }), 'F4');
    assert.equal(comboOf({ key: ' ', ctrl: false, alt: true, shift: false }), 'Alt+SPACE');
    assert.equal(comboOf({ key: 'Pause', ctrl: true, alt: false, shift: false }), 'Ctrl+PAUSE');
    assert.equal(comboOf({ key: 'F13', ctrl: false, alt: false, shift: false }), 'F13');
    assert.equal(comboOf({ key: 'ß', ctrl: true, alt: false, shift: false }), 'Ctrl+ß');
    assert.equal(comboOf({ key: '\u0131', ctrl: true, alt: false, shift: false }), 'Ctrl+I');
});

test('the context menu leaves out hidden built-in items and adds the items of the app at the end', () => {
    const range = { top: 0, left: 0, bottom: 0, right: 0 };
    const size = { rows: 5, cols: 5 };
    const labels = { menuCut: 'Cut', menuCopy: 'Copy', menuPaste: 'Paste', menuPasteRowsAbove: 'Above', menuPasteRowsBelow: 'Below', menuInsertRowsAbove: '{0}', menuInsertRowsBelow: '{0}', menuDeleteRows: '{0}', menuInsertColumnsLeft: '{0}', menuInsertColumnsRight: '{0}', menuDeleteColumns: '{0}' };
    const options = {
        allowInsertRows: true,
        allowDeleteRows: true,
        hiddenMenuItems: ['cut', 'pasteRowsBelow', 'deleteRows'],
        menuItems: [{ value: 'note', text: 'Note' }],
    };
    const entries = menuEntries('cell', range, size, options, true, labels);
    assert.deepEqual(entries.map(x => x ? x.action : '-'), ['copy', 'paste', 'pasteRowsAbove', '-', 'insertRowsAbove', 'insertRowsBelow', '-', 'app']);
    assert.equal(entries.at(-1).name, 'note');
    assert.equal(entries.at(-1).label, 'Note');

    const onlyApp = menuEntries('cell', range, size, { hiddenMenuItems: ['cut', 'copy', 'paste'], menuItems: [{ value: 'a', text: 'A' }] }, true, labels);
    assert.deepEqual(onlyApp.map(x => x ? x.action : '-'), ['app']);
});

test('Japanese eras are read by name, short name or initial, and years past the end of an era are accepted', () => {
    const base = { y: 2026, m: 11, d: 2 };
    const cases = [
        ['令和7年11月5日', 2025, 11, 5], ['令和元年5月1日', 2019, 5, 1], ['令和7/11/5', 2025, 11, 5], ['令和7.11.5', 2025, 11, 5],
        ['R7.11.5', 2025, 11, 5], ['r7/11/5', 2025, 11, 5], ['H31.4.30', 2019, 4, 30], ['H31.5.1', 2019, 5, 1],
        ['H32.1.1', 2020, 1, 1], ['平成32年1月1日', 2020, 1, 1], ['S64.1.7', 1989, 1, 7], ['M45.7.29', 1912, 7, 29],
        ['令7年11月5日', 2025, 11, 5], ['令元年5月1日', 2019, 5, 1], ['令和元/5/1', 2019, 5, 1], ['R元.5.1', 2019, 5, 1],
    ];
    for (const [text, y, m, d] of cases) {
        assert.deepEqual(matchDate(text, base, JA), { y, m, d }, text);
    }
    for (const text of ['令和1年4月30日', '令1年4月30日', 'R0.1.1', 'X7.1.1', 'R071105', '令和7年11月5', 'R7.13.1', '令和100年1月1日']) {
        assert.equal(matchDate(text, base, JA), null, text);
    }

    assert.equal(matchDate('R7.11.5', base, US), null);
    assert.deepEqual(parseDate('Ｒ７．１１．５', JA), { y: 2025, m: 11, d: 5 });
});

test('a changed Japanese edit format still reads what it writes, first years included', () => {
    const era = compileReading({ ...LANGUAGES['ja-JP'], editDate: 'ggge年M月d日' });
    const base = { y: 2026, m: 11, d: 2 };
    assert.equal(formatDate({ y: 2019, m: 5, d: 1 }, era), '令和元年5月1日');
    assert.equal(formatDate({ y: 2025, m: 11, d: 5 }, era), '令和7年11月5日');
    assert.equal(formatDate({ y: 1800, m: 1, d: 1 }, era), '1800/01/01');
    assert.deepEqual(matchDate(formatDate({ y: 2019, m: 5, d: 1 }, era), base, era), { y: 2019, m: 5, d: 1 });
});

test('other languages read and write with data of the same form alone', () => {
    const base = { y: 2026, m: 11, d: 2 };
    assert.deepEqual(matchDate('民國114年11月5日', base, TW), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('民國元年1月1日', base, TW), { y: 1912, m: 1, d: 1 });
    assert.deepEqual(matchDate('114年11月5日', base, TW), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('2025/11/5', base, TW), { y: 2025, m: 11, d: 5 });
    assert.equal(matchDate('令和7年11月5日', base, TW), null);

    assert.deepEqual(parseDate('๕/๑๑/๒๕๖๘', TH), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('5/11/2568 พ.ศ.', base, TH), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('พ.ศ. 2568/11/5', base, TH), { y: 2025, m: 11, d: 5 });
    assert.equal(formatDate({ y: 2025, m: 11, d: 5 }, TH), '5/11/2568');
    assert.deepEqual(matchDate(formatDate({ y: 2030, m: 1, d: 2 }, TH), base, TH), { y: 2030, m: 1, d: 2 });

    assert.deepEqual(matchDate('2025년 11월 5일', base, KO), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('2025년11월5일', base, KO), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('11월 5일', base, KO), { y: 2026, m: 11, d: 5 });
    assert.equal(matchDate('2025年11月5日', base, KO), null);

    assert.equal(normalizeText('๑๒๓', 'number', TH), '123');
    assert.equal(normalizeText('١٢٣', 'number', AR), '123');
    assert.equal(normalizeText('۴۵۶', 'number', AR), '456');
});

test('culture signs, separators and control characters are read', () => {
    assert.equal(normalizeText('\u061C-5', 'number'), '-5');
    assert.equal(normalizeText('\u200E-5', 'number'), '-5');
    assert.equal(normalizeText('\u200F-5', 'number'), '-5');
    assert.equal(normalizeText('\u200E\u22125', 'number'), '-5');
    assert.equal(normalizeText('5\u200F/11\u200F/2025', 'date'), '5/11/2025');

    const base = { y: 2026, m: 11, d: 2 };
    const dmy = compileReading({ decimal: ',', group: '.', time: '.', order: 'dmy', editDate: 'dd.MM.yyyy' });
    assert.deepEqual(matchDate('5. 11. 2025.', base, dmy), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('5.11.2025.', base, dmy), { y: 2025, m: 11, d: 5 });
    assert.deepEqual(matchDate('5.11.', base, dmy), { y: 2026, m: 11, d: 5 });
    assert.equal(checkInput(rule('time'), '12.30', messages, dmy).error, null);
    assert.equal(checkInput(rule('time'), '12:30', messages, dmy).error, null);
    assert.equal(checkInput(rule('time'), '12-30', messages, dmy).error, messages.time);

    const sameSeparators = compileReading({ decimal: ',', group: '' });
    assert.equal(parseNumber('1234,5', sameSeparators), 1234.5);
    assert.equal(parseNumber('1,234,5', sameSeparators), null);
});

test('trimming removes the same spaces as C#', () => {
    assert.equal(normalizeText('\u00851\u0085', 'number'), '1');
    assert.equal(normalizeText('\uFEFF1\uFEFF', 'number'), '1');
    assert.equal(normalizeText('\u0085営業部\uFEFF', 'list'), '営業部');
});

test('half-width means ASCII and the Unicode half-width forms', () => {
    assert.equal(countBytes('ﾡￂ'), 2);
    assert.equal(countBytes('￨'), 1);
    assert.equal(countBytes('￠'), 2);
    assert.equal(isAllowed('ﾡￂ', SETS.halfwidth), true);
    assert.equal(isAllowed('ﾡￂ', SETS.fullwidth), false);
    assert.equal(isAllowed('é', SETS.fullwidth), true);
});

test('the fill handle range reaches the cell it is dragged to', () => {
    const source = { top: 2, left: 1, bottom: 3, right: 2 };
    assert.deepEqual(fillTarget(source, { r: 6, c: 2 }), { top: 2, left: 1, bottom: 6, right: 2 });
    assert.deepEqual(fillTarget(source, { r: 0, c: 1 }), { top: 0, left: 1, bottom: 3, right: 2 });
    assert.deepEqual(fillTarget(source, { r: 4, c: 6 }), { top: 2, left: 1, bottom: 3, right: 6 });
    assert.deepEqual(fillTarget(source, { r: 3, c: 0 }), { top: 2, left: 0, bottom: 3, right: 2 });
    assert.deepEqual(fillTarget(source, { r: 5, c: 4 }), { top: 2, left: 1, bottom: 5, right: 2 });
    assert.equal(fillTarget(source, { r: 3, c: 1 }), null);
});

test('the fill handle range follows the allowed direction', () => {
    const source = { top: 2, left: 1, bottom: 3, right: 2 };
    assert.deepEqual(fillTarget(source, { r: 4, c: 6 }, 'vertical'), { top: 2, left: 1, bottom: 4, right: 2 });
    assert.deepEqual(fillTarget(source, { r: 1, c: 0 }, 'vertical'), { top: 1, left: 1, bottom: 3, right: 2 });
    assert.equal(fillTarget(source, { r: 3, c: 6 }, 'vertical'), null);
    assert.deepEqual(fillTarget(source, { r: 8, c: 3 }, 'horizontal'), { top: 2, left: 1, bottom: 3, right: 3 });
    assert.deepEqual(fillTarget(source, { r: 0, c: 0 }, 'horizontal'), { top: 2, left: 0, bottom: 3, right: 2 });
    assert.equal(fillTarget(source, { r: 8, c: 2 }, 'horizontal'), null);
    assert.deepEqual(fillTarget(source, { r: 4, c: 6 }, 'both'), { top: 2, left: 1, bottom: 3, right: 6 });
});

test('a cell with a Corrector checks only the type', () => {
    const limited = rule('number', { maximum: '1000', required: true, corrects: true });
    assert.equal(error(limited, '2000'), null);
    assert.equal(error(limited, ''), null);
    assert.equal(error(limited, 'abc'), messages.number);
    assert.equal(error(rule('number', { maximum: '1000' }), '2000') !== null, true);
    assert.equal(error(rule('list', { items: items(['A']), corrects: true }), 'a-1'), messages.list);
    assert.equal(error(rule('list', { items: items(['A']), corrects: true }), 'a'), null);
});

test('long runs of spaces or dots are read in linear time', () => {
    const spaces = `1${' '.repeat(200000)}2`;
    const dots = `1${'.'.repeat(200000)}2`;
    const start = performance.now();
    assert.equal(normalizeText(` ${spaces} `, 'number'), spaces);
    assert.equal(matchDate(dots, { y: 2026, m: 11, d: 8 }), null);
    assert.equal(performance.now() - start < 1000, true);
    assert.deepEqual(matchDate('1105\n.', { y: 2026, m: 11, d: 8 }, JA), { y: 2026, m: 11, d: 5 });
});

test('digits of every script are read, and lists ignore width differences', () => {
    assert.equal(normalizeText('۱۲۳', 'number'), '123');
    assert.equal(normalizeText('१२३', 'number'), '123');
    assert.equal(normalizeText('Ｓａｌｅｓ', 'list'), 'Ｓａｌｅｓ');
    const list = { kind: 'list', items: [{ value: 'Sales', text: 'Sales' }, { value: 'Ｂ２', text: 'Ｂ２' }] };
    assert.equal(checkInput(list, 'Ｓａｌｅｓ', messages).error, null);
    assert.equal(checkInput(list, 'b2', messages).error, null);
    assert.equal(checkInput(list, 'Support', messages).error, messages.list);
    const short = rule('list', { items: items(['A', 'Apple']), maxLength: 1 });
    assert.equal(error(short, 'Apple'), null);
});

test('edit formats keep quoted text and backslash-escaped characters as they are', () => {
    const date = { y: 2025, m: 11, d: 5 };
    assert.equal(formatDate(date, compileReading({ editDate: 'yyyy"年"M"月"d"日"' })), '2025年11月5日');
    assert.equal(formatDate(date, compileReading({ editDate: 'yyyy\\/MM\\/dd' })), '2025/11/05');
    assert.equal(formatDate(date, compileReading({ editDate: "yyyy'/'MM'/'dd" })), '2025/11/05');
    assert.equal(formatDate(date, compileReading({ ...LANGUAGES['ja-JP'], editDate: 'ggge"年"M"月"d"日"' })), '令和7年11月5日');
});

test('month names are read in the forms, the language ones first and English ones in every language', () => {
    const base = { y: 2026, m: 11, d: 2 };
    const cases = [
        [JA, '5 Nov 2025', 2025, 11, 5], [JA, 'Nov 5, 2025', 2025, 11, 5], [JA, '5-Nov-25', 2025, 11, 5],
        [JA, 'November 5', 2026, 11, 5], [JA, '5 Sept 2025', 2025, 9, 5], [JA, '5 novemb 2025', 2025, 11, 5],
        [EN, 'Nov-25', 2026, 11, 25], [KO, '5 Nov 2025', 2025, 11, 5],
        [FR, '5 nov. 2025', 2025, 11, 5], [FR, '5 novem 2025', 2025, 11, 5], [FR, '5 juil 2025', 2025, 7, 5],
        [RU, '5 ноября 2025', 2025, 11, 5], [RU, '5 НОЯБ. 2025', 2025, 11, 5], [RU, '31 мая 2025', 2025, 5, 31],
    ];
    for (const [reading, text, y, m, d] of cases) {
        assert.deepEqual(matchDate(text, base, reading), { y, m, d }, text);
    }
    for (const text of ['Nov 5 2025', '5 Nov. 2025', '5 No 2025', '31 Feb 2025', '11月5', '5 11月 2025']) {
        assert.equal(matchDate(text, base, JA), null, text);
    }
    assert.deepEqual(parseDate('５　Ｎｏｖ　２０２５', JA), { y: 2025, m: 11, d: 5 });
    assert.equal(checkInput(rule('date'), '5 Nov 2025', messages, JA).error, null);
});

test('times are read in the forms before H:mm and H:mm:ss', () => {
    const cases = [
        [JA, '3:30 PM', 15, 30, 0], [JA, '3:30 p', 15, 30, 0], [JA, '3 PM', 15, 0, 0], [JA, '12 AM', 0, 0, 0],
        [JA, '3:5', 3, 5, 0], [JA, '3:5:7', 3, 5, 7], [JA, '0:30 PM', 12, 30, 0], [JA, '3:5 PM', 15, 5, 0], [JA, '3:30:15 pm', 15, 30, 15], [JA, '3:30 午後', 15, 30, 0],
        [JA, '12時30分', 12, 30, 0], [JA, '9時5分5秒', 9, 5, 5], [JA, '15:30', 15, 30, 0],
        [KO, '오후 3:30', 15, 30, 0], [KO, '3:30 오후', 15, 30, 0], [EN, '12:05 AM', 0, 5, 0],
    ];
    for (const [reading, text, h, m, s] of cases) {
        assert.deepEqual(matchTime(text, reading), { h, m, s }, text);
    }
    for (const text of ['13:30 PM', '3:30 a.m.', 'PM 3:30', '24時0分', '12時60分', '12時', '午後3時30分', '3:30 午']) {
        assert.equal(matchTime(text, JA), null, text);
    }
    assert.equal(checkInput(rule('time'), '３：３０　ＰＭ', messages, JA).error, null);
    assert.equal(checkInput(rule('time'), '13:30 PM', messages, JA).error, messages.time);
});

test('edit formats with month names write what .NET writes, genitive names included', () => {
    const dates = LANGUAGES.editDates.map(x => x.split('-').map(Number)).map(([y, m, d]) => ({ y, m, d }));
    for (const [name, { months, texts }] of Object.entries(LANGUAGES.editNames)) {
        for (const [format, expected] of Object.entries(texts)) {
            const reading = compileReading({ editDate: format, months });
            assert.deepEqual(dates.map(x => formatDate(x, reading)), expected, `${name} ${format}`);
        }
    }

    const named = compileReading({ ...LANGUAGES['ru-RU'], editDate: 'd MMMM yyyy', months: LANGUAGES.editNames['ru-RU'].months });
    assert.deepEqual(matchDate(formatDate({ y: 2025, m: 5, d: 31 }, named), { y: 2026, m: 11, d: 2 }, named), { y: 2025, m: 5, d: 31 });
});

test('replayed keys find the line start and delete whole characters', () => {
    const lf = String.fromCharCode(10);
    assert.equal(lineStartOf(lf + 'abc', 0), 0);
    assert.equal(lineStartOf('ab' + lf + 'cd', 4), 3);
    assert.equal(lineStartOf('ab' + lf + 'cd', 2), 0);
    assert.equal(deleteSize('a𠮷', 3, true), 2);
    assert.equal(deleteSize('𠮷b', 0, false), 2);
    assert.equal(deleteSize('ab', 1, true), 1);
    assert.equal(deleteSize('ab', 0, false), 1);
});

test('the current list item is found whatever the width of the text', () => {
    const items = [{ text: 'Osaka', value: 'o' }, { text: 'tokyo', value: 't' }];
    assert.equal(currentItem(items, 'ｔｏｋｙｏ'), 1);
    assert.equal(currentItem(items, 'O'), 0);
    assert.equal(currentItem(items, 'nagoya'), -1);
    assert.equal(currentItem(items, ' tokyo '), 1);
});

test('the text an item shows is found before the value of another item', () => {
    const swapped = items(['8', '10'], ['10', '8'], ['20', '30'], ['40', '40']);
    assert.equal(currentItem(swapped, '10'), 0);
    assert.equal(currentItem(swapped, '8'), 1);
    assert.equal(currentItem(swapped, '20'), 2);
    assert.equal(currentItem(swapped, '40'), 3);
    for (const kind of ['list', 'autocomplete']) {
        const rule = { kind, items: items(['long', 'a'], ['a', 'b']), maxLength: 1 };
        assert.equal(checkInput(rule, 'a', messages).ok, false);
        assert.equal(checkInput(rule, 'b', messages).ok, true);
    }
});

test('a picked item is checked by its own value only while the text is its own', () => {
    const names = items(['long', 'Tanaka'], ['2', 'Tanaka'], ['3', 'Suzuki']);
    for (const kind of ['list', 'autocomplete']) {
        const rule = { kind, items: names, maxLength: 1 };
        assert.equal(checkInput(rule, 'Tanaka', messages).ok, false);
        assert.equal(checkInput(rule, 'Tanaka', messages, undefined, '2').ok, true);
        assert.equal(checkInput(rule, 'Tanaka', messages, undefined, '3').ok, false);
    }
    assert.equal(currentItem(names, 'Tanaka', '2'), 1);
    assert.equal(currentItem(names, 'Tanaka', '3'), 0);
    assert.equal(currentItem(names, 'Suzuki', '2'), 2);
    assert.equal(currentItem(items(['10', '8'], ['8', '10']), '10', '9'), 1);
});

test('suggestions match letter by letter in lower case and trim the same as the commit', () => {
    const greek = items(['x', 'οδοσ'], ['y', 'οδος']);
    assert.deepEqual(filterItems(greek, 'ΟΔΟΣ').map(x => x.text), ['οδοσ']);
    assert.equal(filterItems(items(['s', '営業部']), String.fromCharCode(0x85) + '営業').length, 1);
    assert.equal(currentItem([{ text: 'tokyo', value: 't' }], String.fromCharCode(0x85) + 'tokyo'), 0);
});

test('list items match letter by letter in lower case, the same as the commit', () => {
    const dotted = 'i' + String.fromCharCode(0x307);
    const capital = String.fromCharCode(0x130);
    assert.equal(currentItem([{ text: 'οδος', value: 'x' }], 'ΟΔΟΣ'), -1);
    assert.equal(currentItem([{ text: 'οδοσ', value: 'x' }], 'ΟΔΟΣ'), 0);
    assert.equal(currentItem([{ text: dotted, value: 'x' }], capital), -1);
    assert.equal(checkInput({ kind: 'list', items: items(['x', 'οδος']) }, 'ΟΔΟΣ', messages).error, messages.list);
    assert.equal(checkInput({ kind: 'list', items: items(['x', 'οδοσ']) }, 'ΟΔΟΣ', messages).error, null);
    assert.equal(checkInput({ kind: 'list', items: items(['x', dotted]) }, capital, messages).error, messages.list);
    assert.equal(filterItems(items(['x', 'οδος']), 'ΟΔΟΣ').length, 0);
    assert.equal(filterItems(items(['x', 'οδοσ']), 'ΟΔΟΣ').length, 1);
    assert.equal(filterItems(items(['x', dotted]), capital).length, 0);
});

test('cells follow rows and columns the app inserts or deletes', () => {
    assert.deepEqual(shiftCell({ r: 4, c: 1 }, { axis: 'row', index: 2, count: 1 }), { r: 5, c: 1 });
    assert.deepEqual(shiftCell({ r: 4, c: 1 }, { axis: 'row', index: 5, count: 2 }), { r: 4, c: 1 });
    assert.deepEqual(shiftCell({ r: 4, c: 1 }, { axis: 'row', index: 3, count: -1 }), { r: 3, c: 1 });
    assert.deepEqual(shiftCell({ r: 4, c: 1 }, { axis: 'row', index: 3, count: -2 }), { r: 3, c: 1, lost: true });
    assert.deepEqual(shiftCell({ r: 4, c: 3 }, { axis: 'col', index: 0, count: -2 }), { r: 4, c: 1 });
});

test('a range follows rows and columns the app inserts or deletes, keeping only the part that is left', () => {
    const range = { top: 4, left: 1, bottom: 6, right: 2 };
    assert.deepEqual(shiftRange(range, { axis: 'row', index: 1, count: 1 }), { top: 5, left: 1, bottom: 7, right: 2 });
    assert.deepEqual(shiftRange(range, { axis: 'row', index: 5, count: 2 }), { top: 4, left: 1, bottom: 8, right: 2 });
    assert.deepEqual(shiftRange(range, { axis: 'row', index: 5, count: -4 }), { top: 4, left: 1, bottom: 4, right: 2 });
    assert.deepEqual(shiftRange(range, { axis: 'row', index: 2, count: -3 }), { top: 2, left: 1, bottom: 3, right: 2 });
    assert.equal(shiftRange(range, { axis: 'row', index: 3, count: -6 }), null);
    assert.deepEqual(shiftRange(range, { axis: 'col', index: 0, count: 1 }), { top: 4, left: 2, bottom: 6, right: 3 });
});

test('the column where a Tab run started follows the columns the app inserts or deletes', () => {
    const at = { row: 1, col: 3, anchor: { r: 1, c: 3 }, extent: { r: 1, c: 3 }, tabStartCol: 1 };
    assert.equal(shiftSelection(at, [{ axis: 'col', index: 0, count: 2 }], 5, 8).tabStartCol, 3);
    assert.equal(shiftSelection(at, [{ axis: 'col', index: 2, count: 1 }], 5, 8).tabStartCol, 1);
    assert.equal(shiftSelection(at, [{ axis: 'col', index: 1, count: -1 }], 5, 8).tabStartCol, -1);
    assert.equal(shiftSelection(at, [{ axis: 'row', index: 0, count: 1 }], 5, 8).tabStartCol, 1);
    assert.equal(shiftSelection({ ...at, tabStartCol: 6 }, [], 5, 4).tabStartCol, -1);
    assert.equal(shiftSelection({ ...at, tabStartCol: -1 }, [{ axis: 'col', index: 0, count: 2 }], 5, 8).tabStartCol, -1);
});

test('a caret moved to another line never stops inside a surrogate pair', () => {
    const value = 'ab\n\u{20BB7}\u{20BB7}\nc';
    assert.equal(lineCaret(value, 1, false), 3);
    assert.equal(lineCaret(value, 2, false), 5);
    assert.equal(lineCaret(value, 9, true), 3);
    assert.equal(lineCaret(value, 5, true), 2);
    assert.equal(lineCaret(value, 0, true), 0);
    assert.equal(lineCaret(value, 8, false), 9);
});

test('the active cell of a deleted last row or column stays inside the sheet', () => {
    assert.deepEqual(
        shiftSelection({ row: 4, col: 1, anchor: { r: 4, c: 1 }, extent: { r: 4, c: 2 } }, [{ axis: 'row', index: 4, count: -1 }], 4, 3),
        { row: 3, col: 1, anchor: { r: 3, c: 1 }, extent: { r: 3, c: 2 }, lost: true, tabStartCol: -1 });
    assert.deepEqual(
        shiftSelection({ row: 1, col: 2, anchor: { r: 1, c: 2 }, extent: { r: 1, c: 2 } }, [{ axis: 'col', index: 2, count: -1 }], 5, 2),
        { row: 1, col: 1, anchor: { r: 1, c: 1 }, extent: { r: 1, c: 1 }, lost: true, tabStartCol: -1 });
    assert.deepEqual(
        shiftSelection({ row: 2, col: 0, anchor: { r: 2, c: 0 }, extent: { r: 2, c: 0 } }, [{ axis: 'row', index: 0, count: 1 }], 4, 3),
        { row: 3, col: 0, anchor: { r: 3, c: 0 }, extent: { r: 3, c: 0 }, lost: false, tabStartCol: -1 });
    assert.deepEqual(
        shiftSelection({ row: 6, col: 4, anchor: { r: 6, c: 4 }, extent: { r: 6, c: 4 } }, [], 3, 2),
        { row: 2, col: 1, anchor: { r: 2, c: 1 }, extent: { r: 2, c: 1 }, lost: true, tabStartCol: -1 });
});
