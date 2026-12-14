import assert from 'node:assert/strict';
import test from 'node:test';
import { draftFilter, draftList, prepareDrafts } from '../../../Moonglade.Web/wwwroot/js/app/admin.draft.list.mjs';

const now = new Date(2026, 2, 10, 0, 5);
const daysAgo = days => new Date(2026, 2, 10 - days, 0, 1).toISOString();

function draft(id, days) {
    return { id, title: id, createTimeUtc: daysAgo(days) };
}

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
