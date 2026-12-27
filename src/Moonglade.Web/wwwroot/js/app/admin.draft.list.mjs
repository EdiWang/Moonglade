import { parseUtcDate } from './utils.module.mjs';

export function draftFilter(search) {
    const filter = new URLSearchParams(search).get('filter');
    return filter === 'scheduled' || filter === 'unscheduled' ? filter : 'all';
}

function dayNumber(date) {
    return Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()) / 86400000;
}

function groupKey(days) {
    if (days === 0) return 'today';
    if (days === 1) return 'yesterday';
    if (days <= 7) return 'week';
    if (days <= 30) return 'month';
    return 'earlier';
}

export function prepareDrafts(posts, untitled = 'Untitled post') {
    return posts.map(post => {
        const title = post.title || untitled;
        const edited = parseUtcDate(post.lastModifiedUtc) ?? parseUtcDate(post.createTimeUtc);
        const categories = post.categories ?? [];
        const tags = post.tags ?? [];
        return {
            ...post,
            edited,
            categories,
            tags,
            scheduled: parseUtcDate(post.scheduledPublishTimeUtc),
            title,
            excerpt: post.draftPreview || post.contentAbstract,
            metadata: [categories.join(', '), tags.map(tag => '#' + tag).join(' ')].filter(Boolean).join(' · ') || post.slug,
            search: [title, post.draftPreview, post.slug, post.contentAbstract, ...categories, ...tags].join(' ').toLowerCase()
        };
    }).sort((a, b) => b.edited - a.edited || a.id.localeCompare(b.id));
}

export function scheduledDrafts(posts) {
    return posts.filter(post => post.scheduled)
        .sort((a, b) => a.scheduled - b.scheduled || a.id.localeCompare(b.id));
}

export function draftSearch(search) {
    const words = search.trim().toLowerCase().split(/\s+/);
    return post => words.every(word => post.search.includes(word));
}

export function draftList(posts, search, sort, now, locale, pinned = [], inactive = false, schedule = 'all') {
    const matchesSearch = draftSearch(search);
    const matches = posts.filter(post =>
        (schedule === 'all' || (schedule === 'scheduled') === !!post.scheduled) &&
        matchesSearch(post));
    if (sort === 'oldest') matches.reverse();
    if (sort === 'title') matches.sort((a, b) => a.title.localeCompare(b.title, locale));

    const relative = new Intl.RelativeTimeFormat(locale, { numeric: 'auto' });
    const timestamp = new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'medium' });
    const groups = new Map();
    const pins = new Set(pinned);
    if (pins.size) groups.set('pinned', { key: 'pinned', posts: [] });
    for (const post of matches) {
        const days = Math.max(0, dayNumber(now) - dayNumber(post.edited));
        if (inactive && days < 90) continue;
        const minutes = Math.max(0, Math.floor((now - post.edited) / 60000));
        const key = pins.has(post.id) ? 'pinned' : sort === 'title' ? 'all' : groupKey(days);
        if (!groups.has(key)) groups.set(key, { key, posts: [] });
        let age;
        if (days) age = relative.format(-days, 'day');
        else if (minutes >= 60) age = relative.format(-Math.floor(minutes / 60), 'hour');
        else if (minutes) age = relative.format(-minutes, 'minute');
        else age = relative.format(0, 'second');
        groups.get(key).posts.push({
            ...post, age, editedLabel: timestamp.format(post.edited),
            scheduleLabel: post.scheduled ? timestamp.format(post.scheduled) : ''
        });
    }
    return Array.from(groups.values()).filter(group => group.posts.length);
}
