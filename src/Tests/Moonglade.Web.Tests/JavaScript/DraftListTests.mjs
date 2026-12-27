import assert from 'node:assert/strict';
import test from 'node:test';
import { draftFilter, draftList, prepareDrafts, scheduledDrafts } from '../../../Moonglade.Web/wwwroot/js/app/admin.draft.list.mjs';

const now = new Date(2026, 2, 10, 0, 5);
const daysAgo = days => new Date(2026, 2, 10 - days, 0, 1).toISOString();

function draft(id, days) {
    return { id, title: id, createTimeUtc: daysAgo(days) };
}

test('untitled drafts use a searchable localized label and excerpt without replacing the abstract', () => {
    const [row] = prepareDrafts([{ ...draft('B', 5), title: '', draftPreview: 'Early notes', contentAbstract: '' }], 'Untitled');
    assert.equal(row.title, 'Untitled');
    assert.equal(row.excerpt, 'Early notes');
    assert.equal(row.contentAbstract, '');
    assert.match(row.search, /untitled.*early notes/);
});

test('draft rows retain UTC versions and format canonical dates and metadata', () => {
    const lastModifiedUtc = '2026-03-08T01:02:03.1234567Z';
    const scheduledPublishTimeUtc = '2026-03-11T09:10:11.7654321Z';
    const posts = prepareDrafts([
        { ...draft('A', 10), lastModifiedUtc, scheduledPublishTimeUtc, categories: ['News', 'Blog'], tags: ['One', 'Two'] },
        { ...draft('B', 5), title: '', slug: 'fallback', categories: null }
    ]);
    const [row, plain] = draftList(posts, '', 'title', now, 'en-US')[0].posts;
    const format = new Intl.DateTimeFormat('en-US', { dateStyle: 'medium', timeStyle: 'medium' });
    assert.deepEqual(row.edited, new Date(lastModifiedUtc));
    assert.deepEqual(row.scheduled, new Date(scheduledPublishTimeUtc));
    assert.equal(row.editedLabel, format.format(new Date(lastModifiedUtc)));
    assert.equal(row.scheduleLabel, format.format(new Date(scheduledPublishTimeUtc)));
    assert.equal(row.lastModifiedUtc, lastModifiedUtc);
    assert.equal(row.scheduledPublishTimeUtc, scheduledPublishTimeUtc);
    assert.equal(row.metadata, 'News, Blog · #One #Two');
    assert.deepEqual(plain.categories, []);
    assert.deepEqual(plain.tags, []);
    assert.equal(plain.title, 'Untitled post');
    assert.equal(plain.metadata, 'fallback');
    assert.deepEqual(plain.edited, new Date(daysAgo(5)));
    assert.equal(plain.scheduled, null);
    assert.equal(plain.scheduleLabel, '');
});

test('scheduled drafts reuse prepared objects in time and ID order', () => {
    const posts = prepareDrafts([
        draft('plain', 0),
        { ...draft('late', 1), scheduledPublishTimeUtc: daysAgo(-1) },
        { ...draft('b', 2), scheduledPublishTimeUtc: daysAgo(1) },
        { ...draft('a', 3), scheduledPublishTimeUtc: daysAgo(1) }
    ]);
    const dates = posts.map(post => post.scheduled);
    const items = scheduledDrafts(posts);
    assert.deepEqual(posts.map(p => p.id), ['plain', 'late', 'b', 'a']);
    assert.deepEqual(items.map(p => p.id), ['a', 'b', 'late']);
    items.forEach((item, i) => {
        assert.equal(item, posts[3 - i]);
        assert.equal(item.scheduled, dates[3 - i]);
    });
    assert.deepEqual(scheduledDrafts([]), []);
});

test('draft filter reads supported query values and defaults to all', () => {
    assert.equal(draftFilter('?filter=scheduled'), 'scheduled');
    assert.equal(draftFilter('?q=scheduled&filter=unscheduled'), 'unscheduled');
    for (const search of ['', '?q=scheduled', '?filter=', '?filter=all', '?filter=published']) {
        assert.equal(draftFilter(search), 'all');
    }
});

test('draft schedule filters include overdue and future drafts and respect pins and search', () => {
    const posts = prepareDrafts([
        draft('Plain', 2),
        { ...draft('Future', 3), scheduledPublishTimeUtc: daysAgo(-1) },
        { ...draft('Overdue', 1), scheduledPublishTimeUtc: daysAgo(1) }
    ]);
    const ids = (schedule, search = '') => draftList(posts, search, 'title', now, 'en-US', ['Overdue'], false, schedule)
        .flatMap(group => group.posts.map(post => post.id));
    assert.deepEqual(ids(), ['Overdue', 'Future', 'Plain']);
    assert.deepEqual(ids('scheduled'), ['Overdue', 'Future']);
    assert.deepEqual(ids('unscheduled'), ['Plain']);
    assert.deepEqual(ids('scheduled', 'future'), ['Future']);
});

test('drafts group by local calendar day without overlapping time ranges', () => {
    const days = [0, 1, 2, 7, 8, 30, 31];
    const posts = prepareDrafts(days.map(n => draft(String(n), n)));
    const groups = draftList(posts, '', 'recent', now, 'en-US');
    assert.deepEqual(groups.map(g => [g.key, ...g.posts.map(p => p.id)]), [
        ['today', '0'], ['yesterday', '1'], ['week', '2', '7'], ['month', '8', '30'], ['earlier', '31']
    ]);
});

test('sorting preserves the latest draft by modification or creation time', () => {
    const posts = prepareDrafts([draft('B', 3), { ...draft('C', 12), lastModifiedUtc: daysAgo(0) }, draft('A', 2)]);
    const ordered = sort => draftList(posts, '', sort, now, 'en-US').flatMap(g => g.posts.map(p => p.id));
    assert.deepEqual(ordered('oldest'), ['B', 'A', 'C']);
    assert.deepEqual(ordered('title'), ['A', 'B', 'C']);
    assert.equal(posts[0].id, 'C');
});

test('draft search matches terms across title, slug, abstract, category and tag', () => {
    const posts = prepareDrafts([draft('B', 3), {
        ...draft('Email', 1), slug: 'smtp', contentAbstract: 'delivery', categories: ['Cloud'], tags: ['Azure']
    }]);
    const result = draftList(posts, '  cloud EMAIL azure smtp delivery ', 'recent', now, 'en-US');
    assert.deepEqual(result[0].posts.map(p => p.id), ['Email']);
    assert.deepEqual(draftList(posts, 'missing', 'recent', now, 'en-US'), []);
});

test('pins lead without duplication, stay sorted and obey the 90-day filter and search', () => {
    const posts = prepareDrafts([draft('B', 90), draft('C', 89), draft('A', 91), draft('D', 92)]);
    const pinned = ['C', 'B', 'A', 'missing'];
    const groups = draftList(posts, '', 'title', now, 'en-US', pinned, true);
    assert.deepEqual(groups.map(g => [g.key, ...g.posts.map(p => p.id)]), [['pinned', 'A', 'B'], ['all', 'D']]);
    assert.deepEqual(draftList(posts, 'C', 'recent', now, 'en-US', pinned, true), []);
    assert.equal(draftList(posts, 'D', 'recent', now, 'en-US', pinned)[0].key, 'earlier');
    assert.equal(posts[0].id, 'C');
});
