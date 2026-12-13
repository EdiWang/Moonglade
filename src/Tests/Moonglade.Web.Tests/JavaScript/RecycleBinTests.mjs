import test from 'node:test';
import assert from 'node:assert/strict';
import { prepareDeletedPosts, deletedPostView, restoreEffect } from '../../../Moonglade.Web/wwwroot/js/app/admin.recyclebin.list.mjs';

const items = prepareDeletedPosts([
    { id: '1', title: 'Azure', slug: 'storage', postStatus: 'Published', categories: ['Cloud'], tags: ['SDK'],
        createTimeUtc: '2025-01-01T00:00:00Z', lastModifiedUtc: '2026-02-01T00:00:00Z', contentAbstract: 'Blob' },
    { id: '2', title: 'Cache', slug: 'cache', postStatus: 'Draft', createTimeUtc: '2026-01-01T00:00:00Z' },
    { id: '3', title: 'Blog', slug: 'blog', postStatus: 'Scheduled', categories: ['Cloud'],
        createTimeUtc: '2025-02-01T00:00:00Z', scheduledPublishTimeUtc: '2026-03-01T00:00:00Z' }
], 'en-US');

const view = filters => deletedPostView(items, { status: 'All', sort: 'recent', search: '', ...filters });

test('recycle bin combines text, category and tag while counts ignore the active status', () => {
    const result = view({ category: 'Cloud', status: 'Published' });
    assert.deepEqual(result.counts, { All: 2, Published: 1, Draft: 0, Scheduled: 1 });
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

test('restore warnings distinguish private drafts, public posts and the exact schedule boundary', () => {
    const now = new Date('2026-03-01T00:00:00Z');
    assert.deepEqual(items.map(p => restoreEffect(p, now)), ['public', 'draft', 'overdue']);
    assert.equal(restoreEffect(items[2], new Date(now - 1)), 'scheduled');
    assert.equal(restoreEffect({ status: 'Scheduled', scheduled: null }, now), 'missing');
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
