import assert from 'node:assert/strict';
import test from 'node:test';

const dashboard = new URL('../../../Moonglade.Web/wwwroot/js/app/admin.dashboard.mjs', import.meta.url);

test('the schedule countdown uses the UTC instant and stops at the scheduled time', async t => {
    const now = Date.parse('2026-01-31T23:59:58Z');
    t.mock.timers.enable({ apis: ['Date', 'setTimeout'], now });
    const time = { dateTime: '2026-02-01T00:00:00Z' };
    const countdown = { dataset: { scheduledTime: time.dateTime, due: 'Due' }, lang: 'en' };
    globalThis.document = {
        querySelectorAll: () => [time],
        querySelector: selector => selector.includes('scheduled-time') ? countdown : null
    };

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

test('period changes preserve the current route and switch the chart and rankings together', async () => {
    const buttons = [7, 28, 90].map(days => Object.assign(new EventTarget(), {
        dataset: { days: String(days) },
        setAttribute(key, value) { this[key] = value; },
        classList: { toggle() {} }
    }));
    const periods = buttons.flatMap(button => ['trend', 'rankings'].map(section => ({
        section, dataset: { period: button.dataset.days }
    })));
    const reading = {
        querySelectorAll: selector => ({ '[data-days]': buttons, '[data-period]': periods, '.reading-bars': [] })[selector]
    };
    globalThis.document = {
        querySelectorAll: () => [],
        querySelector: selector => selector === '.dashboard-views' ? reading : null
    };
    globalThis.window = {
        location: new URL('https://example.test/blog/admin/dashboard?culture=de-DE#reading'),
        history: {
            state: { key: 'same-page' },
            replaceState(state, _, url) {
                assert.equal(state, this.state);
                window.location = url;
            }
        }
    };

    await import(new URL('?periods', dashboard));
    for (const index of [2, 0, 1, 0, 2]) {
        buttons[index].dispatchEvent(new Event('click'));
        const selected = buttons[index].dataset.days;
        assert.equal(window.location.href, `https://example.test/blog/admin/dashboard?culture=de-DE&days=${selected}#reading`);
        const visible = periods.filter(p => !p.hidden);
        assert.deepEqual(visible.map(p => p.section), ['trend', 'rankings']);
        assert.ok(visible.every(p => p.dataset.period === selected));
        assert.deepEqual(buttons.filter(b => b['aria-pressed'] === 'true'), [buttons[index]]);
    }
});

test('keyboard review of daily records includes missing and zero days and respects both boundaries', async () => {
    const labels = ['Day 1 · 0', 'Day 2 · No record', 'Day 3 · 4'];
    const plot = Object.assign(new EventTarget(), {
        children: labels.map(label => ({ dataset: { label }, classList: { add() {}, remove() {} } })),
        classList: { toggle() {} },
        setAttribute(key, value) { this[key] = value; }
    });
    const reading = { querySelectorAll: selector => selector === '.reading-bars' ? [plot] : [] };
    globalThis.document = {
        querySelectorAll: () => [],
        querySelector: selector => selector === '.dashboard-views' ? reading : null
    };

    await import(new URL('?keyboard', dashboard));
    for (const [key, index] of [['ArrowLeft', 0], ['ArrowRight', 1], ['End', 2], ['ArrowUp', 2], ['ArrowDown', 1], ['Home', 0]]) {
        const event = Object.assign(new Event('keydown', { cancelable: true }), { key });
        plot.dispatchEvent(event);
        assert.equal(event.defaultPrevented, true);
        assert.equal(plot['aria-valuenow'], String(index + 1));
        assert.equal(plot['aria-valuetext'], labels[index]);
    }
});
