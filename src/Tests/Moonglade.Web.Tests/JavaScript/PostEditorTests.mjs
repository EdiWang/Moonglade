import assert from 'node:assert/strict';
import test from 'node:test';
import { registerHooks } from 'node:module';
import { previewPostUrl } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.properties.mjs';
import { estimateWordCount } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.stats.mjs';
import { createEditorMixin, searchPublishedLinks, sourceForEditorValue } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.editor.mjs';
import { createFormMixin } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.form.mjs';
import { createScheduleMixin } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.schedule.mjs';

test('published post lookup forwards cancellation and builds UTC site paths', async t => {
    const signal = new AbortController().signal;
    t.mock.method(globalThis, 'fetch', async (url, options) => {
        assert.equal(url, '/api/post/quick-open?publishedOnly=true&search=cloud%20%26%20tools');
        assert.equal(options.signal, signal);
        return Response.json([{ title: 'Cloud', slug: 'cloud', pubDateUtc: '2026-03-01T23:00:00Z' }]);
    });
    assert.deepEqual(await searchPublishedLinks('cloud & tools', signal), [{ text: 'Cloud', url: '/Post/2026/3/1/cloud' }]);
});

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

    for (const saved of ['', '2030-02-01T11:00']) {
        const calls = [];
        const editor = {
            ...createScheduleMixin(),
            formData: { postStatus: 'Draft', scheduledPublishLocalTime: saved, feedIncluded: true },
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
        assert.deepEqual(options(), [!!saved, saved, true]);
    }
});

test('editor keeps current status separate from save schedule and publish actions', async t => {
    const calls = [];
    globalThis.editorTest = {
        fetch(url, method, payload) {
            calls.push([url, method, payload.postStatus, payload.action, payload.scheduledPublishLocalTime]);
            return { postId: 'post' };
        }
    };
    const stubs = new Map([
        ['./alpine-init.mjs', 'export const Alpine = { data: (_, factory) => globalThis.editorTest.create = factory };'],
        ['./httpService.mjs', 'export const fetch2 = globalThis.editorTest.fetch;'],
        ['./toastService.mjs', 'export function success() {} export function error(e) { throw e; }'],
        ['./admin.editor.module.mjs', 'export function keepAlive() {}'],
        ['./adminModal.mjs', 'export function showConfirmModal() {} export function hideConfirmModal() {} export function escapeHtml() {}'],
        ['./admin.editpost.slug.mjs', 'export function createSlugMixin() { return {}; }'],
        ['./admin.editpost.editor.mjs', 'export const createEditorMixin = () => ({ syncEditorContent() {} });'],
        ['./admin.tag-input.mjs', 'export const createTagInput = () => ({ values: [], text: "", commit() {} }); export function loadTagNames() {}']
    ]);
    const hooks = registerHooks({
        resolve(specifier, context, next) {
            const source = stubs.get(specifier.split('?')[0]);
            return source ? { url: `data:text/javascript,${encodeURIComponent(source)}`, shortCircuit: true } : next(specifier, context);
        }
    });
    t.after(() => {
        hooks.deregister();
        delete globalThis.editorTest;
    });
    await import('../../../Moonglade.Web/wwwroot/js/app/admin.editpost.mjs');
    const editor = Object.assign(globalThis.editorTest.create(), {
        postId: 'post', isLoading: false, editorReady: true, validatePostForm: () => true, getString: key => key,
        updateScheduleInfo() {}, syncAutoSaveAvailability() {}
    });
    editor.formData.postId = 'post';
    assert.equal(editor.isDraftPost(), true);
    await editor.savePost('save');
    editor.formData.scheduledPublishTimeUtc = '2030-01-01T10:00:00Z';
    assert.equal(editor.isDraftPost(), false);
    editor.formData.title = 'Unsaved title';
    await editor.savePost('autoSave');
    editor.enableSchedule = true;
    editor.publishTime = '2030-03-01T09:00';
    await editor.savePost('publish');
    assert.equal(editor.formData.postStatus, 'Draft');
    assert.equal(editor.formData.scheduledPublishTimeUtc, null);
    assert.equal(editor.isScheduledPost(), true);
    assert.equal(editor.isDraftPost(), false);
    editor.enableSchedule = false;
    await editor.savePost('publish');
    assert.equal(editor.isScheduledPost(), false);
    assert.equal(editor.formData.postStatus, 'Published');
    await editor.savePost('save');
    assert.deepEqual(calls, [
        ['/api/post/createoredit', 'POST', 'Draft', 'Save', undefined],
        ['/api/post/createoredit', 'POST', 'Draft', 'Schedule', '2030-03-01T09:00'],
        ['/api/post/createoredit', 'POST', 'Draft', 'Publish', null],
        ['/api/post/createoredit', 'POST', 'Published', 'Save', undefined]
    ]);
});

