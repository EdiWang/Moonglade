import assert from 'node:assert/strict';
import test from 'node:test';
import { createSavingMixin } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.saving.mjs';
import { recoveryStore } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.recovery.mjs';

function memoryStorage() {
    const entries = new Map();
    return {
        get length() { return entries.size; },
        key: i => [...entries.keys()][i],
        getItem: key => entries.get(key) ?? null,
        setItem: (key, value) => entries.set(key, value),
        removeItem: key => entries.delete(key)
    };
}

const body = {
    title: '', editorContent: 'Unfinished', contentType: 'markdown',
    tags: 'post', selectedCatIds: [1], pendingTag: 'new', pendingCategory: '', version: null
};

test('recovery is isolated by site, account, document and tab, and expires after seven days', () => {
    const storage = memoryStorage();
    const tab = recoveryStore(storage, 'author', '/blog', 'a');
    tab.write(null, body, 10);
    const other = recoveryStore(storage, 'author', '/blog', 'b');
    assert.equal(other.find('post', 11), undefined);
    assert.equal(recoveryStore(storage, 'other', '/blog', 'a').find(null, 11), undefined);
    assert.equal(recoveryStore(storage, 'author', '/site', 'a').find(null, 11), undefined);
    assert.deepEqual(other.find(null, 11).body, body);
    tab.write(null, { ...body, title: 'Still typing' }, 12);
    other.clear();
    assert.equal(other.find(null, 13).body.title, 'Still typing');
    assert.equal(other.find(null, 12 + 7 * 86400000), undefined);
    assert.equal(storage.length, 0);
});

test('a first save moves later edits to the assigned id and does not erase a skipped copy', () => {
    const storage = memoryStorage();
    const first = recoveryStore(storage, 'me', '/', 'one');
    const second = recoveryStore(storage, 'me', '/', 'two');
    first.write(null, body);
    second.find(null);
    second.skip();
    second.write(null, body);
    second.write('assigned', { ...body, title: 'Later' });
    assert.equal(storage.length, 2);
    second.clear();
    assert.equal(storage.length, 1);
    assert.deepEqual(second.find(null).body, body);
    second.clear();
    assert.equal(storage.length, 0);
});

function makeEditor(t) {
    t.mock.timers.enable({ apis: ['Date', 'setTimeout'], now: 100 });
    globalThis.window = new EventTarget();
    globalThis.document = new EventTarget();
    t.after(() => {
        delete globalThis.window;
        delete globalThis.document;
    });
    const calls = [];
    const editor = {
        ...createSavingMixin(),
        formData: { postStatus: 'Draft', title: '' },
        postId: 'saved',
        lastSavedSnapshot: '',
        isScheduledPost() { return !!this.formData.scheduledPublishTimeUtc; },
        hasUnsavedChanges() { return this.formData.title !== this.lastSavedSnapshot; },
        createPostSnapshot() { return this.formData.title; },
        savePost(action) { calls.push([action, this.formData.title]); },
        $watch() {}
    };
    editor.setupAutoSave();
    function type(title) {
        editor.formData.title = title;
        editor.changed();
    }
    return { editor, calls, type, tick: ms => t.mock.timers.tick(ms) };
}

test('draft saves after four idle seconds, with a thirty second upper bound during typing', t => {
    const { editor, calls, type, tick } = makeEditor(t);
    tick(60000);
    type('A');
    tick(3000);
    type('B');
    tick(3999);
    assert.deepEqual(calls, []);
    tick(1);
    assert.deepEqual(calls, [['autoSave', 'B']]);
    editor.beginSave();
    editor.lastSavedSnapshot = 'B';
    editor.finishSave(true);
    for (let i = 0; i < 10; i++) {
        type(String(i));
        tick(3000);
    }
    assert.deepEqual(calls[1], ['autoSave', '9']);
});

test('undo, published posts, scheduled posts, conflicts and disabled autosave cancel pending saves', t => {
    const { editor, calls, type, tick } = makeEditor(t);
    type('A');
    type('');
    tick(10000);
    editor.formData.postStatus = 'Published';
    type('B');
    tick(10000);
    editor.formData.postStatus = 'Draft';
    editor.formData.scheduledPublishTimeUtc = '2030-01-01T00:00:00Z';
    type('C');
    tick(10000);
    editor.formData.scheduledPublishTimeUtc = null;
    editor.autoEnabled = false;
    type('D');
    tick(10000);
    editor.autoEnabled = true;
    editor.failedSave('autoSave', { status: 409 });
    type('E');
    tick(60000);
    assert.equal(editor.conflict, true);
    assert.deepEqual(calls, []);
});

test('a queued save uses the latest input without overlapping the running request', t => {
    const { editor, calls, type, tick } = makeEditor(t);
    type('First');
    editor.beginSave();
    type('Second');
    editor.queueSave('save');
    editor.queueSave('save');
    tick(60000);
    assert.deepEqual(calls, []);
    editor.lastSavedSnapshot = 'First';
    editor.finishSave(true);
    assert.deepEqual(calls, [['save', 'Second']]);
});

test('transient failures back off and stop after three retries, and first creation is never replayed automatically', t => {
    const { editor, calls, type, tick } = makeEditor(t);
    type('Text');
    for (const delay of [5000, 10000, 20000, 60000]) {
        editor.beginSave();
        editor.failedSave('autoSave', { status: 503 });
        editor.finishSave(false);
        tick(delay);
    }
    assert.equal(calls.length, 3);
    editor.finishSave(true);
    editor.postId = null;
    editor.beginSave();
    editor.failedSave('autoSave', new TypeError());
    editor.finishSave(false);
    tick(60000);
    assert.equal(calls.length, 3);
});
