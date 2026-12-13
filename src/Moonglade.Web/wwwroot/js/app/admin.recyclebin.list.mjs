import { parseUtcDate, toLocalDateTimeInputValue } from './utils.module.mjs';

export function prepareDeletedPosts(posts, locale) {
    const format = new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short' });
    return posts.map(item => {
        const deleted = parseUtcDate(item.deletedAtUtc);
        const published = parseUtcDate(item.pubDateUtc);
        const created = parseUtcDate(item.createTimeUtc);
        const edited = parseUtcDate(item.lastModifiedUtc);
        const scheduled = parseUtcDate(item.scheduledPublishTimeUtc);
        const categories = item.categories ?? [];
        const tags = item.tags ?? [];
        return {
            id: item.id, title: item.title || item.slug, slug: item.slug, contentAbstract: item.contentAbstract,
            deleted, deletedAtUtc: item.deletedAtUtc ?? null, actor: item.deletedByAccountId || 'unknown',
            actorName: item.deletedByName?.trim(), deletedDay: deleted ? localDate(deleted) : '',
            deletedLabel: deleted ? format.format(deleted) : '',
            publishedLabel: published ? format.format(published) : '',
            status: item.postStatus, categories, tags,
            metadata: [categories.join(', '), tags.map(t => '#' + t).join(' ')].filter(Boolean).join(' · '),
            search: [item.title, item.slug, item.contentAbstract, ...categories, ...tags].join(' ').toLowerCase(),
            created, edited, scheduled,
            createdLabel: created ? format.format(created) : '—',
            editedLabel: edited ? format.format(edited) : '',
            scheduleLabel: scheduled ? format.format(scheduled) : ''
        };
    });
}

function localDate(date) {
    return toLocalDateTimeInputValue(date.toISOString()).slice(0, 10);
}

export function previousDays(now, days) {
    const start = new Date(now);
    start.setDate(start.getDate() - days + 1);
    return { from: localDate(start), to: localDate(now) };
}

export function deletedPostView(posts, { search, category, tag, status, sort, actor, from, to }, now = new Date()) {
    const terms = search.trim().toLowerCase().split(/\s+/);
    const counts = { All: 0, Published: 0, Draft: 0, Scheduled: 0 };
    const rows = posts.filter(post => {
        if (category && !post.categories.includes(category) || tag && !post.tags.includes(tag) ||
            actor && post.actor !== actor ||
            (from || to) && (!post.deletedDay || from && post.deletedDay < from || to && post.deletedDay > to) ||
            !terms.every(term => post.search.includes(term))) return false;
        counts.All++;
        counts[post.status]++;
        return status === 'All' || post.status === status;
    });
    const byDeletion = direction => (a, b) => a.deleted && b.deleted
        ? direction * (a.deleted - b.deleted) : Number(!!b.deleted) - Number(!!a.deleted);
    const compare = {
        deleted: byDeletion(-1),
        earliest: byDeletion(1),
        recent: (a, b) => (b.edited ?? b.created) - (a.edited ?? a.created),
        newest: (a, b) => b.created - a.created,
        oldest: (a, b) => a.created - b.created,
        title: (a, b) => a.title.localeCompare(b.title),
        reverse: (a, b) => b.title.localeCompare(a.title)
    }[sort];
    rows.sort((a, b) => compare(a, b) || a.id.localeCompare(b.id));
    const groups = new Map();
    const grouped = sort === 'deleted' || sort === 'earliest';
    const today = localDate(now);
    const yesterday = previousDays(now, 2).from;
    const week = previousDays(now, 7).from;
    const month = previousDays(now, 30).from;
    for (const post of rows) {
        let key = 'list';
        if (grouped) {
            const day = post.deletedDay;
            if (!day) key = 'unknownDate';
            else if (day >= today) key = 'today';
            else if (day === yesterday) key = 'yesterday';
            else if (day >= week) key = 'week';
            else if (day >= month) key = 'month';
            else key = 'older';
        }
        if (!groups.has(key)) groups.set(key, { key, posts: [] });
        groups.get(key).posts.push(post);
    }
    return { rows, counts, groups: [...groups.values()] };
}

export function restoreEffect(post, now) {
    if (post.status === 'Draft') return 'draft';
    if (post.status === 'Published') return 'public';
    if (!post.scheduled) return 'missing';
    return post.scheduled <= now ? 'overdue' : 'scheduled';
}

export function selectRows(selected, rows, checked) {
    const next = new Set(selected);
    for (const row of rows) {
        if (checked) next.add(row.id);
        else next.delete(row.id);
    }
    return [...next];
}

export function selectionRange(rows, anchor, id) {
    const start = rows.findIndex(row => row.id === anchor);
    const end = rows.findIndex(row => row.id === id);
    if (end < 0) return [];
    if (start < 0) return [rows[end]];
    return rows.slice(Math.min(start, end), Math.max(start, end) + 1);
}

export function restoreTotals(rows, asDraft, now) {
    const totals = { Published: 0, Scheduled: 0, Draft: 0 };
    for (const row of rows) {
        const effect = restoreEffect(row, now);
        const status = asDraft ? 'Draft' : effect === 'public' ? 'Published' : effect === 'scheduled' ? 'Scheduled' : 'Draft';
        totals[status]++;
    }
    return totals;
}
