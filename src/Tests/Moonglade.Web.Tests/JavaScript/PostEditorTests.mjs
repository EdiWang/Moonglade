import assert from 'node:assert/strict';
import test from 'node:test';
import { registerHooks } from 'node:module';
import { previewPostUrl } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.properties.mjs';
import { estimateWordCount } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.stats.mjs';
import { createEditorMixin, searchPublishedLinks, sourceForEditorValue } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.editor.mjs';
import { createFormMixin } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.form.mjs';
import { publishIssues } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.checks.mjs';
import { createScheduleMixin, validPublishTime } from '../../../Moonglade.Web/wwwroot/js/app/admin.editpost.schedule.mjs';

test('published post lookup forwards cancellation and builds UTC site paths', async t => {
    const signal = new AbortController().signal;
    t.mock.method(globalThis, 'fetch', async (url, options) => {
        assert.equal(url, '/api/post/quick-open?publishedOnly=true&search=cloud%20%26%20tools');
        assert.equal(options.signal, signal);
        return Response.json([{ title: 'Cloud', slug: 'cloud', pubDateUtc: '2026-03-01T23:00:00Z' }]);
    });
    assert.deepEqual(await searchPublishedLinks('cloud & tools', signal), [{ text: 'Cloud', url: '/post/2026/3/1/cloud' }]);
});

const ready = {
    title: 'Example', slug: 'example', editorContent: 'Hello', contentType: 'markdown',
    author: '', languageCode: 'en-US', abstract: 'Summary'
};

test('publish checks collect every blocking field and keep optional items separate', () => {
    assert.deepEqual(publishIssues(ready, [], []), { errors: [], suggestions: ['categories', 'noTags'] });
    const invalid = {
        ...ready, title: ' ', abstract: '', slug: 'UPPER', editorContent: '<p>&nbsp;<br></p>', contentType: 'html',
        author: 'x'.repeat(65), languageCode: ''
    };
    assert.deepEqual(publishIssues(invalid, ['x'.repeat(33)], [1]), {
        errors: ['title', 'body', 'abstract', 'slug', 'author', 'language', 'tags'], suggestions: []
    });
    assert.deepEqual(publishIssues({ ...ready, contentType: 'html', editorContent: '<img src="/x">' },
        ['C#', '开发'], [1]), { errors: [], suggestions: [] });
});

test('publish checks reject leading but allow internal slug hyphens', () => {
    const errors = slug => publishIssues({ ...ready, slug }, [], []).errors;
    for (const slug of ['', '-', '-post', '--post', 'a'.repeat(129)])
        assert.deepEqual(errors(slug), ['slug'], slug);
    for (const slug of ['a', '1-post', 'a'.repeat(128)])
        assert.deepEqual(errors(slug), [], slug);
});

test('publish time must be a real, unambiguous future local minute', () => {
    const now = new Date('2030-01-01T10:00');
    for (const time of ['', '2030-01-01T10:00', '2030-02-30T10:00', '2029-12-31T13:45'])
        assert.equal(validPublishTime(time, now), false);
    assert.equal(validPublishTime('2030-01-01T10:01', now), true);
});

test('scheduling rejects both skipped and repeated wall times at daylight saving transitions', t => {
    const zone = process.env.TZ;
    t.after(() => {
        if (zone === undefined) delete process.env.TZ;
        else process.env.TZ = zone;
    });
    process.env.TZ = 'America/New_York';
    const now = new Date('2030-01-01T00:00');
    assert.equal(validPublishTime('2030-03-10T02:30', now), false);
    assert.equal(validPublishTime('2030-11-03T01:30', now), false);
    assert.equal(validPublishTime('2030-11-03T02:30', now), true);
});

test('failed publish and field navigation preserve choices until explicit cancel', async t => {
    globalThis.document = { getElementById: () => ({ dataset: { locale: 'en-US' } }) };
    t.after(() => { delete globalThis.document; });
    const calls = [];
    const editor = {
        ...createScheduleMixin(async () => ({ posts: [] })),
        formData: { ...ready, feedIncluded: true },
        tagInput: { values: [], commit() {} }, categoryInput: { values: [], commit() {} },
        $refs: { publishPanel: { showModal() {}, close() {} }, publishBody: {} },
        syncEditorContent() {}, hasUnsavedChanges: () => false, getString: key => key,
        savePost(action) { calls.push(action); this.publishError = 'failed'; }
    };
    t.after(() => editor.closePublishPanel());
    const options = () => [editor.enableSchedule, editor.publishTime, editor.publishFeedIncluded];
    editor.openPublishPanel();
    editor.selectTiming(true);
    editor.publishTime = '2001-01-01T09:00';
    await editor.submitPublish();
    assert.deepEqual(calls, []);
    editor.adjustTime(3);
    const selected = editor.publishTime;
    editor.publishFeedIncluded = false;
    await editor.submitPublish();
    assert.deepEqual(calls, ['publish']);
    editor.closePublishPanel();
    editor.openPublishPanel();
    assert.deepEqual(options(), [true, selected, false]);
    editor.closePublishPanel(true);
    editor.openPublishPanel();
    assert.deepEqual(options(), [false, '', true]);
});

