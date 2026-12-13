import { parseUtcDate } from './utils.module.mjs';

export function prepareDeletedPosts(posts, locale) {
    const format = new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short' });
    return posts.map(item => {
        const created = parseUtcDate(item.createTimeUtc);
        const edited = parseUtcDate(item.lastModifiedUtc);
        const scheduled = parseUtcDate(item.scheduledPublishTimeUtc);
        const categories = item.categories ?? [];
        const tags = item.tags ?? [];
        return {
            id: item.id, title: item.title || item.slug, slug: item.slug, abstract: item.contentAbstract,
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

export function deletedPostView(posts, { search, category, tag, status, sort }) {
    const terms = search.trim().toLowerCase().split(/\s+/);
    const counts = { All: 0, Published: 0, Draft: 0, Scheduled: 0 };
    const rows = posts.filter(post => {
        if (category && !post.categories.includes(category) || tag && !post.tags.includes(tag) ||
            !terms.every(term => post.search.includes(term))) return false;
        counts.All++;
        counts[post.status]++;
        return status === 'All' || post.status === status;
    });
    const compare = {
        recent: (a, b) => (b.edited ?? b.created) - (a.edited ?? a.created),
        newest: (a, b) => b.created - a.created,
        oldest: (a, b) => a.created - b.created,
        title: (a, b) => a.title.localeCompare(b.title),
        reverse: (a, b) => b.title.localeCompare(a.title)
    }[sort];
    rows.sort((a, b) => compare(a, b) || a.id.localeCompare(b.id));
    return { rows, counts };
}

export function restoreEffect(post, now) {
    if (post.status === 'Draft') return 'draft';
    if (post.status === 'Published') return 'public';
    if (!post.scheduled) return 'missing';
    return post.scheduled <= now ? 'overdue' : 'scheduled';
}
