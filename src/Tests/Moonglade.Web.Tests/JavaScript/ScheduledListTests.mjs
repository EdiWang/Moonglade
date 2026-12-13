import test from 'node:test';
import assert from 'node:assert/strict';
import { createScheduleFormatter, prepareSchedule, adjustSchedule, sameDayPosts, nextRefreshDelay } from '../../../Moonglade.Web/wwwroot/js/app/admin.scheduled.list.mjs';

const now = new Date(2026, 11, 31, 22, 0);
const labels = { today: 'Today', tomorrow: 'Tomorrow', reached: 'Due', soon: 'Soon', duration: '{0}h {1}m', missing: 'Missing' };
const view = createScheduleFormatter('en-US', labels, true);

function post(id, minutes) {
    return { id, title: id, scheduledPublishTimeUtc: new Date(now.getTime() + minutes * 60000).toISOString() };
}

test('schedule picks the next future post, orders ties by ID and groups by local date across years', () => {
    const items = prepareSchedule([{ id: 'missing' }, post('z', 120), post('b', 90), post('past', -10), post('a', 90)]);
    const { groups, next } = view(items, '', now);
    assert.deepEqual(groups.map(g => g.posts.map(p => p.id)), [['past'], ['a', 'b'], ['z'], ['missing']]);
    assert.equal(groups[0].due, true);
    assert.match(groups[1].title, /^Today/);
    assert.match(groups[2].title, /^Tomorrow/);
    assert.equal(groups[3].title, 'Missing');
    assert.equal(next.id, 'a');
    assert.equal(next.countdown, '1h 30m');
    assert.equal(groups[0].posts[0].countdown, 'Due');
});

test('countdown respects scheduler settings and never promotes expired posts', () => {
    const items = prepareSchedule([post('due', 0), post('upcoming', 0.5)]);
    assert.equal(view(items, '', now).next.countdown, 'Soon');
    assert.equal(view(items, '', new Date(now.getTime() + 30000)).next, null);
    const disabled = createScheduleFormatter('en-US', labels, false);
    assert.equal(disabled(items, '', now).next.countdown, '');
});

test('multi-field search hides the card and excludes non-matches', () => {
    const items = prepareSchedule([{ ...post('Email', 1), categories: ['Cloud'], tags: ['SMTP'], slug: 'azure', contentAbstract: 'Delivery' }, post('other', 2)]);
    const result = view(items, '  CLOUD smtp delivery azure email ', now);
    assert.equal(result.next, null);
    assert.equal(result.count, 1);
    assert.equal(view(items, 'unknown', now).count, 0);
});

test('shortcuts add elapsed hours or calendar days without changing the original date', () => {
    assert.equal(adjustSchedule(now, 3, now), '2027-01-01T01:00');
    assert.equal(adjustSchedule(now, 24, now), '2027-01-01T22:00');
    assert.equal(adjustSchedule(now, 'week', now), '2027-01-07T22:00');
    assert.equal(adjustSchedule(now, 'tomorrow', new Date(2027, 0, 5)), '2027-01-06T22:00');
});

test('same-day warnings omit the current post and use local calendar dates', () => {
    const items = prepareSchedule([post('a', 1), post('b', 119), post('c', 120), { id: 'missing' }]);
    assert.deepEqual(sameDayPosts(items, 'a', '2026-12-31T23:59').map(p => p.id), ['b']);
});

test('refresh targets imminent deadlines and retries pending publication without spinning', () => {
    assert.equal(nextRefreshDelay(prepareSchedule([post('a', 0.25)]), now, true), 15500);
    assert.equal(nextRefreshDelay(prepareSchedule([post('a', -1)]), now, true), 15000);
    assert.equal(nextRefreshDelay(prepareSchedule([post('a', -1)]), now, false), 60000);
});
