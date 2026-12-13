import { parseUtcDate } from './utils.module.mjs';

const minute = 60000;
const day = 24 * 60 * minute;

export function postponedTime(date) {
    return new Date(date.getTime() + day);
}

export function prepareSchedule(posts) {
    return posts.map(post => {
        const categories = post.categories ?? [];
        const tags = post.tags ?? [];
        const date = parseUtcDate(post.scheduledPublishTimeUtc);
        return {
            id: post.id,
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
            const key = date?.toDateString() ?? 'missing';
            if (!groups.has(key)) {
                const prefix = key === now.toDateString() ? labels.today : key === tomorrow.toDateString() ? labels.tomorrow : '';
                const title = date ? [prefix, calendar.format(date)].filter(Boolean).join(' · ') : labels.missing;
                groups.set(key, { key, title, posts: [] });
            }
            const post = {
                ...item,
                time: date ? clock.format(date) : '—',
                timestamp: date ? full.format(date) : labels.missing,
                countdown: date ? countdown(date - now) : '',
                postponed: date ? full.format(postponedTime(date)) : ''
            };
            if (!search.trim() && !next && date > now) next = post;
            groups.get(key).posts.push(post);
            count++;
        }
        return { groups: [...groups.values()], next, count };
    };
}
