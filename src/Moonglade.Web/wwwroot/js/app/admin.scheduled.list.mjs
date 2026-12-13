import { parseUtcDate, toLocalDateTimeInputValue } from './utils.module.mjs';

const minute = 60000;
const day = 24 * 60 * minute;

export function adjustSchedule(date, option, now) {
    if (typeof option === 'number') return toLocalDateTimeInputValue(new Date(date.getTime() + option * 60 * minute).toISOString());
    const target = new Date(option === 'tomorrow' ? now : date);
    target.setDate(target.getDate() + (option === 'tomorrow' ? 1 : 7));
    // Preserve wall time even when it falls in a DST gap. The server validates it.
    return toLocalDateTimeInputValue(target.toISOString()).slice(0, 10) + toLocalDateTimeInputValue(date.toISOString()).slice(10);
}

export function sameDayPosts(posts, id, local) {
    return posts.filter(post => post.id !== id && post.date && toLocalDateTimeInputValue(post.scheduledPublishTimeUtc).slice(0, 10) === local.slice(0, 10));
}

export function nextRefreshDelay(posts, now, enabled) {
    if (!enabled) return minute;
    const future = posts.find(post => post.date > now);
    const due = posts.some(post => post.date && post.date <= now);
    return Math.min(due ? 15000 : minute, future ? future.date - now + 500 : minute);
}

export function prepareSchedule(posts) {
    return posts.map(post => {
        const categories = post.categories ?? [];
        const tags = post.tags ?? [];
        const date = parseUtcDate(post.scheduledPublishTimeUtc);
        return {
            id: post.id,
            scheduledPublishTimeUtc: post.scheduledPublishTimeUtc ?? null,
            lastModifiedUtc: post.lastModifiedUtc ?? null,
            contentAbstract: post.contentAbstract,
            title: post.title || post.slug,
            date,
            metadata: [categories.join(', '), tags.map(tag => '#' + tag).join(' ')].filter(Boolean).join(' · ') || post.slug,
            search: [post.title, post.slug, post.contentAbstract, ...categories, ...tags].join(' ').toLowerCase()
        };
    }).sort((a, b) => (a.date?.getTime() ?? Infinity) - (b.date?.getTime() ?? Infinity) || a.id.localeCompare(b.id));
}

export function createScheduleFormatter(locale, labels, enabled) {
    const relative = new Intl.RelativeTimeFormat(locale, { style: 'short' });
    const clock = new Intl.DateTimeFormat(locale, { hour: '2-digit', minute: '2-digit' });
    const calendar = new Intl.DateTimeFormat(locale, { dateStyle: 'full' });
    const full = new Intl.DateTimeFormat(locale, {
        year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', timeZoneName: 'shortOffset'
    });

    function countdown(ms) {
        if (!enabled) return '';
        if (ms <= 0) return labels.reached;
        if (ms < minute) return labels.soon;
        if (ms >= day) return relative.format(Math.floor(ms / day), 'day');
        const minutes = Math.floor(ms / minute);
        if (minutes < 60) return relative.format(minutes, 'minute');
        const hours = Math.floor(minutes / 60);
        if (minutes % 60 === 0) return relative.format(hours, 'hour');
        return labels.duration.replace('{0}', hours).replace('{1}', minutes % 60);
    }

    return function scheduleView(posts, search, now) {
        const terms = search.trim().toLowerCase().split(/\s+/);
        const tomorrow = new Date(now);
        tomorrow.setDate(now.getDate() + 1);
        const groups = new Map();
        let next = null;
        let count = 0;
        for (const item of posts) {
            if (!terms.every(term => item.search.includes(term))) continue;
            const date = item.date;
            const due = !!date && date <= now;
            const key = due ? 'due' : date?.toDateString() ?? 'missing';
            if (!groups.has(key)) {
                const prefix = key === now.toDateString() ? labels.today : key === tomorrow.toDateString() ? labels.tomorrow : '';
                const title = due ? labels.awaiting : date ? [prefix, calendar.format(date)].filter(Boolean).join(' · ') : labels.missing;
                groups.set(key, { key, title, due, posts: [] });
            }
            const post = {
                ...item,
                time: due ? full.format(date) : date ? clock.format(date) : '—',
                timestamp: date ? full.format(date) : labels.missing,
                countdown: date ? countdown(date - now) : ''
            };
            if (!search.trim() && !next && date > now) next = post;
            groups.get(key).posts.push(post);
            count++;
        }
        return { groups: [...groups.values()], next, count };
    };
}
