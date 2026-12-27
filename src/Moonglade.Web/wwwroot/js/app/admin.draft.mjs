import { Alpine } from './alpine-init.mjs';
import { createDraftActions } from './admin.draft.actions.mjs';
import { createDraftCalendar, nextRefreshDelay } from './admin.draft.calendar.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString } from './utils.module.mjs';
import { error } from './toastService.mjs';
import { createQuickOpen } from './admin.post.quick-open.mjs';
import { draftFilter, draftList, prepareDrafts, scheduledDrafts } from './admin.draft.list.mjs';
import { createPostPreview } from './admin.post.preview.mjs';

const densityKey = 'admin.drafts.density';
const pinKey = 'admin.drafts.pins.' + getLocalizedString('account');
const collapseKey = 'admin.drafts.collapsed';

Alpine.data('draftManager', () => Object.assign(createDraftActions(), createDraftCalendar(), {
    ...createQuickOpen(),
    ...createPostPreview('/api/post/drafts/'),
    pinned: [],
    inactive: history.state?.draftInactive ?? false,
    schedule: draftFilter(location.search),
    density: 'standard',
    previewItems: [],
    filterTotal: 0,
    counts: {},
    countObserver: null,
    posts: [],
    scheduledPosts: [],
    revision: 0,
    groups: [],
    resume: null,
    collapsed: false,
    isLoading: true,
    failed: false,
    searchText: history.state?.draftSearch ?? '',
    sort: history.state?.draftSort ?? 'recent',
    timer: null,

    init() {
        this.initFinder();
        this.initCalendar();
        this.initDraftActions();
        this.countObserver = new IntersectionObserver(entries => {
            const ids = new Set();
            for (const entry of entries) {
                if (!entry.isIntersecting) continue;
                this.countObserver.unobserve(entry.target);
                const id = entry.target.dataset.countId;
                if (id && this.counts[id] === undefined) ids.add(id);
            }
            if (ids.size) this.loadCounts([...ids]);
        });
        try {
            const density = localStorage.getItem(densityKey);
            if (['compact', 'comfortable'].includes(density)) this.density = density;
            if (getLocalizedString('account')) {
                const pins = JSON.parse(localStorage.getItem(pinKey) || '[]');
                if (Array.isArray(pins)) this.pinned = pins.filter(id => typeof id === 'string');
            }
            this.collapsed = localStorage.getItem(collapseKey) === 'true';
        } catch {
            // Browser storage is optional.
        }
        this.$watch('previewPost', post => {
            this.observeCounts();
            if (post && (this.counts[post.id] === undefined || this.counts[post.id] === false)) {
                this.loadCounts([post.id]);
            }
        });
        this.$watch('searchText', () => this.refresh());
        this.$watch('inactive', () => this.refresh());
        this.$watch('sort', () => this.refresh());
        this.onVisibility = () => {
            clearTimeout(this.timer);
            if (!document.hidden && !this.saving) this.loadPosts();
        };
        document.addEventListener('visibilitychange', this.onVisibility);
        this.loadPosts(history.state?.scrollTop ?? 0);
    },

    destroy() {
        this.destroyFinder();
        this.closePreview();
        this.countObserver.disconnect();
        this.dialog.dispose();
        this.revision++;
        clearTimeout(this.timer);
        document.removeEventListener('visibilitychange', this.onVisibility);
    },

    selectFilter(filter) {
        if (this.schedule === filter) return;
        this.closePreview();
        this.schedule = filter;
        this.refresh();
    },

    queueRefresh() {
        clearTimeout(this.timer);
        if (document.hidden) return;
        const delay = this.failed ? 30000 : nextRefreshDelay(this.scheduledPosts, new Date());
        this.timer = setTimeout(() => {
            if (!document.hidden && !this.saving) this.loadPosts();
        }, delay);
    },

    async loadPosts(scrollTop) {
        clearTimeout(this.timer);
        const revision = ++this.revision;
        this.isLoading = true;
        try {
            const data = await fetch2('/api/post/drafts', 'GET');
            if (revision !== this.revision) return;
            const versions = new Map(this.posts.map(p => [p.id, p.lastModifiedUtc]));
            const counts = {};
            for (const post of data.posts) {
                if (versions.get(post.id) === post.lastModifiedUtc && typeof this.counts[post.id] === 'number')
                    counts[post.id] = this.counts[post.id];
            }
            this.counts = counts;
            this.posts = prepareDrafts(data.posts, getLocalizedString('untitled'));
            this.scheduledPosts = scheduledDrafts(this.posts);
            this.updateScheduleOptions();
            this.failed = false;
        } catch {
            if (revision !== this.revision) return;
            this.failed = true;
        }
        this.isLoading = false;
        this.refresh(false);
        this.queueRefresh();
        if (scrollTop != null) this.$nextTick(() => document.querySelector('.admin-main-body').scrollTop = scrollTop);
    },

    refresh(reset = true) {
        if (this.schedule === 'scheduled') {
            this.filterTotal = this.scheduledPosts.length;
            this.refreshSchedule();
            this.previewItems = this.view.groups.flatMap(group => group.posts);
        } else {
            this.filterTotal = this.schedule === 'all' ? this.posts.length : this.posts.length - this.scheduledPosts.length;
            this.groups = draftList(this.posts, this.searchText, this.sort, new Date(), getLocalizedString('locale'), this.pinned, this.inactive, this.schedule);
            this.previewItems = this.groups.flatMap(group => group.posts);
            const latest = this.posts.find(post => this.schedule === 'all' || !post.scheduled);
            this.resume = this.inactive || this.searchText.trim() ? null : this.previewItems.find(post => post.id === latest?.id);
        }
        if (this.previewPost) {
            const current = this.previewItems.find(item => item.id === this.previewPost.id);
            if (!current) this.closePreview();
            else if (current.lastModifiedUtc !== this.previewPost.lastModifiedUtc) this.preview(current);
            else this.previewPost = current;
        }
        this.observeCounts();
        if (reset) {
            const url = new URL(location.href);
            if (this.schedule === 'all') url.searchParams.delete('filter');
            else url.searchParams.set('filter', this.schedule);
            history.replaceState({
                ...history.state, draftSearch: this.searchText, draftSort: this.sort, draftInactive: this.inactive,
                scheduleFilters: { ...this.filters }, scheduleMonth: this.month.getTime(), scrollTop: 0
            }, '', url);
            document.querySelector('.admin-main-body').scrollTop = 0;
        }
    },

    observeCounts() {
        this.$nextTick(() => {
            this.countObserver.disconnect();
            document.querySelectorAll('[data-count-id]').forEach(element => {
                if (this.counts[element.dataset.countId] === undefined) this.countObserver.observe(element);
            });
        });
    },

    async loadCounts(ids) {
        const counts = this.counts;
        for (const id of ids) counts[id] = null;
        while (ids.length && this.counts === counts) {
            const batch = ids.splice(0, 24);
            try {
                const result = await fetch2('/api/post/drafts/word-counts', 'POST', batch);
                for (const id of batch) counts[id] = result[id] ?? false;
            } catch {
                for (const id of batch) counts[id] = false;
            }
        }
    },

    wordLabel(id) {
        const value = this.counts[id];
        if (typeof value !== 'number') return value === false ? '—' : '…';
        return getLocalizedString(value === 1 ? 'oneWord' : 'words').replace('{0}', value.toLocaleString(getLocalizedString('locale')));
    },

    togglePin(post) {
        const pins = this.pinned.includes(post.id) ? this.pinned.filter(id => id !== post.id) : [...this.pinned, post.id];
        if (this.savePins(pins)) {
            this.refresh(false);
            this.$nextTick(() => document.getElementById('post-' + post.id)?.querySelector('.post-title')?.focus());
        }
    },

    savePins(ids) {
        try {
            if (!getLocalizedString('account')) throw new Error();
            localStorage.setItem(pinKey, JSON.stringify(ids));
            this.pinned = ids;
            return true;
        } catch {
            error(getLocalizedString('pinsError'));
            return false;
        }
    },

    setDensity(value) {
        this.density = value;
        try {
            localStorage.setItem(densityKey, value);
        } catch {
            // Keep the current density for this visit.
        }
    },

    toggleResume() {
        this.collapsed = !this.collapsed;
        this.refresh(false);
        try {
            localStorage.setItem(collapseKey, String(this.collapsed));
        } catch {
            // Keep the current state for this visit.
        }
    },

    label: getLocalizedString
}));
