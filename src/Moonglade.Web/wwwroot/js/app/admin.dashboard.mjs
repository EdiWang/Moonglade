import { parseUtcDate } from './utils.module.mjs';

const formatter = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
for (const element of document.querySelectorAll('.admin-dashboard time[datetime]')) {
    const localTime = parseUtcDate(element.dateTime);
    if (localTime) element.textContent = formatter.format(localTime);
}
