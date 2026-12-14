import assert from 'node:assert/strict';
import test from 'node:test';
import { createFormMixin } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.form.mjs';
import { createScheduleMixin } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.schedule.mjs';

test('failed publish keeps pending options for retry and dismissal restores saved options', t => {
    const modal = { show() {}, hide() {} };
    let valid = false;
    const dialog = { querySelector: () => ({ reportValidity: () => valid }) };
    globalThis.document = { getElementById: () => dialog };
    globalThis.bootstrap = { Modal: { getInstance: () => modal, getOrCreateInstance: () => modal } };
    t.after(() => {
        delete globalThis.document;
        delete globalThis.bootstrap;
    });

    for (const status of ['Draft', 'Scheduled']) {
        const saved = status === 'Scheduled' ? '2030-02-01T11:00' : '';
        const calls = [];
        const editor = {
            ...createScheduleMixin(),
            formData: { postStatus: status, scheduledPublishLocalTime: saved, feedIncluded: true },
            savePost(action) { calls.push(action); }
        };
        const options = () => [editor.enableSchedule, editor.publishTime, editor.publishFeedIncluded];
        editor.openPublishModal();
        editor.enableSchedule = true;
        editor.publishTime = '2030-03-01T09:00';
        editor.publishFeedIncluded = false;
        valid = false;
        editor.submitPublish();
        assert.deepEqual(calls, []);
        valid = true;
        editor.submitPublish();
        editor.submitPublish();
        assert.deepEqual(calls, ['publish']);
        editor.openPublishModal();
        assert.deepEqual(options(), [true, '2030-03-01T09:00', false]);
        editor.openPublishModal();
        assert.deepEqual(options(), [status === 'Scheduled', saved, true]);
    }
});

test('only draft submissions write directly and preview intent belongs to its submitter', () => {
    const calls = [];
    const editor = {
        ...createFormMixin(),
        isDraftPost: () => false,
        savePost: action => calls.push(['save', action]),
        confirmUpdate: action => calls.push(['confirm', action])
    };
    editor.handleSubmit({ submitter: { id: 'btn-preview' } });
    editor.handleSubmit({ submitter: { id: 'btn-save' } });
    editor.isSaving = true;
    editor.handleSubmit();
    editor.isSaving = false;
    editor.isDraftPost = () => true;
    editor.handleSubmit();
    assert.deepEqual(calls, [['confirm', 'preview'], ['confirm', 'save'], ['save', 'save']]);
});

test('save shortcuts respect open dialogs, composition and held keys', t => {
    const keyboard = new EventTarget();
    let dialogOpen = false;
    globalThis.window = keyboard;
    globalThis.document = { querySelector: () => dialogOpen };
    t.after(() => {
        delete globalThis.window;
        delete globalThis.document;
    });
    const calls = [];
    const editor = {
        ...createFormMixin(),
        isDraftPost: () => false,
        confirmUpdate: action => calls.push(action)
    };
    editor.setupKeyboardShortcuts();
    const press = keys => {
        const event = Object.assign(new Event('keydown', { cancelable: true }), { key: 's', ...keys });
        keyboard.dispatchEvent(event);
        assert.ok(event.defaultPrevented);
    };
    press({ ctrlKey: true });
    press({ metaKey: true });
    press({ ctrlKey: true, repeat: true });
    press({ metaKey: true, isComposing: true });
    dialogOpen = true;
    press({ ctrlKey: true });
    assert.deepEqual(calls, ['save', 'save']);
});
