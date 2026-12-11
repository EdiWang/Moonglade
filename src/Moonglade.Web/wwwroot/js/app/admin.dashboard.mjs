import { parseUtcDate } from './utils.module.mjs';

const formatter = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
for (const element of document.querySelectorAll('.admin-dashboard time[datetime]')) {
    const localTime = parseUtcDate(element.dateTime);
    if (localTime) element.textContent = formatter.format(localTime);
}

const countdown = document.querySelector('.admin-dashboard [data-scheduled-time]');
const scheduled = parseUtcDate(countdown?.dataset.scheduledTime);
if (scheduled) {
    const relative = new Intl.RelativeTimeFormat(countdown.lang);
    const minute = 60_000;
    const hour = 60 * minute;
    const day = 24 * hour;

    function updateCountdown() {
        const remaining = scheduled.getTime() - Date.now();
        if (remaining <= 0) {
            countdown.textContent = countdown.dataset.due;
            return;
        }

        const [unit, duration] = remaining >= 2 * day ? ['day', day]
            : remaining >= 2 * hour ? ['hour', hour]
            : remaining >= minute ? ['minute', minute] : ['second', 1000];
        countdown.textContent = relative.format(Math.max(1, Math.round(remaining / duration)), unit);
        setTimeout(updateCountdown, Math.min(remaining, remaining < minute ? 1000 : 30_000));
    }

    updateCountdown();
}
