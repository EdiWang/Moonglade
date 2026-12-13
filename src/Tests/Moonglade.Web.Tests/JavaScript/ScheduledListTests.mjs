import test from 'node:test';
import assert from 'node:assert/strict';
import { createScheduleFormatter, prepareSchedule, postponedTime } from '../../../Moonglade.Web/wwwroot/js/app/admin.scheduled.list.mjs';

const now = new Date(2026, 11, 31, 22, 0);
const labels = { today: 'Today', tomorrow: 'Tomorrow', reached: 'Due', soon: 'Soon', duration: '{0}h {1}m', missing: 'Missing' };
const view = createScheduleFormatter('en-US', labels, true);

function post(id, minutes) {
    return { id, title: id, scheduledPublishTimeUtc: new Date(now.getTime() + minutes * 60000).toISOString() };
}

test('schedule picks the next future post, orders ties by ID and groups by local date across years', () => {
    const items = prepareSchedule([{ id: 'missing' }, post('z', 120), post('b', 90), post('past', -10), post('a', 90)]);
    const { groups, next } = view(items, '', now);
    assert.deepEqual(groups.map(g => g.posts.map(p => p.id)), [['past', 'a', 'b'], ['z'], ['missing']]);
    assert.match(groups[0].title, /^Today/);
    assert.match(groups[1].title, /^Tomorrow/);
    assert.equal(groups[2].title, 'Missing');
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

test('postponing adds exactly 24 hours to the original instant across a DST boundary', () => {
    assert.equal(postponedTime(new Date('2026-03-07T12:00:00-05:00')).toISOString(), '2026-03-08T17:00:00.000Z');
});
