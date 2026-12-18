import { toLocalDateTimeInputValue } from './utils.module.mjs';
import { draftSearch } from './admin.draft.list.mjs';

const minute = 60000;
const day = 24 * 60 * minute;
const collapseKey = 'admin.scheduled.collapsed';

export const createDraftCalendar = () => ({
    view: { groups: [], next: null, count: 0 },
    filters: history.state?.scheduleFilters ?? { category: '', tag: '', from: '', to: '', period: 0 },
    month: new Date(history.state?.scheduleMonth ?? Date.now()),
    filtersOpen: false,
    categories: [],
    tags: [],
    updated: '',
    nextCollapsed: false,

    initCalendar() {
        this.filtersOpen = this.hasCalendarFilters();
        const labels = document.getElementById('localizedStrings').dataset;
        this.formatSchedule = createScheduleFormatter(labels.locale, labels);
        try {
            this.nextCollapsed = localStorage.getItem(collapseKey) === 'true';
        } catch {
            // Browser storage is optional.
        }
    },

    hasCalendarFilters() {
        const { category, tag, from, to } = this.filters;
        return !!(category || tag || from || to);
    },

    changeMonth(offset) {
        this.month = new Date(this.month.getFullYear(), this.month.getMonth() + offset, 1);
        this.refresh();
    },

    changeDate(input, field) {
        if (!input.reportValidity()) {
            input.value = this.filters[field];
            return;
        }
        this.filters[field] = input.value;
        this.setDates(this.filters.from, this.filters.to);
    },

    setDates(from, to, period = 0) {
        Object.assign(this.filters, { from, to, period });
        const anchor = from || to;
        if (anchor) {
            this.month = new Date(anchor + 'T12:00');
            this.filtersOpen = true;
        }
        this.refresh();
    },

    selectDay(key) {
        if (this.filters.from === key && this.filters.to === key) this.setDates('', '');
        else this.setDates(key, key);
    },

    selectPeriod(days) {
        const range = dateRange(new Date(), days);
        this.setDates(range.from, range.to, days);
    },

    clearFilters() {
        this.searchText = '';
        this.filters.category = this.filters.tag = '';
        this.setDates('', '');
    },

    refreshSchedule() {
        const now = new Date();
        if (this.filters.period) Object.assign(this.filters, dateRange(now, this.filters.period));
        this.view = this.formatSchedule(this.scheduledPosts, this.searchText, now, this.filters, this.month);
    },

    toggleNext() {
        this.nextCollapsed = !this.nextCollapsed;
        this.observeCounts();
        try {
            localStorage.setItem(collapseKey, String(this.nextCollapsed));
        } catch {
            // Retain the preference for this visit.
        }
    },

    updateScheduleOptions() {
        const options = (field, selected) => [...new Set(this.scheduledPosts.flatMap(post => post[field]).concat(selected).filter(Boolean))].sort((a, b) => a.localeCompare(b));
        this.categories = options('categories', this.filters.category);
        this.tags = options('tags', this.filters.tag);
        this.updated = new Date().toLocaleTimeString(this.label('locale'));
    }
});

export function adjustSchedule(date, option, now) {
    if (typeof option === 'number') return toLocalDateTimeInputValue(new Date(date.getTime() + option * 60 * minute).toISOString());
    const target = new Date(option === 'tomorrow' ? now : date);
    target.setDate(target.getDate() + (option === 'tomorrow' ? 1 : 7));
    // Preserve wall time even when it falls in a DST gap. The server validates it.
    return toLocalDateTimeInputValue(target.toISOString()).slice(0, 10) + toLocalDateTimeInputValue(date.toISOString()).slice(10);
}

export function sameDayPosts(posts, id, local) {
    const day = local.slice(0, 10);
    return posts.filter(post => post.id !== id && post.scheduled && localDay(post.scheduled) === day);
}

export function nextRefreshDelay(posts, now) {
    const future = posts.find(post => post.scheduled > now);
    const due = posts.some(post => post.scheduled && post.scheduled <= now);
    return Math.min(due ? 15000 : minute, future ? future.scheduled - now + 500 : minute);
}

