import { getLocalizedString, parseUtcDate, toLocalDateTimeInputValue } from './utils.module.mjs';
import { adjustSchedule, sameDayPosts, scheduleCountdown } from './admin.draft.calendar.mjs?v=2';
import { prepareDrafts, scheduledDrafts } from './admin.draft.list.mjs';
import { writeSchedule } from './admin.schedule.mjs';
import { publishIssues } from './admin.editpost.checks.mjs';

export function validPublishTime(value, now) {
    const date = new Date(value);
    if (!(date > now) || toLocalDateTimeInputValue(date.toISOString()) !== value) return false;
    // Date picks the first occurrence of a repeated local minute. Reject both, like the resolver.
    const tomorrow = new Date(date);
    tomorrow.setDate(date.getDate() + 1);
    const delta = tomorrow.getTimezoneOffset() - date.getTimezoneOffset();
    return delta <= 0 || toLocalDateTimeInputValue(new Date(+date + delta * 60000).toISOString()) !== value;
}

export function createScheduleMixin(request) {
    let clock, revision = 0, countdown, full, short;
    return {
        enableSchedule: false,
        publishTime: '',
        publishFeedIncluded: true,
        publishPending: false,
        panelOpen: false,
        scheduleInfoHtml: '',
        minScheduleDate: '',
        publishNow: Date.now(),
        scheduledPosts: [],
        scheduleState: '',
        confirmingCancel: false,
        publishError: '',

        isScheduledPost() {
            return !!(this.formData.scheduledPublishTimeUtc || this.formData.scheduledPublishLocalTime);
        },

        initScheduleState() {
            if (this.formData.scheduledPublishTimeUtc) {
                this.formData.scheduledPublishLocalTime = toLocalDateTimeInputValue(this.formData.scheduledPublishTimeUtc);
            }
            this.updateScheduleInfo();
        },

        issues() {
            if (!this.panelOpen) return { errors: [], suggestions: [] };
            return publishIssues(this.formData, this.tagInput.values, this.categoryInput.values);
        },

        focusIssue(key) {
            this.closePublishPanel();
            this.splitOutline = false;
            const main = key === 'body' || key === 'title';
            if (main) {
                if (!this.propertiesPinned || this.viewMode === 'split') this.closeProperties(false);
                if (key === 'body' && this.viewMode === 'preview') this.setView('edit');
            } else {
                this.propertiesOpen = true;
            }
            this.$nextTick(() => {
                if (key === 'body') return this.focusEditor();
                const id = key === 'noTags' || key === 'tags' ? 'tags-input' : key === 'categories' ? 'categories-input' : key;
                const field = document.getElementById('post-' + id);
                const section = field.closest('details');
                if (section) section.open = true;
                field.focus({ preventScroll: true });
                field.scrollIntoView({ block: 'nearest' });
            });
        },

        openPublishPanel() {
            if (this.isSaving || this.conflict) return;
            this.syncEditorContent();
            this.tagInput.commit();
            this.categoryInput.commit();
            this.isFormDirty = this.hasUnsavedChanges();
            if (!this.publishPending) {
                this.enableSchedule = this.isScheduledPost();
                this.publishTime = this.formData.scheduledPublishLocalTime || '';
                this.publishFeedIncluded = this.formData.feedIncluded;
                this.publishPending = true;
            }
            const labels = document.getElementById('localizedStrings').dataset;
            countdown = scheduleCountdown(labels.locale, labels);
            full = new Intl.DateTimeFormat(labels.locale, {
                year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', timeZoneName: 'shortOffset'
            });
            short = new Intl.DateTimeFormat(labels.locale, { hour: '2-digit', minute: '2-digit' });
            this.refreshPublishClock();
            clock = setInterval(() => this.refreshPublishClock(), 15000);
            this.publishError = '';
            this.confirmingCancel = false;
            this.panelOpen = true;
            this.$refs.publishPanel.showModal();
            this.$refs.publishBody.scrollTop = 0;
            if (this.enableSchedule) this.loadSchedule();
        },

        closePublishPanel(discard = false) {
            this.panelOpen = false;
            clearInterval(clock);
            revision++;
            this.scheduleState = '';
            this.scheduledPosts = [];
            if (discard) this.publishPending = false;
            this.$refs.publishPanel.close();
        },

        refreshPublishClock() {
            this.publishNow = Date.now();
            this.minScheduleDate = toLocalDateTimeInputValue(new Date(this.publishNow).toISOString());
        },

        selectTiming(scheduled) {
            this.enableSchedule = scheduled;
            if (!scheduled) return;
            if (!this.publishTime) this.adjustTime(1);
            if (!this.scheduleState) this.loadSchedule();
        },

        adjustTime(option) {
            const now = new Date();
            const saved = parseUtcDate(this.formData.scheduledPublishTimeUtc) ?? new Date(this.formData.scheduledPublishLocalTime);
            this.publishTime = adjustSchedule(saved > now ? saved : now, option, now);
        },

        timeInvalid() {
            return this.enableSchedule && !validPublishTime(this.publishTime, this.publishNow);
        },

        publishSummary() {
            if (!this.panelOpen || this.timeInvalid()) return '';
            const date = new Date(this.enableSchedule ? this.publishTime : this.publishNow);
            return full.format(date) + (this.enableSchedule ? ' · ' + countdown(date - this.publishNow) : '');
        },

        async loadSchedule() {
            const current = ++revision;
            this.scheduleState = 'loading';
            try {
                const data = await request('/api/post/drafts', 'GET');
                if (revision !== current) return;
                this.scheduledPosts = scheduledDrafts(prepareDrafts(data.posts, this.getString('untitled')));
                this.scheduleState = 'ready';
            } catch {
                if (revision === current) this.scheduleState = 'failed';
            }
        },

        sameDay() {
            if (this.timeInvalid() || !this.publishTime) return [];
            return sameDayPosts(this.scheduledPosts, this.postId, this.publishTime)
                .map(post => ({ id: post.id, label: short.format(post.scheduled) + ' · ' + post.title }));
        },

        async submitPublish() {
            this.refreshPublishClock();
            if (this.isSaving || this.conflict || this.timeInvalid() || this.issues().errors.length) return;
            this.publishError = '';
            await this.savePost('publish');
        },

        async cancelSchedule() {
            if (!this.confirmingCancel || this.isSaving || this.conflict || !this.isScheduledPost()) return;
            this.syncEditorContent();
            if (this.hasUnsavedChanges() || this.pendingUploads) return;
            this.isSaving = true;
            this.publishError = '';
            try {
                const post = this.formData;
                await writeSchedule(request, {
                    id: this.postId, lastModifiedUtc: post.lastModifiedUtc,
                    scheduledPublishTimeUtc: post.scheduledPublishTimeUtc ?? new Date(post.scheduledPublishLocalTime).toISOString()
                }, 'cancel');
                // The calendar endpoint returns 204. Reload the new draft version before allowing autosave.
                location.reload();
            } catch (err) {
                this.isSaving = false;
                if (err.status === 409) {
                    this.conflict = true;
                    this.closePublishPanel();
                } else {
                    this.publishError = err.message || String(err);
                }
            }
        },

        updateScheduleInfo() {
            if (this.isScheduledPost()) {
                let displayTime;

                if (this.formData.scheduledPublishLocalTime) {
                    displayTime = new Date(this.formData.scheduledPublishLocalTime).toLocaleString();
                } else if (this.formData.scheduledPublishTimeUtc) {
                    const utcDate = parseUtcDate(this.formData.scheduledPublishTimeUtc);
                    displayTime = utcDate
                        ? utcDate.toLocaleString()
                        : this.formData.scheduledPublishTimeUtc;
                }

                const scheduleText = getLocalizedString('scheduledFor').replace('{0}', displayTime);
                this.scheduleInfoHtml = `<i class="bi-clock"></i> <span>${scheduleText}</span>`;
            } else {
                this.scheduleInfoHtml = '';
            }
        }
    };
}
