import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import test from 'node:test';

const moduleUrl = new URL('../../../Moonglade.Web/wwwroot/js/app/admin.comments.mjs', import.meta.url).href;
const stubs = new Map([
    ['./alpine-init.mjs', 'export const Alpine = { data: (name, factory) => { globalThis.commentInboxTest.factory = factory; } };'],
    ['./httpService.mjs?v=1501', 'export const fetch2 = (...args) => globalThis.commentInboxTest.fetch(...args);'],
    ['./adminModal.mjs', `export const escapeHtml = String;
        export const showConfirmModal = options => { globalThis.commentInboxTest.dialog = options; };
        export const hideConfirmModal = () => globalThis.commentInboxTest.hidden?.();`],
    ['./toastService.mjs', `export const success = message => globalThis.commentInboxTest.successes.push(message);
        export const error = err => globalThis.commentInboxTest.errors.push(err);`]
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
    globalThis.commentInboxTest.errors = [];
    globalThis.commentInboxTest.successes = [];
    const events = new EventTarget();
    globalThis.window = events;
    globalThis.document = {
        getElementById: id => id === 'adminSharedModal' ? {
            addEventListener: (event, handler) => {
                if (event === 'hidden.bs.modal') globalThis.commentInboxTest.hidden = handler;
            }
        } : { dataset: {
            selectedOnPage: 'Selected on this page ({0})',
            replySaved: 'Saved', replyRefused: 'Refused', replyUnconfirmed: 'Unconfirmed'
        } },
        createElement: () => ({
            content: { querySelectorAll: () => [], textContent: 'A short comment' }
        })
    };
    const inbox = globalThis.commentInboxTest.factory();
    inbox.$refs = { detailPane: { scrollTo() {} }, commentList: { scrollTo() {} } };
    inbox.updateUrl = () => {};
    inbox.focusAfterUpdate = () => {};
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

test('removing a filter restores focus to the refreshed first page', async () => {
    let finishRequest;
    const inbox = createInbox(uri => {
        const query = new URL(uri, 'https://example.test').searchParams;
        assert.equal(query.get('pageIndex'), '1');
        assert.equal(query.has('search'), false);
        return new Promise(resolve => { finishRequest = resolve; });
    });
    inbox.currentPage = 2;
    inbox.search = 'filter';
    inbox.comments = items('old-row').items;
    inbox.selectedId = 'old-row';
    const commentRows = {};
    const searchInput = {};
    inbox.$refs.commentRows = commentRows;
    inbox.$refs.searchInput = searchInput;
    const focused = [];
    inbox.focusAfterUpdate = (_, refs) => focused.push({ id: inbox.selectedId, refs });
    const refresh = inbox.removeCriterion('search');
    assert.deepEqual(focused, []);
    inbox.$refs = {};
    finishRequest(items('first-row'));
    await refresh;
    assert.deepEqual(focused, [{ id: 'first-row', refs: { commentRows, searchInput } }]);
});

test('drafts follow their comment across inbox navigation and are discarded on page exit', async () => {
    const inbox = createInbox(async uri => {
        const query = new URL(uri, 'https://example.test').searchParams;
        return { ...items(...(query.get('pageIndex') === '2' ? ['c'] : query.has('search') ? ['b'] : ['a', 'b'])),
            pageCount: 2, totalItemCount: 6 };
    });
    const wouldUnload = () => window.dispatchEvent(new Event('beforeunload', { cancelable: true }));
    assert.equal(wouldUnload(), true);
    await inbox.loadData();
    inbox.replyContent = 'First';
    inbox.selectComment('b');
    inbox.replyContent = 'Second';
    await inbox.goToPage(2);
    assert.equal(inbox.replyContent, '');
    assert.equal(wouldUnload(), false);
    inbox.searchInput = 'b';
    await inbox.submitSearch();
    assert.equal(inbox.replyContent, 'Second');
    await inbox.removeCriterion('search');
    inbox.selectComment('a');
    assert.equal(inbox.replyContent, 'First');
    inbox.replyContent = '';
    assert.equal(wouldUnload(), false);
    window.dispatchEvent(new Event('pagehide'));
    assert.deepEqual(inbox.replyDrafts, {});
    assert.equal(wouldUnload(), true);
    inbox.replyContent = 'New draft after restoring the page';
    assert.equal(wouldUnload(), false);
    inbox.destroy();
    assert.equal(wouldUnload(), true);
});

test('unconfirmed sends reuse the same reply ID after withdrawal and clear only the confirmed draft', async () => {
    const attempts = [];
    const inbox = createInbox(async (uri, method, content, options) => {
        if (method === 'POST') {
            const id = new URL(uri, 'https://example.test').searchParams.get('replyId');
            attempts.push({ id, content, options });
            if (attempts.length === 1) throw new TypeError('Connection interrupted');
            return { id };
        }
        const response = items('a', 'b');
        response.items[0].isApproved = attempts.length === 0;
        return response;
    });
    await inbox.loadData();
    inbox.selectComment('b');
    inbox.replyContent = 'Another draft';
    await inbox.sendReply(inbox.selectedComment);
    assert.deepEqual(attempts, []);
    inbox.selectComment('a');
    inbox.replyContent = 'Reply draft';
    await inbox.sendReply(inbox.selectedComment);
    assert.equal(inbox.replyContent, 'Reply draft');
    assert.equal(inbox.isReplyPending, true);
    assert.deepEqual(globalThis.commentInboxTest.errors, []);
    inbox.replyContent = 'Edited';
    await inbox.loadData();
    assert.equal(inbox.selectedComment.isApproved, false);
    await inbox.sendReply(inbox.selectedComment);
    assert.deepEqual(attempts, [
        { id: attempts[0].id, content: 'Reply draft', options: { includeStatus: true } },
        attempts[0]
    ]);
    assert.deepEqual(globalThis.commentInboxTest.successes, ['Saved']);
    assert.equal(inbox.replyContent, '');
    inbox.selectComment('b');
    assert.equal(inbox.replyContent, 'Another draft');
});

test('definite first-attempt rejections unlock the draft and refresh the list', async () => {
    for (const status of [400, 403, 404]) {
        const methods = [];
        const inbox = createInbox(async (uri, method) => {
            methods.push(method);
            if (method === 'POST') throw Object.assign(new Error(`Rejected ${status}`), { status });
            const response = items('a');
            response.items[0].isApproved = true;
            return response;
        });
        await inbox.loadData();
        inbox.replyContent = 'Original draft';
        await inbox.sendReply(inbox.selectedComment);
        assert.deepEqual(methods, ['GET', 'POST', 'GET']);
        assert.equal(inbox.isReplyPending, false);
        assert.equal(inbox.replyContent, 'Original draft');
        assert.deepEqual(globalThis.commentInboxTest.errors, [`Rejected ${status}`]);
        inbox.replyContent = 'Edited draft';
        assert.equal(inbox.replyContent, 'Edited draft');
    }
});

test('a rejection before reaching a pending retry preserves its original ID', async () => {
    const attempts = [];
    const inbox = createInbox(async (uri, method, content) => {
        if (method === 'POST') {
            const id = new URL(uri, 'https://example.test').searchParams.get('replyId');
            attempts.push({ id, content });
            if (attempts.length === 1) throw new TypeError('Connection interrupted');
            if (attempts.length === 2) throw Object.assign(new Error('Forbidden'), { status: 403 });
            return { id };
        }
        const response = items('a');
        response.items[0].isApproved = true;
        return response;
    });
    await inbox.loadData();
    inbox.replyContent = 'Original draft';
    await inbox.sendReply(inbox.selectedComment);
    await inbox.sendReply(inbox.selectedComment);
    assert.equal(inbox.isReplyPending, true);
    assert.deepEqual(globalThis.commentInboxTest.errors, ['Forbidden']);
    inbox.replyContent = 'Edited';
    await inbox.sendReply(inbox.selectedComment);
    assert.deepEqual(attempts, [attempts[0], attempts[0], attempts[0]]);
    assert.equal(attempts[0].content, 'Original draft');
    assert.equal(inbox.replyContent, '');
});

test('a stale approval refreshes the pane, preserves the draft and blocks another send', async () => {
    let posts = 0;
    const inbox = createInbox(async (uri, method) => {
        if (method === 'POST') {
            posts++;
            throw Object.assign(new Error('Conflict'), { status: 409 });
        }
        const response = items('a');
        response.items[0].isApproved = posts === 0;
        return response;
    });
    await inbox.loadData();
    inbox.replyContent = 'Still here';
    await inbox.sendReply(inbox.selectedComment);
    assert.equal(inbox.selectedComment.isApproved, false);
    assert.equal(inbox.isReplyPending, false);
    assert.equal(inbox.replyContent, 'Still here');
    assert.deepEqual(globalThis.commentInboxTest.errors, ['Refused']);
    await inbox.sendReply(inbox.selectedComment);
    assert.equal(posts, 1);
});

test('multi-select is independent of the detail, limited to the current page and cleared by scope changes', async () => {
    let deleted = false;
    const inbox = createInbox(async (uri, method) => {
        if (method === 'DELETE') deleted = true;
        const page = new URL(uri, 'https://example.test').searchParams.get('pageIndex');
        return { ...items(page === '2' ? 'b' : 'a'), pageCount: 2, totalItemCount: 8 };
    });
    await inbox.loadData();
    inbox.toggleMultiSelect();
    assert.deepEqual(inbox.selectedPageIds, []);
    assert.equal(inbox.selectedId, 'a');
    inbox.selectPage(true);
    assert.deepEqual(inbox.selectedPageIds, ['a']);
    assert.equal(inbox.isPageSelected, true);
    inbox.confirmDelete(null, true);
    assert.match(globalThis.commentInboxTest.dialog.body, /Selected on this page \(1\)/);
    await inbox.goToPage(2);
    await globalThis.commentInboxTest.dialog.onConfirm();
    assert.equal(deleted, false);
    assert.equal(inbox.selectedId, 'b');
    assert.deepEqual(inbox.selectedPageIds, []);
    inbox.selectPage(true);
    await inbox.changePageSize(10);
    assert.deepEqual(inbox.selectedPageIds, []);
    inbox.selectPage(true);
    await inbox.setStatus('unpublished');
    assert.deepEqual(inbox.selectedPageIds, []);
    inbox.selectPage(true);
    inbox.toggleMultiSelect();
    assert.deepEqual(inbox.selectedCommentIds, []);
});

test('approval sends an explicit target and refreshes confirmed state after a lost response', async () => {
    const order = [];
    const inbox = createInbox(async (uri, method) => {
        order.push(method);
        if (method === 'PUT') {
            assert.match(uri, /approval\/toggle\?isApproved=true$/);
            assert.equal(inbox.selectedComment.isApproved, false);
            throw 'Connection interrupted';
        }
        const response = items('a');
        response.items[0].isApproved = true;
        return response;
    });
    inbox.comments = [{ id: 'a', isApproved: false }];
    inbox.selectedId = 'a';
    inbox.isLoading = false;
    await inbox.setApproval(inbox.selectedComment, null);
    assert.deepEqual(order, ['PUT', 'GET']);
    assert.equal(inbox.selectedComment.isApproved, true);
    assert.deepEqual(globalThis.commentInboxTest.errors, ['Connection interrupted']);
});

test('deleting the only item on the final page reloads the previous page and selects a visible comment', async () => {
    let deleted = false;
    let failDelete = true;
    const readPages = [];
    const inbox = createInbox(async (uri, method, payload) => {
        if (method === 'DELETE') {
            assert.deepEqual(payload, ['a']);
            if (failDelete) throw new Error('Delete failed');
            deleted = true;
            return payload;
        }
        const page = new URL(uri, 'https://example.test').searchParams.get('pageIndex');
        readPages.push(page);
        if (page === '2') return { ...items(...(deleted ? [] : ['a'])), pageCount: deleted ? 1 : 2 };
        return items('previous');
    });
    inbox.currentPage = 2;
    await inbox.loadData();
    inbox.replyContent = 'Draft on a';
    inbox.confirmDelete(null);
    await globalThis.commentInboxTest.dialog.onConfirm();
    assert.equal(inbox.replyContent, 'Draft on a');
    assert.equal(window.dispatchEvent(new Event('beforeunload', { cancelable: true })), false);
    failDelete = false;
    inbox.confirmDelete(null);
    await globalThis.commentInboxTest.dialog.onConfirm();
    assert.deepEqual(readPages, ['2', '2', '2', '1']);
    assert.equal(inbox.currentPage, 1);
    assert.equal(inbox.selectedId, 'previous');
    assert.equal(inbox.replyDrafts.a, undefined);
    assert.equal(window.dispatchEvent(new Event('beforeunload', { cancelable: true })), true);
});