test('cancel requires confirmation and a clean editor, sends both versions and stops on conflict', async () => {
    const calls = [];
    const editor = {
        ...createScheduleMixin(async (...args) => { calls.push(args); throw { status: 409 }; }),
        formData: { scheduledPublishTimeUtc: '2030-02-01T11:00:00Z', lastModifiedUtc: 'version' },
        postId: 'p', syncEditorContent() {}, hasUnsavedChanges() { return this.dirty; },
        $refs: { publishPanel: { close() {} } }
    };
    await editor.cancelSchedule();
    editor.confirmingCancel = true;
    editor.dirty = true;
    await editor.cancelSchedule();
    assert.equal(calls.length, 0);
    editor.dirty = false;
    await editor.cancelSchedule();
    assert.equal(editor.conflict, true);
    assert.deepEqual(calls, [['/api/schedule/p/cancel', 'PUT', {
        expectedScheduleUtc: '2030-02-01T11:00:00Z', expectedModifiedUtc: 'version'
    }, { includeStatus: true }]]);
});

async function loadEditorFactory(t, fetch, onError = e => { throw e; }) {
    globalThis.editorTest = { fetch, onError };
    const stubs = new Map([
        ['./alpine-init.mjs', 'export const Alpine = { data: (_, factory) => globalThis.editorTest.create = factory };'],
        ['./httpService.mjs', 'export const fetch2 = (...args) => globalThis.editorTest.fetch(...args);'],
        ['./toastService.mjs', 'export function success() {} export const error = e => globalThis.editorTest.onError(e);'],
        ['./admin.editor.module.mjs', 'export function keepAlive() {}'],
        ['./adminModal.mjs', 'export function showConfirmModal() {} export function hideConfirmModal() {} export function escapeHtml() {}'],
        ['./admin.editpost.slug.mjs', 'export function createSlugMixin() { return {}; }'],
        ['./admin.editpost.editor.mjs', 'export const createEditorMixin = () => ({ syncEditorContent() {} });'],
        ['./admin.tag-input.mjs', 'export const createTagInput = () => ({ values: [], text: "", commit() {} }); export async function loadTagNames() { return []; }']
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
    await import(`../../../Moonglade.Web/wwwroot/js/app/admin.editpost.mjs?test=${encodeURIComponent(t.name)}`);
    return globalThis.editorTest.create;
}

test('unavailable categories stop editor initialization and writes', async t => {
    globalThis.window = { location: { pathname: '/admin/post/edit/post' } };
    t.after(() => { delete globalThis.window; });
    const calls = [];
    let response;
    const create = await loadEditorFactory(t, async (url, method) => {
        calls.push([url, method]);
        if (response instanceof Error) throw response;
        return response;
    }, () => {});
    for (response of [new Error('offline'), null, {}, { categories: {} }]) {
        calls.length = 0;
        const editor = Object.assign(create(), {
            getString: key => key, editorReady: true, validatePostForm: () => true,
            prepareRecovery() { calls.push('recovery'); },
            $nextTick() { calls.push('editor startup'); }
        });
        await editor.init();
        assert.equal(editor.loadFailed, true);
        assert.equal(editor.isLoading, true);
        await editor.savePost('save');
        await editor.savePost('publish');
        assert.deepEqual(calls, [['/api/post/meta', 'GET']]);
    }
});

test('empty categories allow editor initialization', async t => {
    globalThis.window = { location: { pathname: '/admin/post/edit' } };
    t.after(() => { delete globalThis.window; });
    const create = await loadEditorFactory(t, async () => ({ categories: [], defaultAuthor: 'Ada' }));
    const steps = [];
    const editor = Object.assign(create(), {
        prepareRecovery() { steps.push('recovery'); },
        $nextTick() { steps.push('editor startup'); }
    });
    await editor.init();
    assert.equal(editor.loadFailed, false);
    assert.equal(editor.isLoading, false);
    assert.equal(editor.formData.author, 'Ada');
    assert.deepEqual(editor.categoryInput.options, []);
    assert.deepEqual(steps, ['recovery', 'editor startup']);
});

test('editor keeps current status separate from save schedule and publish actions', async t => {
    const calls = [];
    const create = await loadEditorFactory(t, (url, method, payload) => {
        calls.push([url, method, payload.postStatus, payload.action, payload.scheduledPublishLocalTime]);
        return { postId: 'post' };
    });
    const editor = Object.assign(create(), {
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
    const base = 'https://example.org/blog/post/';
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
