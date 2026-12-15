import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString, toLocalDateTimeInputValue } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';
import { adjustSchedule, sameDayPosts } from './admin.draft.calendar.mjs';

function writeDraft(post, action, changes) {
    const expectedModifiedUtc = post.lastModifiedUtc ?? null;
    const options = { includeStatus: true };
    if (post.scheduled || action === 'schedule') {
        return fetch2(`/api/schedule/${post.id}/${action}`, 'PUT', {
            expectedScheduleUtc: post.scheduledPublishTimeUtc ?? null,
            expectedModifiedUtc,
            ...changes
        }, options);
    }
    if (action === 'recycle') {
        return fetch2(`/api/post/drafts/${post.id}/recycle`, 'PUT', { expectedModifiedUtc }, options);
    }
    if (action === 'publish') {
        return fetch2(`/api/post/${post.id}/publish`, 'PUT', null, options);
    }
    throw new RangeError(`Unsupported draft action: ${action}`);
}

export const createDraftActions = () => ({
    editing: null,
    proposed: '',
    validation: '',
    dialog: null,
    zone: Intl.DateTimeFormat().resolvedOptions().timeZone,
    saving: false,

    initDraftActions() {
        this.dialog = new bootstrap.Modal(this.$refs.reschedule);
        this.$refs.reschedule.addEventListener('hidden.bs.modal', () => {
            this.editing = null;
            this.proposed = '';
            this.validation = '';
        });
        this.$refs.reschedule.addEventListener('shown.bs.modal', () => this.$refs.localTime.focus());
    },

    openReschedule(post) {
        if (!post || this.saving) return;
        this.editing = post;
        this.proposed = toLocalDateTimeInputValue(post.scheduledPublishTimeUtc);
        this.validation = '';
        this.dialog.show();
    },

    adjust(option) {
        const now = new Date();
        this.proposed = adjustSchedule(this.editing.scheduled ?? now, option, now);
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
        const minutes = this.editing.scheduled ? target.getTime() / 60000 - Math.floor(this.editing.scheduled.getTime() / 60000) : 0;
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
            await this.write(post, post.scheduled ? 'reschedule' : 'schedule', {
                scheduledPublishLocalTime: this.proposed,
                clientTimeZoneId: this.zone
            });
            this.dialog.hide();
            success(getLocalizedString(post.scheduled ? 'rescheduled' : 'saved'));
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
            await writeDraft(post, action, changes);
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
        if (post.scheduled) details.push(getLocalizedString('scheduledFor').replace('{0}', post.scheduleLabel));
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
