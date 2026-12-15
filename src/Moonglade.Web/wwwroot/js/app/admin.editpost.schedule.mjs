import { getLocalizedString, parseUtcDate, toLocalDateTimeInputValue } from './utils.module.mjs';

export function createScheduleMixin() {
    return {
        enableSchedule: false,
        publishTime: '',
        publishFeedIncluded: true,
        retryPublish: false,
        scheduleInfoHtml: '',
        minScheduleDate: '',

        isScheduledPost() {
            return !!(this.formData.scheduledPublishTimeUtc || this.formData.scheduledPublishLocalTime);
        },

        initScheduleState() {
            if (this.isScheduledPost()) {
                this.enableSchedule = true;

                if (this.formData.scheduledPublishTimeUtc) {
                    this.formData.scheduledPublishLocalTime = toLocalDateTimeInputValue(
                        this.formData.scheduledPublishTimeUtc);
                }

                this.updateScheduleInfo();
            }
        },

        openPublishModal() {
            if (this.isSaving) return;
            if (!this.retryPublish) {
                this.enableSchedule = this.isScheduledPost();
                this.publishTime = this.formData.scheduledPublishLocalTime || '';
                this.publishFeedIncluded = this.formData.feedIncluded;
            }
            // Dismissal discards the selection unless a submit starts another retry.
            this.retryPublish = false;
            this.updateMinScheduleDate();
            const modal = bootstrap.Modal.getOrCreateInstance(document.getElementById('publishModal'));
            modal.show();
        },

        submitPublish() {
            if (this.isSaving || this.retryPublish) return;
            const dialog = document.getElementById('publishModal');
            if (this.enableSchedule && !dialog.querySelector('input[type=datetime-local]').reportValidity()) return;
            this.retryPublish = true;
            // Close synchronously so validation can focus the editor before another save starts.
            bootstrap.Modal.getInstance(dialog).hide();
            return this.savePost('publish');
        },

        updateMinScheduleDate() {
            this.minScheduleDate = toLocalDateTimeInputValue(new Date().toISOString());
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
