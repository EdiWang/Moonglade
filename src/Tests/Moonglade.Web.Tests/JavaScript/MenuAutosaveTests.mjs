import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import test from 'node:test';

const moduleUrl = new URL('../../../Moonglade.Web/wwwroot/js/app/admin.menu.mjs', import.meta.url).href;
const stubs = new Map([
    ['./alpine-init.mjs', 'export const Alpine = { data: (_, factory) => { globalThis.menuAutosave.factory = factory; } };'],
    ['./httpService.mjs?v=1500', 'export const fetch2 = (...args) => globalThis.menuAutosave.fetch(...args);'],
    ['./toastService.mjs', 'export const success = () => {}; export const error = err => globalThis.menuAutosave.errors.push(err);'],
    ['./utils.module.mjs', 'export const getLocalizedString = key => key;'],
    ['./adminModal.mjs', `export const showDeleteConfirmModal = (_, confirm) => { globalThis.menuAutosave.confirm = confirm; };
        export const hideConfirmModal = () => { globalThis.menuAutosave.confirmationsClosed++; };`]
]);

test('Menus saves completed changes once and preserves the last saved state on failure', async t => {
    const state = globalThis.menuAutosave = { errors: [], confirmationsClosed: 0, requests: [] };
    const hooks = registerHooks({
        resolve(specifier, context, nextResolve) {
            if (context.parentURL === moduleUrl && stubs.has(specifier))
                return { url: `data:text/javascript,${encodeURIComponent(stubs.get(specifier))}`, shortCircuit: true };
            return nextResolve(specifier, context);
        }
    });
    t.after(() => {
        hooks.deregister();
        delete globalThis.menuAutosave;
    });
    await import(moduleUrl);

    const manager = state.factory();
    const original = { isEnabled: true, menus: [{ title: 'About', subMenus: [] }, { title: 'Contact', subMenus: [] }] };
    const rejected = new Error('Save rejected');
    state.fetch = async (_, method, payload) => {
        if (method === 'GET') return original;
        state.requests.push(payload);
        throw rejected;
    };
    await manager.loadSettings();

    const toggle = { checked: false };
    await manager.toggleCustomMenus(toggle);
    assert.equal(toggle.checked, true);
    assert.deepEqual(manager.settings, original);

    let itemModalClosed = false;
    manager.editingIndex = 0;
    manager.currentMenuItem = { title: 'Updated' };
    manager.menuItemModal = { hide() { itemModalClosed = true; } };
    await manager.saveMenuItem();
    assert.deepEqual(manager.settings, original);
    assert.equal(manager.currentMenuItem.title, 'Updated');
    assert.equal(itemModalClosed, false);
    assert.deepEqual(state.errors, [rejected, rejected]);

    const pending = Promise.withResolvers();
    state.fetch = (_, method, payload) => {
        assert.equal(method, 'POST');
        state.requests.push(payload);
        return pending.promise;
    };
    manager.deleteMenuItem(0);
    assert.equal(state.requests.length, 2);
    const removal = state.confirm();
    await state.confirm();
    await manager.moveMenuItem(0, 1);
    assert.deepEqual(manager.settings, original);
    assert.deepEqual(JSON.parse(state.requests[2].menuJson), [original.menus[1]]);
    assert.equal(state.requests.length, 3);

    pending.resolve();
    await removal;
    await state.confirm();
    assert.equal(state.requests.length, 3);
    assert.equal(state.confirmationsClosed, 1);
    assert.deepEqual(manager.settings.menus, [original.menus[1]]);
    assert.equal(manager.isLocked, false);

    await t.test('Only a completed move saves, with normalized display orders and submenu expansion retained', async () => {
        const menus = [
            { title: 'About', displayOrder: 2, subMenus: [{ title: 'Team' }] },
            { title: 'Contact', displayOrder: 5, subMenus: [] },
            { title: 'Blog', displayOrder: 8, subMenus: [] }
        ];
        manager.settings = { isEnabled: true, menus };
        manager.toggleMenuItem(menus[0]);

        const data = new Map();
        const event = {
            dataTransfer: {
                setData: (type, value) => data.set(type, value),
                getData: type => data.get(type)
            }
        };
        const orders = [];
        let rejectSave = true;
        state.fetch = async (_, method, payload) => {
            assert.equal(method, 'POST');
            orders.push(JSON.parse(payload.menuJson));
            if (rejectSave) throw rejected;
        };

        manager.startMenuDrag(0, event);
        manager.hoverMenuDrop(2, event);
        assert.equal(manager.dropIndex, 2);
        manager.finishMenuDrag();
        await manager.dropMenuItem(2, event);
        manager.startMenuDrag(0, event);
        await manager.dropMenuItem(0, event);
        assert.equal(orders.length, 0);

        manager.startMenuDrag(0, event);
        await manager.dropMenuItem(2, event);
        assert.equal(manager.settings.menus, menus);
        assert.equal(manager.expandedMenus.has(menus[0]), true);

        rejectSave = false;
        manager.startMenuDrag(0, event);
        await manager.dropMenuItem(2, event);
        const expected = [
            { ...menus[1], displayOrder: 1 },
            { ...menus[2], displayOrder: 2 },
            { ...menus[0], displayOrder: 3 }
        ];
        assert.deepEqual(orders, [expected, expected]);
        assert.deepEqual(manager.settings.menus, expected);
        assert.deepEqual([...manager.expandedMenus], [manager.settings.menus[2]]);
        assert.equal(manager.dragIndex, null);
        assert.equal(manager.dropIndex, null);
    });
});
