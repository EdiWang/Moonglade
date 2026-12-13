import { offerUndo } from './admin.recyclebin.batch.mjs';
import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString, toLocalDateTimeInputValue } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';
import { createQuickOpen } from './admin.post.quick-open.mjs';
import { createPostPreview } from './admin.post.preview.mjs';
import { dateRange, createScheduleFormatter, prepareSchedule, adjustSchedule, sameDayPosts, nextRefreshDelay } from './admin.scheduled.list.mjs';

const densityKey = 'admin.scheduled.density';
const collapseKey = 'admin.scheduled.collapsed';

Alpine.data('scheduledManager', () => ({
    ...createQuickOpen(),
    ...createPostPreview('/api/post/scheduled/'),
    previewItems: [],
    enabled: true,
    density: 'standard',
    editing: null,
    proposed: '',
    validation: '',
    revision: 0,
    dialog: null,
    posts: [],
    view: { groups: [], next: null, count: 0 },
    searchText: history.state?.scheduleSearch ?? '',
    filters: history.state?.scheduleFilters ?? { category: '', tag: '', from: '', to: '', period: 0 },
    month: new Date(history.state?.scheduleMonth ?? Date.now()),
    filtersOpen: false,
    categories: [],
    tags: [],
    updated: '',
    zone: Intl.DateTimeFormat().resolvedOptions().timeZone,
    collapsed: false,
    isLoading: true,
    failed: false,
    saving: false,
    timer: null,

    init() {
        this.initFinder();
        this.filtersOpen = this.filtered;
        const labels = document.getElementById('localizedStrings').dataset;
        this.enabled = labels.enabled === 'true';
        this.formatSchedule = createScheduleFormatter(labels.locale, labels, this.enabled);
        this.dialog = new bootstrap.Modal(this.$refs.reschedule);
        this.$refs.reschedule.addEventListener('hidden.bs.modal', () => {
            this.editing = null;
            this.proposed = '';
            this.validation = '';
        });
        this.$refs.reschedule.addEventListener('shown.bs.modal', () => this.$refs.localTime.focus());
        try {
            const density = localStorage.getItem(densityKey);
            if (['comfortable', 'compact'].includes(density)) this.density = density;
            this.collapsed = localStorage.getItem(collapseKey) === 'true';
        } catch {
            // Browser storage is optional.
        }
        this.$watch('searchText', () => this.applyFilters());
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
        this.dialog.dispose();
        this.revision++;
        clearTimeout(this.timer);
        document.removeEventListener('visibilitychange', this.onVisibility);
    },

    get filtered() {
        const { category, tag, from, to } = this.filters;
        return !!(category || tag || from || to);
    },

    applyFilters() {
        this.refresh();
        history.replaceState({
            ...history.state, scheduleSearch: this.searchText, scheduleFilters: { ...this.filters },
            scheduleMonth: this.month.getTime(), scrollTop: 0
        }, '');
        document.querySelector('.admin-main-body').scrollTop = 0;
    },

    changeMonth(offset) {
        this.month = new Date(this.month.getFullYear(), this.month.getMonth() + offset, 1);
        this.applyFilters();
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
        this.applyFilters();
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

    refresh() {
        const now = new Date();
        if (this.filters.period) Object.assign(this.filters, dateRange(now, this.filters.period));
        this.view = this.formatSchedule(this.posts, this.searchText, now, this.filters, this.month);
        this.previewItems = this.view.groups.flatMap(group => group.posts);
        if (this.previewPost) {
            const current = this.previewItems.find(item => item.id === this.previewPost.id);
            if (!current) this.closePreview();
            else if (current.lastModifiedUtc !== this.previewPost.lastModifiedUtc) this.preview(current);
            else this.previewPost = current;
        }
    },

    toggleNext() {
        this.collapsed = !this.collapsed;
        try {
            localStorage.setItem(collapseKey, String(this.collapsed));
        } catch {
            // Retain the preference for this visit.
        }
    },

    setDensity(value) {
        this.density = value;
        try {
            localStorage.setItem(densityKey, value);
        } catch {
            // Keep the selection for this visit.
        }
    },

    queueRefresh() {
        clearTimeout(this.timer);
        if (document.hidden) return;
        const delay = this.failed ? 30000 : nextRefreshDelay(this.posts, new Date(), this.enabled);
        this.timer = setTimeout(() => {
            if (!document.hidden && !this.saving) this.loadPosts();
        }, delay);
    },

    async loadPosts(scrollTop) {
        clearTimeout(this.timer);
        const revision = ++this.revision;
        this.isLoading = true;
        try {
            const response = await fetch2('/api/schedule/list', 'GET', null, { rawResponse: true });
            const posts = prepareSchedule(await response.json());
            if (revision !== this.revision) return;
            const enabled = response.headers.get('X-Scheduler-Enabled') === 'true';
            if (this.enabled !== enabled) {
                this.enabled = enabled;
                const labels = document.getElementById('localizedStrings').dataset;
                this.formatSchedule = createScheduleFormatter(labels.locale, labels, enabled);
            }
            this.posts = posts;
            const options = (field, selected) => [...new Set(posts.flatMap(post => post[field]).concat(selected).filter(Boolean))].sort((a, b) => a.localeCompare(b));
            this.categories = options('categories', this.filters.category);
            this.tags = options('tags', this.filters.tag);
            this.updated = new Date().toLocaleTimeString(getLocalizedString('locale'));
            this.failed = false;
        } catch {
            if (revision !== this.revision) return;
            this.failed = true;
        }
        this.isLoading = false;
        this.refresh();
        this.queueRefresh();
        if (scrollTop != null) this.$nextTick(() => document.querySelector('.admin-main-body').scrollTop = scrollTop);
    },

    openReschedule(post) {
        if (!post || this.saving) return;
        this.editing = post;
        this.proposed = toLocalDateTimeInputValue(post.scheduledPublishTimeUtc);
        this.validation = '';
        this.dialog.show();
    },

    adjust(option) {
        this.proposed = adjustSchedule(this.editing.date ?? new Date(), option, new Date());
        this.validation = '';
    },

    get stale() {
        if (!this.editing) return false;
        const current = this.posts.find(item => item.id === this.editing.id);
        return !current || current.scheduledPublishTimeUtc !== this.editing.scheduledPublishTimeUtc ||
            current.lastModifiedUtc !== this.editing.lastModifiedUtc;
    },

    get canReschedule() {
        return !this.saving && this.editing && !this.stale && !!this.proposed &&
            this.proposed !== toLocalDateTimeInputValue(this.editing.scheduledPublishTimeUtc);
    },

    get proposedSummary() {
        if (!this.proposed || !this.editing) return '';
        const target = new Date(this.proposed);
        if (!Number.isFinite(target.getTime()) || toLocalDateTimeInputValue(target.toISOString()) !== this.proposed) return '';
        const locale = getLocalizedString('locale');
        const time = new Intl.DateTimeFormat(locale, {
            year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', timeZoneName: 'shortOffset'
        }).format(target);
        const minutes = this.editing.date ? target.getTime() / 60000 - Math.floor(this.editing.date.getTime() / 60000) : 0;
        const hours = minutes % 60 === 0;
        const difference = new Intl.NumberFormat(locale, { style: 'unit', unit: hours ? 'hour' : 'minute', signDisplay: 'always' });
        return minutes ? time + ' (' + difference.format(hours ? minutes / 60 : minutes) + ')' : time;
    },

    get nearby() {
        if (!this.editing || !this.proposed) return [];
        return sameDayPosts(this.posts, this.editing.id, this.proposed);
    },

    localTime(date) {
        return date.toLocaleTimeString(getLocalizedString('locale'), { hour: '2-digit', minute: '2-digit' });
    },

    async submitSchedule() {
        if (!this.canReschedule) return;
        const post = this.editing;
        this.validation = '';
        try {
            await this.write(post, 'reschedule', {
                scheduledPublishLocalTime: this.proposed,
                clientTimeZoneId: this.zone
            });
            this.dialog.hide();
            success(getLocalizedString('rescheduled'));
        } catch (err) {
            this.validation = err.message || String(err);
        }
    },

    async write(post, action, changes = {}) {
        this.saving = true;
        clearTimeout(this.timer);
        this.revision++;
        this.isLoading = false;
        try {
            const response = await fetch2('/api/schedule/' + post.id + '/' + action, 'PUT', {
                expectedScheduleUtc: post.scheduledPublishTimeUtc,
                expectedModifiedUtc: post.lastModifiedUtc,
                ...changes
            }, { includeStatus: true, rawResponse: true });
            if (action === 'recycle') offerUndo(response, [post.id], () => this.loadPosts());
            await this.loadPosts();
        } catch (err) {
            if (err.status === 409) await this.loadPosts();
            throw err;
        } finally {
            this.saving = false;
            this.queueRefresh();
        }
    },

    confirmAction(post, action) {
        if (this.saving) return;
        const actions = {
            publish: ['postPublished', 'bi-send'],
            cancel: ['scheduleCancelled', 'bi-arrow-return-left'],
            recycle: ['postDeleted', 'bi-trash']
        };
        const [message, icon] = actions[action];
        const title = getLocalizedString(action);
        const details = [getLocalizedString('scheduledFor').replace('{0}', post.timestamp)];
        if (action === 'publish') details.push(getLocalizedString('confirmPublish'));
        showConfirmModal({
            title,
            body: '<strong class="text-break">' + escapeHtml(post.title) + '</strong><p class="mt-2 mb-0">' + details.map(escapeHtml).join('<br>') + '</p>',
            confirmText: title,
            confirmClass: action === 'recycle' ? 'btn-outline-danger' : 'btn-accent',
            confirmIcon: icon,
            onConfirm: async () => {
                if (this.saving) return;
                try {
                    await this.write(post, action);
                    if (action !== 'recycle') success(getLocalizedString(message));
                } catch (err) {
                    error(err.message || String(err));
                } finally {
                    hideConfirmModal();
                }
            }
        });
    }
}));
