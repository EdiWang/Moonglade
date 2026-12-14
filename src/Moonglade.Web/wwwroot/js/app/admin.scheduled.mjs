import { writeSchedule } from './admin.schedule.action.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString, toLocalDateTimeInputValue } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';
import { dateRange, createScheduleFormatter, adjustSchedule, sameDayPosts } from './admin.scheduled.list.mjs';

const collapseKey = 'admin.scheduled.collapsed';

export const createScheduleTools = () => ({
    editing: null,
    proposed: '',
    validation: '',
    revision: 0,
    dialog: null,
    scheduledPosts: [],
    view: { groups: [], next: null, count: 0 },
    filters: history.state?.scheduleFilters ?? { category: '', tag: '', from: '', to: '', period: 0 },
    month: new Date(history.state?.scheduleMonth ?? Date.now()),
    filtersOpen: false,
    categories: [],
    tags: [],
    updated: '',
    zone: Intl.DateTimeFormat().resolvedOptions().timeZone,
    nextCollapsed: false,
    saving: false,

    initSchedule() {
        this.filtersOpen = this.filtered;
        const labels = document.getElementById('localizedStrings').dataset;
        this.formatSchedule = createScheduleFormatter(labels.locale, labels);
        this.dialog = new bootstrap.Modal(this.$refs.reschedule);
        this.$refs.reschedule.addEventListener('hidden.bs.modal', () => {
            this.editing = null;
            this.proposed = '';
            this.validation = '';
        });
        this.$refs.reschedule.addEventListener('shown.bs.modal', () => this.$refs.localTime.focus());
        try {
            this.nextCollapsed = localStorage.getItem(collapseKey) === 'true';
        } catch {
            // Browser storage is optional.
        }
    },

    get filtered() {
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
        this.previewItems = this.view.groups.flatMap(group => group.posts);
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
        this.updated = new Date().toLocaleTimeString(getLocalizedString('locale'));
    },

    openReschedule(post) {
        if (!post || this.saving) return;
        this.editing = post.scheduled ? { ...post, date: post.scheduled, timestamp: post.scheduleLabel } : post;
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
        return sameDayPosts(this.scheduledPosts, this.editing.id, this.proposed);
    },

    localTime(date) {
        return date.toLocaleTimeString(getLocalizedString('locale'), { hour: '2-digit', minute: '2-digit' });
    },

    async submitSchedule() {
        if (!this.canReschedule) return;
        const post = this.editing;
        this.validation = '';
        try {
            await this.write(post, post.date ? 'reschedule' : 'schedule', {
                scheduledPublishLocalTime: this.proposed,
                clientTimeZoneId: this.zone
            });
            this.dialog.hide();
            success(getLocalizedString(post.date ? 'rescheduled' : 'saved'));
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
            if (post.scheduledPublishTimeUtc || action === 'schedule') {
                await writeSchedule(post, action, changes);
            } else if (action === 'recycle') {
                await fetch2(`/api/post/drafts/${post.id}/recycle`, 'PUT', {
                    expectedModifiedUtc: post.lastModifiedUtc ?? null
                }, { includeStatus: true });
            } else if (action === 'publish') {
                await fetch2(`/api/post/${post.id}/publish`, 'PUT', null, { includeStatus: true });
            } else {
                throw new RangeError(`Unsupported draft action: ${action}`);
            }
            if (['publish', 'recycle'].includes(action) && this.pinned.includes(post.id))
                this.savePins(this.pinned.filter(id => id !== post.id));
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
        const details = [];
        if (post.scheduledPublishTimeUtc) details.push(getLocalizedString('scheduledFor').replace('{0}', post.scheduleLabel || post.timestamp));
        if (action === 'recycle') details.push(getLocalizedString('confirmDelete'));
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
                    success(getLocalizedString(message));
                } catch (err) {
                    error(err.message || String(err));
                } finally {
                    hideConfirmModal();
                }
            }
        });
    }
});
