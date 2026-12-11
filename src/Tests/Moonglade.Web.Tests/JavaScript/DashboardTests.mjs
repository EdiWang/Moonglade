import assert from 'node:assert/strict';
import test from 'node:test';

const dashboard = new URL('../../../Moonglade.Web/wwwroot/js/app/admin.dashboard.mjs', import.meta.url);

test('the schedule countdown uses the UTC instant and stops at the scheduled time', async t => {
    const now = Date.parse('2026-01-31T23:59:58Z');
    t.mock.timers.enable({ apis: ['Date', 'setTimeout'], now });
    const time = { dateTime: '2026-02-01T00:00:00Z' };
    const countdown = { dataset: { scheduledTime: time.dateTime, due: 'Due' }, lang: 'en' };
    globalThis.document = { querySelectorAll: () => [time], querySelector: () => countdown };

    await import(dashboard);
    const local = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
    assert.equal(time.textContent, local.format(new Date(time.dateTime)));
    assert.equal(countdown.textContent, 'in 2 seconds');
    t.mock.timers.tick(1000);
    assert.equal(countdown.textContent, 'in 1 second');
    t.mock.timers.tick(1000);
    assert.equal(countdown.textContent, 'Due');
    countdown.dataset.due = 'Changed';
    t.mock.timers.tick(60000);
    assert.equal(countdown.textContent, 'Due');
});
