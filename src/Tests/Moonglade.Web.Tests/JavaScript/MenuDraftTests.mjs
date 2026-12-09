import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import test from 'node:test';

const moduleUrl = new URL('../../../Moonglade.Web/wwwroot/js/app/admin.menu.mjs', import.meta.url).href;
const stubs = new Map([
    ['./alpine-init.mjs', 'export const Alpine = { data: (_, factory) => { globalThis.menuDraftTest.factory = factory; } };'],
    ['./httpService.mjs?v=1501', 'export const fetch2 = (...args) => globalThis.menuDraftTest.fetch(...args);'],
    ['./utils.module.mjs', 'export const getLocalizedString = key => key;'],
    ['./adminModal.mjs', `export const showConfirmModal = ({ onConfirm }) => { globalThis.menuDraftTest.confirm = onConfirm; };
        export const hideConfirmModal = () => {};
        export const escapeHtml = text => text;`]
]);

test('Menu drafts preview all edits locally and publish once after validation', async t => {
    const original = {
        isEnabled: true,
        menus: [
            { title: 'Contact', url: '/contact', icon: 'bi-star', displayOrder: 7, isOpenInNewTab: false, subMenus: [] },
            { title: 'About', url: '/about', icon: 'bi-person', displayOrder: 2, isOpenInNewTab: true, subMenus: [] }
        ]
    };
    const state = globalThis.menuDraftTest = {};
    const hooks = registerHooks({
        resolve(specifier, context, nextResolve) {
            if (context.parentURL === moduleUrl && stubs.has(specifier))
                return { url: `data:text/javascript,${encodeURIComponent(stubs.get(specifier))}`, shortCircuit: true };
            return nextResolve(specifier, context);
        }
    });
    t.after(() => {
        hooks.deregister();
        delete globalThis.menuDraftTest;
    });

    await import(moduleUrl);
    const menu = state.factory();
    menu.maxItems = 5;
    menu.maxJsonLength = 1024;
    menu.sortLocale = 'en-US';
    menu.$nextTick = () => {};
    const initialResponse = new Response(JSON.stringify(original), { headers: { 'X-Menu-Revision': 'first' } });
    state.fetch = async (_, method) => {
        assert.equal(method, 'GET');
        return initialResponse;
    };
    await menu.load();
    assert.equal(menu.dirty, false);
    assert.equal(menu.entry.title, 'About');
    assert.deepEqual(menu.draft.menus.map(item => item.displayOrder), [2, 7]);

    menu.changeType('dropdown', {});
    assert.equal(menu.dirty, true);
    await menu.publish();
    assert.equal(menu.publishError, 'childRequired');
    assert.equal(menu.published.menus[0].type, 'link');

    menu.addChild(true);
    assert.equal(menu.entry.url, '/about');
    assert.equal(menu.entry.isOpenInNewTab, true);
    menu.entry.title = 'Profile';
    menu.addChild();
    menu.entry.title = 'Blog';
    menu.entry.url = '/blog';
    assert.deepEqual(menu.orderedChildren(menu.parent).map(child => child.title), ['Blog', 'Profile']);
    menu.moveItem(1, 0);
    menu.draft.isEnabled = false;
    assert.equal(menu.published.isEnabled, true);
    assert.deepEqual(menu.published.menus.map(item => item.title), ['About', 'Contact']);

    let requests = 0;
    const pending = Promise.withResolvers();
    state.fetch = (_, method, payload) => {
        assert.equal(method, 'POST');
        assert.equal(payload.expectedRevision, 'first');
        assert.equal(payload.isEnabled, false);
        const menus = JSON.parse(payload.menuJson);
        assert.deepEqual(menus.map(item => [item.title, item.displayOrder]), [['Contact', 1], ['About', 2]]);
        assert.deepEqual(menus[1].subMenus, [
            { title: 'Profile', url: '/about', isOpenInNewTab: true },
            { title: 'Blog', url: '/blog', isOpenInNewTab: false }
        ]);
        requests++;
        return pending.promise;
    };

    const firstPublish = menu.publish();
    await menu.publish();
    assert.equal(requests, 1);
    pending.reject(new Error('Failed to reach the server.'));
    await firstPublish;
    assert.equal(menu.dirty, true);
    assert.equal(menu.published.isEnabled, true);
    assert.match(menu.publishError, /publishFailed/);
    assert.equal(menu.reloadOnDiscard, true);

    state.fetch = async () => { throw Object.assign(new Error('Conflict'), { status: 409 }); };
    await menu.publish();
    assert.equal(menu.publicationConflict, true);
    assert.equal(menu.dirty, true);
    assert.equal(menu.entry.title, 'Blog');

    const newer = { ...original, menus: original.menus.slice(0, 1) };
    state.fetch = async (_, method) => {
        assert.equal(method, 'GET');
        return new Response(JSON.stringify(newer), { headers: { 'X-Menu-Revision': 'second' } });
    };
    menu.discardChanges();
    await state.confirm();
    assert.equal(menu.dirty, false);
    assert.equal(menu.publicationConflict, false);
    assert.equal(menu.reloadOnDiscard, false);
    assert.equal(menu.entry.title, 'Contact');

    menu.draft.isEnabled = false;
    state.fetch = async (_, method, payload) => {
        assert.equal(method, 'POST');
        assert.equal(payload.expectedRevision, 'second');
        return new Response(null, { status: 204, headers: { 'X-Menu-Revision': 'third' } });
    };
    await menu.publish();
    assert.equal(menu.dirty, false);
    assert.equal(menu.published.isEnabled, false);
    assert.equal(menu.revision, 'third');

    menu.clearDraft();
    await state.confirm();
    assert.equal(menu.draft.menus.length, 0);
    assert.equal(menu.published.menus.length, 1);
    menu.discardChanges();
    await state.confirm();
    assert.equal(menu.draft.menus.length, 1);
    assert.equal(menu.dirty, false);
});
