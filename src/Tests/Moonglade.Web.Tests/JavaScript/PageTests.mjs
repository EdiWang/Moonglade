import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import { after, beforeEach, test } from 'node:test';

const app = new URL('../../../Moonglade.Web/wwwroot/js/app/', import.meta.url);
const stubs = new Map([
    ['./alpine-init.mjs', 'export const Alpine = { data: (name, factory) => globalThis.pageTest[name] = factory };'],
    ['./httpService.mjs?v=1500', 'export const fetch2 = (...args) => globalThis.pageTest.fetch(...args);'],
    ['./toastService.mjs', 'export function success() {} export const error = e => globalThis.pageTest.errors.push(e);'],
    ['./utils.module.mjs', 'export const getLocalizedString = key => key; export function formatDateString() {} export function parseUtcDate() {}'],
    ['./admin.undo.mjs', 'export function showUndoToast() {}'],
    ['./adminModal.mjs', 'export function showConfirmModal() {} export function hideConfirmModal() {} export function escapeHtml() {}'],
    ['/_content/Moonglade.Editor.StaticAssets/moonglade-editor/moonglade-editor.code.js', 'export function createMoongladeCodeEditor() {}']
]);

const globals = ['pageTest', 'document', 'location', 'history'];
const previous = globals.map(key => [key, Object.getOwnPropertyDescriptor(globalThis, key)]);
after(() => {
    for (const [key, descriptor] of previous) {
        if (descriptor) Object.defineProperty(globalThis, key, descriptor);
        else delete globalThis[key];
    }
});
const bridge = globalThis.pageTest = {};
globalThis.document = { documentElement: { lang: 'en' } };
const hooks = registerHooks({
    resolve(specifier, context, nextResolve) {
        if (context.parentURL?.startsWith(app.href) && stubs.has(specifier))
            return { url: `data:text/javascript,${encodeURIComponent(stubs.get(specifier))}`, shortCircuit: true };
        return nextResolve(specifier, context);
    }
});
try {
    await import(new URL('admin.blogpage.mjs', app));
    await import(new URL('admin.editpage.mjs', app));
} finally {
    hooks.deregister();
}

beforeEach(() => {
    bridge.errors = [];
    bridge.fetch = url => assert.fail(`Unexpected request: ${url}`);
    globalThis.location = { origin: 'https://example.org', pathname: '/admin/page', hash: '' };
    globalThis.history = { replaceState() {} };
});

function editor() {
    const model = bridge.pageEditor();
    model.$refs = {
        editorForm: { reportValidity: () => true },
        siteDialog: { open: false, showModal() { this.open = true; } }
    };
    return model;
}

function preview(body, type = 'text/html; charset=utf-8', redirected = false) {
    return { redirected, headers: new Headers({ 'content-type': type }), text: async () => body };
}

test('quick edit opens properties from the list and keeps edits on reselection', () => {
    const manager = bridge.pageManager();
    const page = { id: 'one', slug: 'one', title: 'About', metaDescription: 'Info', hideSidebar: true };
    manager.pages = [page];
    manager.savePanePreferences = () => {};
    manager.inspect(page);
    assert.equal(manager.paneTab, 'properties');
    assert.deepEqual(manager.properties, { title: 'About', metaDescription: 'Info', hideSidebar: true });
    manager.properties.title = 'About us';
    manager.inspect(page);
    assert.equal(manager.properties.title, 'About us');
    manager.resetProperties();
    manager.switchTab('usage');
    assert.equal(manager.listQuery, '?page=one&tab=usage');
    manager.inspect(page);
    assert.equal(manager.paneTab, 'properties');
    assert.deepEqual(bridge.errors, []);
});

test('latest list refresh wins', async () => {
    const manager = bridge.pageManager();
    const first = Promise.withResolvers();
    bridge.fetch = () => first.promise;
    const pending = manager.loadPages();
    bridge.fetch = () => [{ id: 'two', slug: 'new' }];
    await manager.loadPages();
    first.resolve([{ id: 'one', slug: 'old' }]);
    await pending;
    assert.deepEqual(manager.pages.map(page => page.id), ['two']);
    assert.deepEqual(bridge.errors, []);
});

for (const [reason, response] of [
    ['redirect', preview('Sign in', 'text/html', true)],
    ['non-HTML', preview('{}', 'application/json')],
    ['empty HTML', preview('   ')]
]) {
    test(`editor preview rejects ${reason}`, async () => {
        bridge.fetch = () => response;
        const model = editor();
        await model.previewSite();
        assert.equal(model.siteHtml, '');
        assert.equal(model.$refs.siteDialog.open, false);
        assert.equal(model.previewing, false);
        assert.deepEqual(bridge.errors, ['previewError']);
    });
}

test('editor opens an HTML preview', async () => {
    const model = editor();
    bridge.fetch = () => preview('<p>Draft</p>', 'Text/HTML; charset=UTF-8');
    await model.previewSite();
    assert.equal(model.siteHtml, '<p>Draft</p>');
    assert.equal(model.$refs.siteDialog.open, true);
    assert.deepEqual(bridge.errors, []);
});

test('duplicate keeps listQuery', async () => {
    const manager = bridge.pageManager();
    manager.search = 'a & b';
    manager.status = 'published';
    manager.sort = 'za';
    manager.selectedPage = { id: 'original' };
    manager.paneTab = 'properties';
    bridge.fetch = () => ({ pageId: 'copy' });
    let destination;
    location.assign = url => { destination = url; };
    await manager.duplicate(manager.selectedPage);
    assert.equal(destination, '/admin/page/edit/copy?q=a+%26+b&status=published&sort=za&page=original&tab=properties');
});

test('refresh preserves quick edit draft', async () => {
    const manager = bridge.pageManager();
    const page = { id: 'one', slug: 'one', title: 'Original', hideSidebar: false };
    manager.paneOpen = true;
    manager.paneTab = 'properties';
    manager.selectedId = page.id;
    manager.selectedPage = page;
    manager.resetProperties();
    const list = Promise.withResolvers();
    bridge.fetch = () => list.promise;
    const pending = manager.loadPages();
    manager.properties.title = 'Unsaved';
    list.resolve([{ ...page, title: 'Remote' }]);
    await pending;
    manager.reconcilePane(); // Alpine's results watcher
    assert.equal(manager.pages[0].title, 'Remote');
    assert.equal(manager.selectedPage.id, 'one');
    assert.equal(manager.properties.title, 'Unsaved');
    assert.equal(manager.propertiesDirty, true);
});

test('typing during save stays dirty', async () => {
    const model = editor();
    model.pageId = 'one';
    model.savedSnapshot = JSON.stringify(model.formData);
    model.formData.title = 'Submitted';
    const save = Promise.withResolvers();
    let sent;
    bridge.fetch = (url, method, payload) => {
        sent = payload;
        return save.promise;
    };
    const pending = model.save(true);
    model.formData.title = 'Still typing';
    save.resolve({ pageId: 'one' });
    await pending;
    assert.equal(sent.title, 'Submitted');
    assert.equal(model.formData.title, 'Still typing');
    assert.equal(model.dirty, true);
    model.formData.title = 'Submitted';
    assert.equal(model.dirty, false);
    assert.deepEqual(bridge.errors, []);
});
