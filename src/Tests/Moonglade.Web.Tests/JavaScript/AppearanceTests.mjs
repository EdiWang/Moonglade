import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import test from 'node:test';

const moduleUrl = new URL('../../../Moonglade.Web/wwwroot/js/app/admin.settings.appearance.mjs', import.meta.url).href;

test('appearance keeps the preview local and only commits confirmed changes', async t => {
    const previous = Object.getOwnPropertyDescriptor(globalThis, 'document');
    const calls = [];
    const state = globalThis.appearanceTest = {};
    const stubs = new Map([
        ['./alpine-init.mjs', 'export const Alpine = { data: (_, factory) => globalThis.appearanceTest.factory = factory };'],
        ['./httpService.mjs?v=1501', 'export const fetch2 = (...args) => globalThis.appearanceTest.request(...args);'],
        ['./admin.settings.mjs?v=2', 'export const initializeSettings = options => globalThis.appearanceTest.settings = options;'],
        ['./toastService.mjs', 'export const success = () => {};'],
        ['./utils.module.mjs', 'export const getLocalizedString = key => key;'],
        ['./adminModal.mjs', `export const showConfirmModal = options => globalThis.appearanceTest.confirm = options.onConfirm;
            export const hideConfirmModal = () => {};
            export const escapeHtml = value => value;`],
        ['/_content/Moonglade.Editor.StaticAssets/moonglade-editor/moonglade-editor.code.js', 'export const createMoongladeCodeEditor = () => {};']
    ]);
    const hooks = registerHooks({
        resolve(specifier, context, next) {
            if (context.parentURL === moduleUrl && stubs.has(specifier))
                return { url: 'data:text/javascript,' + encodeURIComponent(stubs.get(specifier)), shortCircuit: true };
            return next(specifier, context);
        }
    });
    t.after(() => {
        hooks.deregister();
        delete globalThis.appearanceTest;
        if (previous) Object.defineProperty(globalThis, 'document', previous);
        else delete globalThis.document;
    });
    const adminColors = new Map();
    globalThis.document = {
        getElementById: () => ({ action: '/api/settings/appearance', checked: false, value: '' }),
        documentElement: { style: { setProperty: (key, value) => adminColors.set(key, value) } }
    };
    await import(moduleUrl);
    const page = state.factory();
    const themes = [
        { id: 100, color: '#2A579A', light: '#5579AE' },
        { id: 108, color: '#E85827', light: '#ED7952' }
    ];
    page.$el = { dataset: { themes: JSON.stringify(themes), active: '100', endpoint: '/api/theme' } };
    page.$nextTick = () => {};
    page.init();
    page.$el = { dataset: {} };
    state.request = async (url, method, body) => { calls.push([url, method, body]); return 7; };
    page.select(page.builtIn[1]);
    assert.equal(page.ratio.toFixed(2), '3.59');
    assert.equal(page.active.id, 100);
    assert.equal(adminColors.size, 0);
    page.select(page.active);
    assert.equal(page.dirty, false);
    assert.equal(calls.length, 0);

    page.startCreate();
    page.name = '  Forest  ';
    page.hex = 'abc';
    await page.create();
    assert.equal(calls.length, 0);
    page.hex = '23675B';
    await page.create();
    assert.deepEqual(calls, [['/api/theme', 'POST', { name: 'Forest', accentColor: '#23675b' }]]);
    assert.equal(page.choice.id, 7);
    assert.equal(page.active.id, 100);
    assert.equal(page.dirty, true);
    state.settings.onSaved({ EnableCustomCss: true, CssCode: 'p { color: red; }' });
    assert.equal(page.cssEnabled, true);
    assert.equal(page.choice.id, 7);

    const request = state.request;
    const pending = Promise.withResolvers();
    let attempts = 0;
    state.request = () => { attempts++; return pending.promise; };
    const saving = page.apply(page.choice);
    await page.apply(page.choice);
    assert.equal(attempts, 1);
    pending.reject(new Error('Save failed'));
    await saving;
    assert.equal(page.message, 'Save failed');
    assert.equal(page.active.id, 100);
    assert.equal(page.choice.id, 7);
    assert.equal(adminColors.size, 0);

    state.request = request;
    await page.apply(page.choice);
    assert.deepEqual(calls.at(-1), ['/api/settings/appearance', 'PATCH', { ThemeId: 7 }]);
    assert.equal(adminColors.get('--accent-color1'), '#23675B');
    assert.equal(page.dirty, false);
    page.confirmDelete(page.active);
    assert.equal(state.confirm, undefined);
    await page.apply(page.previous);
    assert.deepEqual(calls.at(-1), ['/api/settings/appearance', 'PATCH', { ThemeId: 100 }]);
    assert.equal(page.previous, null);
    assert.equal(page.active.id, 100);
    page.select(page.custom[0]);
    page.confirmDelete(page.choice);
    assert.equal(calls.length, 3);
    await state.confirm();
    assert.deepEqual(calls.at(-1), ['/api/theme/7', 'DELETE', {}]);
    assert.equal(page.custom.length, 0);
    assert.equal(page.choice.id, 100);
});
