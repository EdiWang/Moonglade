import test from 'node:test';
import assert from 'node:assert/strict';
import { registerHooks } from 'node:module';
import { selectionRange, selectRows, prepareDeletedPosts, deletedPostView } from '../../../Moonglade.Web/wwwroot/js/app/admin.recyclebin.list.mjs';

const items = prepareDeletedPosts([
    { id: '1', title: 'Azure', slug: 'storage', postStatus: 'Published', categories: ['Cloud'], tags: ['SDK'],
        createTimeUtc: '2025-01-01T00:00:00Z', lastModifiedUtc: '2026-02-01T00:00:00Z', contentAbstract: 'Blob' },
    { id: '2', title: 'Cache', slug: 'cache', postStatus: 'Draft', createTimeUtc: '2026-01-01T00:00:00Z' },
    { id: '3', title: 'Blog', slug: 'blog', postStatus: 'Draft', categories: ['Cloud'],
        createTimeUtc: '2025-02-01T00:00:00Z', deletedAtUtc: '2026-03-01T00:00:00.123456Z' }
], 'en-US');

const view = filters => deletedPostView(items, { status: 'All', sort: 'recent', search: '', ...filters });

test('recycle bin combines text, category and tag while counts ignore the active status', () => {
    const result = view({ category: 'Cloud', status: 'Published' });
    assert.deepEqual(result.counts, { All: 2, Published: 1, Draft: 1 });
    assert.deepEqual(result.rows.map(p => p.id), ['1']);
    assert.equal(view({ search: ' AZURE blob storage cloud SDK ', tag: 'SDK' }).rows.length, 1);
    assert.equal(view({ search: 'blog', tag: 'SDK' }).rows.length, 0);
});

test('recycle bin sorts creation and modification independently and falls back to creation time', () => {
    const ids = sort => view({ sort }).rows.map(p => p.id).join('');
    assert.equal(ids('recent'), '123');
    assert.equal(ids('newest'), '231');
    assert.equal(ids('oldest'), '132');
    assert.equal(ids('title'), '132');
    assert.equal(ids('reverse'), '231');
});

test('recycled drafts retain exact deletion versions including legacy nulls', () => {
    const result = view({ status: 'Draft' });
    assert.deepEqual(result.counts, { All: 3, Published: 1, Draft: 2 });
    assert.deepEqual(result.rows.map(p => [p.id, p.deletedAtUtc]), [['2', null], ['3', '2026-03-01T00:00:00.123456Z']]);
});

test('deletion groups and ranges follow local calendar boundaries, preserving unknown legacy records', () => {
    const now = new Date(2027, 0, 2, 0, 1);
    const posts = prepareDeletedPosts([null, 30, 29, 7, 6, 2, 1, 0].map(age => ({
        id: String(age), title: 'Sample', postStatus: 'Draft', deletedByAccountId: age === 1 ? 'other' : null,
        deletedAtUtc: age === null ? null : new Date(2027, 0, 2 - age, 0).toISOString()
    })), 'en-US');
    const filters = { status: 'All', sort: 'deleted', search: '' };
    const result = deletedPostView(posts, filters, now);
    assert.deepEqual(result.groups.map(group => group.key), ['today', 'yesterday', 'week', 'month', 'older', 'unknownDate']);
    assert.deepEqual(result.groups.map(group => group.posts.length), [1, 1, 2, 2, 1, 1]);
    assert.equal(deletedPostView(posts, { ...filters, sort: 'earliest' }, now).rows.at(-1).id, 'null');
    const dates = { ...filters, from: '2026-12-31', to: '2027-01-01' };
    assert.deepEqual(deletedPostView(posts, dates, now).rows.map(p => p.id), ['1', '2']);
    assert.equal(deletedPostView(posts, { ...dates, actor: 'other' }, now).rows.length, 1);
});

test('range selection works in either direction, preserves other groups and supports deselection', () => {
    const rows = [items[2], items[0], items[1]];
    const range = selectionRange(rows, '1', '3');
    assert.deepEqual(range, selectionRange(rows, '3', '1'));
    assert.deepEqual(selectRows(['2', '1'], range, true), ['2', '1', '3']);
    assert.deepEqual(selectRows(['2', '1', '3'], range, false), ['2']);
    assert.deepEqual(selectionRange(rows.slice(1), '3', '2'), [items[1]]);
});

test('batch restore sends only deletion versions and reports changed and skipped rows', async t => {
    const calls = [];
    globalThis.restoreBatch = (...args) => {
        calls.push(args);
        return { changedIds: ['1'], skipped: 1 };
    };
    t.after(() => { delete globalThis.restoreBatch; });
    const hooks = registerHooks({
        resolve(specifier, context, next) {
            const stub = specifier.startsWith('./httpService.mjs') ? 'export const fetch2 = globalThis.restoreBatch;'
                : specifier === './toastService.mjs' ? 'export function error(message) { throw Error(message); }' : null;
            return stub ? { url: `data:text/javascript,${encodeURIComponent(stub)}`, shortCircuit: true } : next(specifier, context);
        }
    });
    t.after(() => hooks.deregister());
    const { applyBatch } = await import('../../../Moonglade.Web/wwwroot/js/app/admin.recyclebin.batch.mjs');
    const result = await applyBatch([items[0], items[2]], 'restore');
    assert.deepEqual(calls, [['/api/post/recyclebin/restore', 'POST', [
        { id: '1', deletedAtUtc: null }, { id: '3', deletedAtUtc: '2026-03-01T00:00:00.123456Z' }
    ]]]);
    assert.deepEqual(result, { changed: 1, skipped: 1, pending: 0 });
});
