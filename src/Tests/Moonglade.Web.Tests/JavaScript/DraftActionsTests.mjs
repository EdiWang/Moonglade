import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import test from 'node:test';
import { prepareDrafts } from '../../../Moonglade.Web/wwwroot/js/app/admin.draft.list.mjs';

const moduleUrl = new URL('../../../Moonglade.Web/wwwroot/js/app/admin.draft.actions.mjs', import.meta.url).href;
const stubs = new Map([
    ['./adminModal.mjs', 'export const escapeHtml = String, showConfirmModal = () => {}, hideConfirmModal = () => {};'],
    ['./toastService.mjs', 'export const success = () => {}, error = () => {};']
]);
const hooks = registerHooks({
    resolve(specifier, context, nextResolve) {
        const source = context.parentURL === moduleUrl && stubs.get(specifier);
        return source ? { url: `data:text/javascript,${encodeURIComponent(source)}`, shortCircuit: true } : nextResolve(specifier, context);
    }
});
const { createDraftActions } = await import(moduleUrl).finally(() => hooks.deregister());

const modified = '2026-03-08T01:02:03.1234567Z';
const schedule = '2026-03-11T09:10:11.7654321Z';
const changes = { scheduledPublishLocalTime: '2026-03-12T12:30', clientTimeZoneId: 'Asia/Shanghai' };

function draft(versions = {}) {
    return prepareDrafts([{ id: 'a', createTimeUtc: '2026-03-01T00:00:00Z', ...versions }])[0];
}

function manager(t, status = 204) {
    const previous = Object.getOwnPropertyDescriptor(globalThis, 'document');
    globalThis.document = { querySelector: () => null };
    t.after(() => {
        if (previous) Object.defineProperty(globalThis, 'document', previous);
        else delete globalThis.document;
    });
    const requests = [];
    t.mock.method(globalThis, 'fetch', async (url, options) => {
        requests.push([url, options.method, JSON.parse(options.body)]);
        return new Response(null, { status });
    });
    return {
        ...createDraftActions(),
        requests,
        revision: 0,
        pinned: ['a', 'b'],
        savePins(ids) { this.pinned = ids; },
        events: [],
        async loadPosts() { this.events.push('reload'); },
        queueRefresh() { this.events.push('refresh'); }
    };
}

test('plain recycle guards the draft version', async t => {
    const actions = manager(t);
    await actions.write(draft({ lastModifiedUtc: modified }), 'recycle');
    await actions.write(draft(), 'recycle');
    assert.deepEqual(actions.requests, [
        ['/api/post/drafts/a/recycle', 'PUT', { expectedModifiedUtc: modified }],
        ['/api/post/drafts/a/recycle', 'PUT', { expectedModifiedUtc: null }]
    ]);
    assert.deepEqual(actions.pinned, ['b']);
});

test('plain publish uses the ordinary post endpoint', async t => {
    const actions = manager(t);
    await actions.write(draft(), 'publish');
    assert.deepEqual(actions.requests, [['/api/post/a/publish', 'PUT', null]]);
    assert.deepEqual(actions.pinned, ['b']);
    assert.deepEqual(actions.events, ['reload', 'refresh']);
    assert.equal(actions.saving, false);
});

test('initial schedule sends null versions and local changes', async t => {
    const actions = manager(t);
    await actions.write(draft(), 'schedule', changes);
    assert.deepEqual(actions.requests, [['/api/schedule/a/schedule', 'PUT', {
        expectedScheduleUtc: null, expectedModifiedUtc: null, ...changes
    }]]);
    assert.deepEqual(actions.pinned, ['a', 'b']);
});

for (const action of ['reschedule', 'cancel', 'publish', 'recycle']) {
    test(`scheduled ${action} preserves UTC versions`, async t => {
        const actions = manager(t);
        const post = draft({ scheduledPublishTimeUtc: schedule, lastModifiedUtc: modified });
        const updates = action === 'reschedule' ? changes : undefined;
        await actions.write(post, action, updates);
        assert.deepEqual(actions.requests, [[`/api/schedule/a/${action}`, 'PUT', {
            expectedScheduleUtc: schedule, expectedModifiedUtc: modified, ...updates
        }]]);
        assert.deepEqual(actions.pinned, ['publish', 'recycle'].includes(action) ? ['b'] : ['a', 'b']);
    });
}

test('conflicts reload before rethrowing without removing pins', async t => {
    const actions = manager(t, 409);
    await assert.rejects(actions.write(draft(), 'recycle'), { status: 409 });
    assert.deepEqual(actions.events, ['reload', 'refresh']);
    actions.events.length = 0;
    const post = draft({ scheduledPublishTimeUtc: schedule });
    await assert.rejects(actions.write(post, 'cancel'), { status: 409 });
    assert.deepEqual(actions.events, ['reload', 'refresh']);
    assert.deepEqual(actions.pinned, ['a', 'b']);
    assert.equal(actions.saving, false);
});

test('other failures retain pins without reloading', async t => {
    const actions = manager(t, 400);
    await assert.rejects(actions.write(draft({ scheduledPublishTimeUtc: schedule }), 'publish'), { status: 400 });
    assert.deepEqual(actions.requests, [['/api/schedule/a/publish', 'PUT', {
        expectedScheduleUtc: schedule, expectedModifiedUtc: null
    }]]);
    assert.deepEqual(actions.events, ['refresh']);
    assert.deepEqual(actions.pinned, ['a', 'b']);
    assert.equal(actions.saving, false);
});

test('unsupported plain actions never write', async t => {
    const actions = manager(t);
    await assert.rejects(actions.write(draft(), 'cancel'), RangeError);
    assert.deepEqual(actions.requests, []);
    assert.deepEqual(actions.events, ['refresh']);
});
