import assert from 'node:assert/strict';
import test from 'node:test';
import { createTagInput } from '../../../Moonglade.Web/wwwroot/js/app/admin.tag-input.mjs';

test('categories preserve numeric IDs for identical names with commas', () => {
    const field = createTagInput(true);
    const options = [100, 101].map(id => ({ id, displayName: 'Windows, Development' }));
    field.reset(['101', 100], options);
    assert.deepEqual(field.values, [101, 100]);
    field.remove(1);
    field.open = true;
    field.text = 'dev win';
    assert.deepEqual(field.matches, [options[0]]);
    field.text = 'unknown';
    field.commit();
    assert.deepEqual(field.values, [101]);
    field.text = 'Windows, Development';
    field.commit();
    assert.deepEqual(field.values, [101, 100]);
});

test('paste trims tags, deduplicates and keeps existing spelling', () => {
    const field = createTagInput();
    field.reset(['C#'], ['ASP.NET']);
    field.change({ target: { value: ' C#,asp.net, C++, 编程, CSS 3,css 3,,' }, inputType: 'insertFromPaste' });
    assert.deepEqual(field.values, ['C#', 'ASP.NET', 'C++', '编程', 'CSS 3']);
    assert.equal(field.text, '');
});

test('reset retains legacy tags but restores the limit for the next post', () => {
    const field = createTagInput();
    const old = Array.from({ length: 12 }, (_, i) => `tag${i}`);
    field.reset(old);
    field.text = 'extra';
    field.commit();
    assert.deepEqual(field.values, old);
    field.remove(0);
    field.text = 'replacement';
    field.commit();
    assert.deepEqual(field.values, [...old.slice(1), 'replacement']);
    field.text = 'pending';
    field.reset([]);
    assert.equal(field.text, '');
    field.text = old.join(',');
    field.commit();
    assert.deepEqual(field.values, old.slice(0, 10));
});

test('editing replaces in place and escape restores the original', () => {
    const field = createTagInput();
    field.reset(['one', 'two']);
    field.editing = 0;
    field.text = 'changed';
    field.keydown({ key: 'Escape', preventDefault() {}, stopPropagation() {} });
    assert.deepEqual(field.values, ['one', 'two']);
    field.editing = 0;
    field.text = 'updated';
    field.commit();
    assert.deepEqual(field.values, ['updated', 'two']);
});

test('Tab selects the first filtered suggestion and keeps focus', () => {
    const field = createTagInput();
    field.reset(['Azure'], ['Azure', 'C#', 'Azure Storage', 'Azure SQL']);
    field.change({ target: { value: 'azu' } });
    let prevented = false;
    field.keydown({ key: 'Tab', preventDefault() { prevented = true; } });
    assert.deepEqual(field.values, ['Azure', 'Azure Storage']);
    assert.equal(field.text, '');
    assert.equal(prevented, true);
    field.keydown({ key: 'Tab' });
    assert.deepEqual(field.values, ['Azure', 'Azure Storage']);
});

test('Tab respects category navigation and leaves unmatched input free', () => {
    const field = createTagInput(true);
    field.reset([], [{ id: 1, displayName: 'Web' }, { id: 2, displayName: 'Web API' }]);
    field.change({ target: { value: 'web' } });
    field.active = 1;
    field.keydown({ key: 'Tab', preventDefault() {} });
    assert.deepEqual(field.values, [2]);
    field.change({ target: { value: 'other' } });
    field.keydown({ key: 'Tab' });
    assert.deepEqual(field.values, [2]);
});

test('composition does not commit a partial tag on enter', () => {
    const field = createTagInput();
    field.composing = true;
    field.change({ target: { value: 'bian' } });
    field.keydown({ key: 'Enter' });
    assert.deepEqual(field.values, []);
    assert.equal(field.text, 'bian');
    field.composing = false;
    field.change({ target: { value: '编程' } });
    field.keydown({ key: 'Enter', preventDefault() {} });
    assert.deepEqual(field.values, ['编程']);
});