test('preview captures live source and selected metadata independently of save and publication state', () => {
    for (const postStatus of ['Draft', 'Published']) {
        const fields = new FormData();
        const editor = {
            ...createFormMixin(),
            formData: {
                title: '', author: 'Alex', languageCode: 'en-US', editorContent: 'Older text', contentType: 'markdown',
                featured: true, isOutdated: false, containsAiAssistedContent: true,
                postStatus, postId: 'id', scheduledPublishTimeUtc: '2030-03-02T10:00:00Z', lastModifiedUtc: 'version'
            },
            syncEditorContent() { this.formData.editorContent = 'Current **text**'; },
            categoryInput: { selected: [{ displayName: 'Travel' }] },
            tagInput: { values: ['A', 'B'], text: 'Uncommitted' },
            isSaving: true, conflict: true
        };
        editor.fillPreview(fields);
        editor.formData.editorContent = 'Later edit';
        assert.equal(fields.get('editorContent'), 'Current **text**');
        assert.equal(fields.get('featured'), 'true');
        assert.deepEqual(fields.getAll('categories'), ['Travel']);
        assert.deepEqual(fields.getAll('tags'), ['A', 'B']);
        assert.equal(editor.tagInput.text, 'Uncommitted');
        assert.equal(fields.has('postId'), false);
        assert.equal(fields.has('scheduledPublishTimeUtc'), false);
        assert.equal(fields.has('lastModifiedUtc'), false);
    }
});

test('only ordinary drafts bypass update confirmation', () => {
    const calls = [];
    const editor = {
        ...createFormMixin(),
        isDraftPost: () => false,
        savePost: action => calls.push(action),
        confirmUpdate: () => calls.push('confirm')
    };
    editor.handleSubmit();
    editor.isSaving = true;
    editor.handleSubmit();
    editor.isSaving = false;
    editor.isDraftPost = () => true;
    editor.handleSubmit();
    assert.deepEqual(calls, ['confirm', 'save']);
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
        confirmUpdate: () => calls.push('confirm')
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
    assert.deepEqual(calls, ['confirm', 'confirm']);
});

test('editor estimates mixed-language prose without counting Markdown destinations or code', () => {
    const content = [
        '## 中文 かな Hello world',
        "Don't [count this](https://example.org) ![alt](photo.png) `inline code`",
        '~~~js', 'let x = 1;', '~~~', '```', 'unfinished code'
    ].join('\n');
    assert.equal(estimateWordCount(content, 'markdown'), 9);
});

test('editor counts HTML prose without scripts, markup, or code', () => {
    const content = '<p>hel<b>lo</b>&nbsp;world</p><pre>skip this</pre><script>skip()</script><p>你好</p>';
    assert.equal(estimateWordCount(content, 'html'), 4);
    assert.equal(estimateWordCount('', 'html'), 0);
});

test('permalink preview uses original publication, schedule or current UTC day under the site path', () => {
    const base = 'https://example.org/blog/Post/';
    const scheduled = '2027-01-03T23:59:00Z';
    assert.equal(previewPostUrl(base, 'post', '2025-03-02T00:10:00Z', scheduled), base + '2025/3/2/post');
    assert.equal(previewPostUrl(base, 'post', null, scheduled), base + '2027/1/3/post');
    assert.equal(previewPostUrl(base, 'post', null, null, new Date('2026-01-02T03:00:00+08:00')), base + '2026/1/1/post');
    assert.equal(previewPostUrl(base, '../invalid', null, scheduled), '');
});

test('format changes require a new, empty post and an idle editor', async () => {
    const editor = {
        ...createEditorMixin(),
        editorReady: true,
        formData: { contentType: 'markdown', editorContent: '' }
    };
    assert.ok(editor.canSwitchFormat());
    for (const state of [{ postId: 'saved' }, { pendingUploads: 1 }, { composingBody: true }, { isSaving: true }, { editorReady: false }]) {
        assert.equal(editor.canSwitchFormat.call({ ...editor, ...state }), false);
    }
    for (const body of [' ', '\n', '## Heading', '<img src="image.png">', '```\ncode\n```']) {
        editor.formData.editorContent = body;
        assert.equal(editor.canSwitchFormat(), false);
    }

    // The editor can contain input that has not reached its debounced change handler.
    editor.formData.editorContent = '';
    editor.syncEditorContent = () => editor.formData.editorContent = 'just typed';
    await editor.switchEditor();
    assert.equal(editor.formData.contentType, 'markdown');
    assert.equal(editor.formData.editorContent, 'just typed');
});

test('metadata-only edits keep original HTML and line endings, including after undo', () => {
    for (const [source, normalized] of [
        ['<P data-id="old">A &amp; B</P>', '<p>A &amp; B</p>'],
        ['# Title\r\n\r\nLine 2', '# Title\n\nLine 2'],
        ['', '<p></p>']
    ]) {
        assert.equal(sourceForEditorValue(source, normalized, normalized), source);
        assert.equal(sourceForEditorValue(source, normalized, 'edited'), 'edited');
        assert.equal(sourceForEditorValue(source, normalized, normalized), source);
    }
});
