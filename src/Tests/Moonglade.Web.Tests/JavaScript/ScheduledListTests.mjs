import test from 'node:test';
import assert from 'node:assert/strict';
import { dateRange, createScheduleFormatter, adjustSchedule, sameDayPosts, nextRefreshDelay } from '../../../Moonglade.Web/wwwroot/js/app/admin.draft.calendar.mjs';
import { prepareDrafts, scheduledDrafts } from '../../../Moonglade.Web/wwwroot/js/app/admin.draft.list.mjs';

const now = new Date(2026, 11, 31, 22, 0);
const labels = { today: 'Today', tomorrow: 'Tomorrow', reached: 'Due', soon: 'Soon', duration: '{0}h {1}m', missing: 'Missing' };
const view = createScheduleFormatter('en-US', labels);
const scheduled = posts => scheduledDrafts(prepareDrafts(posts));
const [missing] = prepareDrafts([{ id: 'missing', title: 'Missing', createTimeUtc: now.toISOString() }]);

function post(id, minutes) {
    return { id, title: id, createTimeUtc: now.toISOString(), scheduledPublishTimeUtc: new Date(now.getTime() + minutes * 60000).toISOString() };
}

test('schedule picks the next future post, orders ties by ID and groups by local date across years', () => {
    const items = scheduled([post('z', 120), post('b', 90), post('past', -10), post('a', 90)]);
    items.push(missing);
    const { groups, next } = view(items, '', now);
    assert.deepEqual(groups.map(g => g.posts.map(p => p.id)), [['past'], ['a', 'b'], ['z'], ['missing']]);
    assert.equal(groups[0].due, true);
    assert.match(groups[1].title, /^Today/);
    assert.match(groups[2].title, /^Tomorrow/);
    assert.equal(groups[3].title, 'Missing');
    assert.equal(groups[3].posts[0].scheduleLabel, 'Missing');
    assert.equal(next.id, 'a');
    assert.equal(next.scheduled, items[1].scheduled);
    assert.equal(next.scheduledPublishTimeUtc, post('a', 90).scheduledPublishTimeUtc);
    assert.equal(next.scheduleLabel, new Intl.DateTimeFormat('en-US', {
        year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', timeZoneName: 'shortOffset'
    }).format(new Date(2026, 11, 31, 23, 30)));
    assert.equal(next.countdown, '1h 30m');
    assert.equal(groups[0].posts[0].countdown, 'Due');
});

test('countdown never promotes expired posts', () => {
    const items = scheduled([post('due', 0), post('upcoming', 0.5)]);
    assert.equal(view(items, '', now).next.countdown, 'Soon');
    assert.equal(view(items, '', new Date(now.getTime() + 30000)).next, null);
});

test('multi-field search hides the card and excludes non-matches', () => {
    const items = scheduled([{ ...post('Email', 1), categories: ['Cloud'], tags: ['SMTP'], slug: 'azure', contentAbstract: 'Delivery' }, post('other', 2)]);
    const result = view(items, '  CLOUD smtp delivery azure email ', now);
    assert.equal(result.next, null);
    assert.equal(result.count, 1);
    assert.equal(result.groups[0].posts[0].id, 'Email');
    assert.equal(result.groups[0].posts[0].metadata, 'Cloud · #SMTP');
    assert.equal(view(items, 'unknown', now).count, 0);
});

test('shortcuts add elapsed hours or calendar days without changing the original date', () => {
    assert.equal(adjustSchedule(now, 3, now), '2027-01-01T01:00');
    assert.equal(adjustSchedule(now, 24, now), '2027-01-01T22:00');
    assert.equal(adjustSchedule(now, 'week', now), '2027-01-07T22:00');
    assert.equal(adjustSchedule(now, 'tomorrow', new Date(2027, 0, 5)), '2027-01-06T22:00');
});

test('same-day warnings omit the current post and use local calendar dates', () => {
    const items = scheduled([post('a', 1), post('b', 119), post('c', 120)]);
    items.push(missing);
    assert.deepEqual(sameDayPosts(items, 'a', '2026-12-31T23:59').map(p => p.id), ['b']);
});

test('refresh targets imminent deadlines and retries pending publication without spinning', () => {
    assert.equal(nextRefreshDelay(scheduled([post('a', 0.25)]), now), 15500);
    assert.equal(nextRefreshDelay(scheduled([post('a', -1)]), now), 15000);
    assert.equal(nextRefreshDelay([], now), 60000);
});

test('calendar starts on Monday, pads full weeks and counts leap day posts in time order', () => {
    const leap = new Date(2024, 1, 29, 12);
    const items = scheduled(['late', 'early'].map((id, i) => ({
        id, title: id, scheduledPublishTimeUtc: new Date(2024, 1, 29, 16 - i).toISOString()
    })));
    const { calendar } = view(items, '', leap);
    assert.equal(calendar.days[0].key, '2024-01-29');
    assert.equal(calendar.days.at(-1).key, '2024-03-03');
    const day = calendar.days.find(d => d.today);
    assert.equal(day.count, 2);
    assert.match(day.label, /early.*late/s);
});

test('calendar and overview follow search and facets but retain other dates during date filtering', () => {
    const items = scheduled([post('mail', 10), post('mail2', 120), post('other', 30), post('mail3', 60)]
        .map(item => ({ ...item, categories: ['Blog'], tags: [item.id === 'mail3' ? 'Other' : 'SMTP'] })));
    const filters = { category: 'Blog', tag: 'SMTP', from: '2027-01-01', to: '2027-01-01' };
    const result = view(items, 'mail', now, filters, new Date(2027, 0, 1));
    assert.equal(result.count, 1);
    assert.equal(result.groups[0].posts[0].id, 'mail2');
    assert.equal(result.calendar.counts[0], 2);
    assert.equal(result.calendar.counts[1], 1);
    assert.equal(result.calendar.days.find(d => d.today).outside, true);
    assert.equal(view(items, '', now, { category: 'Missing' }).count, 0);
    assert.equal(view(items, '', now, filters).next, null);
});

test('rolling periods include today, respect local midnight and skip missing dates', () => {
    const items = scheduled([0, 6, 7, 29, 30].map(day => ({
        id: String(day), scheduledPublishTimeUtc: new Date(2026, 11, 31 + day, 23, 59).toISOString()
    })));
    items.push(missing);
    assert.deepEqual(dateRange(now, 7), { from: '2026-12-31', to: '2027-01-06' });
    assert.deepEqual(view(items, '', now).calendar.counts, { 0: 6, 1: 1, 7: 2, 30: 4 });
    for (const days of [0, 1, 7, 30]) {
        const result = view(items, '', now, dateRange(now, days));
        assert.equal(result.count, result.calendar.counts[days]);
    }
    assert.equal(view(items, '', now, { from: '2027-01-07' }).count, 3);
    assert.equal(view(items, '', now, { to: '2027-01-06' }).count, 2);
});
