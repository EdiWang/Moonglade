import { Alpine } from './alpine-init.mjs';
import { writeSchedule } from './admin.schedule.action.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';
import { createQuickOpen } from './admin.post.quick-open.mjs';
import { draftList, prepareDrafts } from './admin.draft.list.mjs';
import { createPostPreview } from './admin.post.preview.mjs';

const densityKey = 'admin.drafts.density';
const pinKey = 'admin.drafts.pins.' + getLocalizedString('account');
const collapseKey = 'admin.drafts.collapsed';

Alpine.data('draftManager', () => ({
    ...createQuickOpen(),
    ...createPostPreview('/api/post/drafts/'),
    pinned: [],
    inactive: history.state?.draftInactive ?? false,
    schedule: history.state?.draftSchedule ?? 'all',
    density: 'standard',
    previewItems: [],
    counts: {},
    countObserver: null,
    posts: [],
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
            if (post && (this.counts[post.id] === undefined || this.counts[post.id] === false)) {
                this.loadCounts([post.id]);
            }
        });
        this.$watch('searchText', () => this.refresh());
        this.$watch('inactive', () => this.refresh());
        this.$watch('schedule', () => this.refresh());
        this.$watch('sort', () => this.refresh());
        this.timer = setInterval(() => this.refresh(false), 60000);
        this.loadPosts();
    },

    destroy() {
        this.destroyFinder();
        this.closePreview();
        this.countObserver.disconnect();
        clearInterval(this.timer);
    },

    async loadPosts() {
        this.closePreview();
        this.counts = {};
        this.isLoading = true;
        this.failed = false;
        try {
            const data = await fetch2('/api/post/drafts', 'GET');
            this.posts = prepareDrafts(data.posts);
            this.refresh(false);
        } catch {
            this.failed = true;
        } finally {
            this.isLoading = false;
        }
        this.$nextTick(() => document.querySelector('.admin-main-body').scrollTop = history.state?.scrollTop ?? 0);
    },

    refresh(reset = true) {
        this.groups = draftList(this.posts, this.searchText, this.sort, new Date(), getLocalizedString('locale'), this.pinned, this.inactive, this.schedule);
        this.previewItems = this.groups.flatMap(group => group.posts);
        this.resume = this.inactive || this.searchText.trim() || this.schedule !== 'all' ? null : this.previewItems.find(post => post.id === this.posts[0]?.id);
        if (this.previewPost && !this.previewItems.some(post => post.id === this.previewPost.id)) this.closePreview();
        this.$nextTick(() => {
            this.countObserver.disconnect();
            document.querySelectorAll('[data-count-id]').forEach(element => {
                if (this.counts[element.dataset.countId] === undefined) this.countObserver.observe(element);
            });
        });
        if (reset) {
            history.replaceState({ ...history.state, draftSearch: this.searchText, draftSort: this.sort, draftInactive: this.inactive, draftSchedule: this.schedule, scrollTop: 0 }, '');
            document.querySelector('.admin-main-body').scrollTop = 0;
        }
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

    label: getLocalizedString,

    confirmAction(post, action) {
        const publish = action === 'publish';
        if (publish && !post.scheduled) return;
        const title = getLocalizedString(action);
        showConfirmModal({
            title,
            body: escapeHtml(getLocalizedString(publish ? 'confirmPublish' : 'confirmDelete')) + '<br><strong>' + escapeHtml(post.title) + '</strong>' +
                (post.scheduled ? '<br>' + escapeHtml(getLocalizedString('scheduledFor').replace('{0}', post.scheduleLabel)) : ''),
            confirmText: title,
            confirmClass: publish ? 'btn-accent' : 'btn-outline-danger',
            confirmIcon: publish ? 'bi-send' : 'bi-trash',
            onConfirm: async () => {
                try {
                    if (post.scheduled) {
                        await writeSchedule(post, action);
                    } else {
                        await fetch2('/api/post/' + post.id + '/recycle', 'DELETE');
                    }
                    if (this.pinned.includes(post.id)) this.savePins(this.pinned.filter(id => id !== post.id));
                    this.posts = this.posts.filter(item => item.id !== post.id);
                    this.refresh(false);
                    success(getLocalizedString(publish ? 'postPublished' : 'postDeleted'));
                } catch (err) {
                    if (err.status === 409) await this.loadPosts();
                    error(err.message || String(err));
                } finally {
                    hideConfirmModal();
                }
            }
        });
    }
}));
