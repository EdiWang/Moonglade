import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import test from 'node:test';

const moduleUrl = new URL('../../../Moonglade.Web/wwwroot/js/app/admin.comments.mjs', import.meta.url).href;
const stubs = new Map([
    ['./alpine-init.mjs', 'export const Alpine = { data: (name, factory) => { globalThis.commentInboxTest.factory = factory; } };'],
    ['./httpService.mjs?v=1500', 'export const fetch2 = (...args) => globalThis.commentInboxTest.fetch(...args);'],
    ['./adminModal.mjs', 'export const escapeHtml = String; export const showConfirmModal = () => {}; export const hideConfirmModal = () => {};'],
    ['./toastService.mjs', 'export const success = () => {}; export const error = () => {};']
]);
globalThis.commentInboxTest = {};
const hooks = registerHooks({
    resolve(specifier, context, nextResolve) {
        const source = context.parentURL === moduleUrl ? stubs.get(specifier) : undefined;
        return source ? { url: `data:text/javascript,${encodeURIComponent(source)}`, shortCircuit: true } : nextResolve(specifier, context);
    }
});
await import(moduleUrl);
hooks.deregister();

function createInbox(fetch) {
    globalThis.commentInboxTest.fetch = fetch;
    globalThis.document = {
        getElementById: () => ({ dataset: {} }),
        createElement: () => ({
            content: { querySelectorAll: () => [], textContent: 'A short comment' }
        })
    };
    const inbox = globalThis.commentInboxTest.factory();
    inbox.$refs = { detailPane: { scrollTo() {} } };
    inbox.updateUrl = () => {};
    return inbox;
}

const items = (...ids) => ({
    items: ids.map(id => ({ id, commentContent: '<p>Comment</p>', replies: [] })),
    pageCount: 1, totalItemCount: ids.length, statusCounts: { all: ids.length, approved: 0, unpublished: ids.length }
});

test('the most recent comment list request owns selection, counts and loading state', async () => {
    const requests = [];
    const inbox = createInbox(uri => new Promise((resolve, reject) => requests.push({ uri, resolve, reject })));
    const previous = inbox.setStatus('unpublished');
    const latest = inbox.setStatus('approved');
    assert.match(requests[0].uri, /isApproved=false/);
    assert.match(requests[1].uri, /isApproved=true/);
    requests[1].resolve(items('current', 'other'));
    await latest;
    inbox.selectComment('other');
    requests[0].reject(new Error('late failure'));
    await previous;
    assert.equal(inbox.selectedId, 'other');
    assert.equal(inbox.totalRows, 2);
    assert.equal(inbox.loadFailed, false);
    assert.equal(inbox.isLoading, false);
});

test('advanced filter edits take effect on apply and exact article IDs are sent independently of titles', async () => {
    const queries = [];
    const inbox = createInbox(async uri => {
        queries.push(new URL(uri, 'https://example.test').searchParams);
        return items('a');
    });
    inbox.filterCanvas = { hide() {} };
    inbox.filterDraft.post = { id: 'withdrawn-article', title: 'Same title' };
    inbox.filterDraft.email = 'reader@example.test';
    inbox.filterDraft.sortDescending = false;
    await inbox.loadData();
    assert.equal(queries[0].has('postId'), false);
    await inbox.applyFilters();
    assert.equal(queries[1].get('postId'), 'withdrawn-article');
    assert.equal(queries[1].get('email'), 'reader@example.test');
    assert.equal(queries[1].get('sortDescending'), 'false');
    assert.equal(inbox.selectedId, 'a');
    inbox.filterDraft.post = { id: 'published-article', title: 'Same title' };
    assert.equal(inbox.filters.post.id, 'withdrawn-article');
});

test('reply history orders whole and fractional UTC timestamps chronologically', () => {
    const inbox = createInbox(() => {});
    const replies = ['2026-11-01T00:00:00.5Z', '2026-11-01T00:00:00.0000001Z', '2026-11-01T00:00:00Z'];
    assert.deepEqual(inbox.orderedReplies({ replies: replies.map(replyTimeUtc => ({ replyTimeUtc })) })
        .map(reply => reply.replyTimeUtc), [...replies].reverse());
});
