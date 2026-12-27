import { formatDateString, toUtcDatePath } from './utils.module.mjs';
import { validPostSlug } from './admin.editpost.checks.mjs';

const pinKey = 'moonglade.postEditor.propertiesPinned';

export function previewPostUrl(base, slug, published, scheduled, now = new Date()) {
    if (!validPostSlug(slug)) return '';
    const path = toUtcDatePath(published || scheduled || now.toISOString());
    return path ? new URL(path + '/' + slug, base).href : '';
}

export function createPropertiesMixin() {
    return {
        propertiesOpen: false,
        propertiesPinned: false,
        createTimeUtc: null,
        publishedUtc: null,
        formatDateString,

        setupProperties() {
            try {
                this.propertiesPinned = localStorage.getItem(pinKey) === 'true';
            } catch { /* Storage may be disabled. */ }
            this.propertiesOpen = this.propertiesPinned;
            const form = document.getElementById('post-edit-form');
            let lastFocus;
            form.querySelector('.post-editor-main').addEventListener('focusin', event => {
                lastFocus = event.target;
            });
            this.restoreWritingFocus = () => {
                const target = lastFocus?.isConnected ? lastFocus : this.$refs.settingsButton;
                target.focus({ preventScroll: true });
            };
            // Native constraint validation focuses the first invalid input before Alpine flushes.
            form.addEventListener('invalid', event => {
                const field = event.target;
                if (!this.$refs.properties.contains(field)) return;
                if (field !== form.querySelector(':invalid')) {
                    event.preventDefault();
                    return;
                }
                if (this.focusMode) this.toggleFocus();
                this.propertiesOpen = true;
                this.$refs.properties.hidden = false;
                field.closest('details').open = true;
                field.scrollIntoView({ block: 'nearest' });
            }, true);
        },

        toggleProperties() {
            if (this.propertiesOpen) {
                this.closeProperties();
            } else {
                this.propertiesOpen = true;
                this.$nextTick(() => this.$refs.properties.focus({ preventScroll: true }));
            }
        },

        closeProperties(restoreFocus = true) {
            this.propertiesOpen = false;
            if (restoreFocus) this.$nextTick(() => this.restoreWritingFocus());
        },

        togglePin() {
            this.propertiesPinned = !this.propertiesPinned;
            try {
                localStorage.setItem(pinKey, String(this.propertiesPinned));
            } catch { /* Keep the choice for this page. */ }
        },

        urlPreview(base) {
            const schedule = this.formData.scheduledPublishLocalTime;
            const utc = this.formData.scheduledPublishTimeUtc || (schedule ? new Date(schedule).toISOString() : null);
            return previewPostUrl(new URL(base, location.origin), this.formData.slug, this.publishedUtc, utc);
        }
    };
}
