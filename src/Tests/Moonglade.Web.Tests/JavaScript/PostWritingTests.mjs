import assert from 'node:assert/strict';
import test from 'node:test';
import { createWritingMixin, currentHeading, defaults, outlineRows, preferences }
    from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.writing.mjs';

const sections = [2, 3, 5, 3, 2, 3].map((level, index) => ({ level, position: index * 10, text: 'Repeated' }));

test('the post title supplies H1, gaps warn and nesting follows actual ancestors', () => {
    const rows = outlineRows(sections, []);
    assert.deepEqual(rows.map(row => row.depth), [0, 1, 2, 1, 0, 1]);
    assert.deepEqual(rows.filter(row => row.skipped).map(row => row.index), [2]);
    assert.deepEqual(rows.filter(row => row.branch).map(row => row.index), [0, 1, 4]);
    assert.equal(currentHeading(rows, -1), -1);
    assert.equal(currentHeading(rows, 45), 4);
    assert.equal(currentHeading(rows, Infinity), 5);
});

test('a collapsed ancestor represents the current location and retains nested folds', () => {
    const outer = outlineRows(sections, [0, 1]);
    assert.deepEqual(outer.filter(row => row.hiddenBy === null).map(row => row.index), [0, 4, 5]);
    assert.equal(currentHeading(outer, 20), 0);
    assert.equal(currentHeading(outlineRows(sections, [1]), 20), 1);
    assert.equal(currentHeading(outlineRows(sections, []), 20), 2);
});

test('preferences reject unexpected CSS values and keep valid switches', () => {
    assert.deepEqual(preferences(null), defaults);
    assert.deepEqual(preferences({ width: '100vw', size: 0, spacing: 2, wrap: false, numbers: 'no', outline: true }),
        { ...defaults, spacing: 2, wrap: false, outline: true });
});

test('focus temporarily switches views without writing a new layout preference', () => {
    const editor = {
        ...createWritingMixin(), viewMode: 'split', splitOutline: true, propertiesOpen: true,
        $nextTick: callback => callback(), focusEditor() {}, refreshOutline() {},
        setView(mode, temporary) { assert.equal(temporary, true); this.viewMode = mode; }
    };
    editor.toggleFocus();
    assert.equal(editor.viewMode, 'edit');
    assert.equal(editor.outlineVisible(), false);
    assert.equal(editor.propertiesOpen, false);
    editor.toggleFocus();
    assert.equal(editor.viewMode, 'split');
    assert.equal(editor.outlineVisible(), true);
    assert.equal(editor.propertiesOpen, true);
});