export function scheduleCountdown(locale, labels) {
    const relative = new Intl.RelativeTimeFormat(locale, { style: 'short' });
    return function countdown(ms) {
        if (ms <= 0) return labels.reached;
        if (ms < minute) return labels.soon;
        if (ms >= day) return relative.format(Math.floor(ms / day), 'day');
        const minutes = Math.floor(ms / minute);
        if (minutes < 60) return relative.format(minutes, 'minute');
        const hours = Math.floor(minutes / 60);
        if (minutes % 60 === 0) return relative.format(hours, 'hour');
        return labels.duration.replace('{0}', hours).replace('{1}', minutes % 60);
    };
}

export function createScheduleFormatter(locale, labels) {
    const countdown = scheduleCountdown(locale, labels);
    const clock = new Intl.DateTimeFormat(locale, { hour: '2-digit', minute: '2-digit' });
    const calendar = new Intl.DateTimeFormat(locale, { dateStyle: 'full' });
    const full = new Intl.DateTimeFormat(locale, {
        year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', timeZoneName: 'shortOffset'
    });

    return function scheduleView(posts, search, now, filters = {}, month = now) {
        const { category, tag, from, to } = filters;
        const matches = new Map();
        let total = 0;
        const matchesSearch = draftSearch(search);
        const tomorrow = new Date(now);
        tomorrow.setDate(now.getDate() + 1);
        const groups = new Map();
        let next = null;
        let count = 0;
        for (const item of posts) {
            if (!matchesSearch(item)) continue;
            if (category && !item.categories.includes(category) || tag && !item.tags.includes(tag)) continue;
            total++;
            const date = item.scheduled;
            const dayKey = localDay(date);
            if (date) {
                if (!matches.has(dayKey)) matches.set(dayKey, []);
                matches.get(dayKey).push(clock.format(date) + ' · ' + item.title);
            }
            if ((from || to) && (!date || from && dayKey < from || to && dayKey > to)) continue;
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
                scheduleLabel: date ? full.format(date) : labels.missing,
                countdown: date ? countdown(date - now) : ''
            };
            if (!search.trim() && !category && !tag && !from && !to && !next && date > now) next = post;
            groups.get(key).posts.push(post);
            count++;
        }
        return { groups: [...groups.values()], next, count, calendar: buildCalendar(locale, matches, total, month, now) };
    };
}

function localDay(date) {
    return date ? toLocalDateTimeInputValue(date.toISOString()).slice(0, 10) : '';
}

export function dateRange(now, days) {
    if (!days) return { from: '', to: '' };
    const end = new Date(now);
    end.setDate(end.getDate() + days - 1);
    return { from: localDay(now), to: localDay(end) };
}

function buildCalendar(locale, matches, total, month, now) {
    const cursor = new Date(month.getFullYear(), month.getMonth(), 1, 12);
    const title = cursor.toLocaleDateString(locale, { month: 'long', year: 'numeric' });
    const weekday = new Intl.DateTimeFormat(locale, { weekday: 'short' });
    const full = new Intl.DateTimeFormat(locale, { dateStyle: 'full' });
    const today = localDay(now);
    cursor.setDate(1 - (cursor.getDay() + 6) % 7);
    const weekdays = [];
    const days = [];
    do {
        if (days.length < 7) weekdays.push(weekday.format(cursor));
        const key = localDay(cursor);
        const entries = matches.get(key) ?? [];
        days.push({
            key, number: cursor.getDate(), today: key === today, outside: cursor.getMonth() !== month.getMonth(),
            count: entries.length, label: [full.format(cursor), ...entries].join('\n')
        });
        cursor.setDate(cursor.getDate() + 1);
    } while (cursor.getMonth() === month.getMonth() || days.length % 7);
    const counts = { 0: total, 1: matches.get(today)?.length ?? 0, 7: 0, 30: 0 };
    const weekEnd = dateRange(now, 7).to;
    const monthEnd = dateRange(now, 30).to;
    for (const [key, entries] of matches) {
        if (key < today) continue;
        if (key <= weekEnd) counts[7] += entries.length;
        if (key <= monthEnd) counts[30] += entries.length;
    }
    return { title, weekdays, days, counts };
}
