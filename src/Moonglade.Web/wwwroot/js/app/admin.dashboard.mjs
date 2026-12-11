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

const reading = document.querySelector('.dashboard-views');
if (reading) {
    const buttons = reading.querySelectorAll('[data-days]');
    const periods = reading.querySelectorAll('[data-period]');
    for (const button of buttons) {
        button.addEventListener('click', () => {
            const days = button.dataset.days;
            const url = new URL(window.location.href);
            url.searchParams.set('days', days);
            window.history.replaceState(window.history.state, '', url);

            for (const option of buttons) {
                const selected = option === button;
                option.setAttribute('aria-pressed', String(selected));
                option.classList.toggle('active', selected);
            }
            for (const period of periods) period.hidden = period.dataset.period !== days;
        });
    }

    for (const plot of reading.querySelectorAll('.reading-bars')) {
        const bars = Array.from(plot.children);
        let index = 0;
        function selectDay(next) {
            bars[index].classList.remove('active');
            index = Math.max(0, Math.min(bars.length - 1, next));
            bars[index].classList.add('active');
            plot.classList.toggle('show-left', index >= bars.length / 2);
            plot.setAttribute('aria-valuenow', String(index + 1));
            plot.setAttribute('aria-valuetext', bars[index].dataset.label);
        }

        plot.addEventListener('focus', () => selectDay(index));
        plot.addEventListener('blur', () => bars[index].classList.remove('active'));
        plot.addEventListener('pointerover', event => {
            const day = event.target.closest('.reading-day');
            if (day) selectDay(bars.indexOf(day));
        });
        plot.addEventListener('pointerleave', () => {
            if (document.activeElement !== plot) bars[index].classList.remove('active');
        });
        plot.addEventListener('keydown', event => {
            switch (event.key) {
                case 'ArrowLeft':
                case 'ArrowDown': selectDay(index - 1); break;
                case 'ArrowRight':
                case 'ArrowUp': selectDay(index + 1); break;
                case 'Home': selectDay(0); break;
                case 'End': selectDay(bars.length - 1); break;
                default: return;
            }
            event.preventDefault();
        });
    }
}
