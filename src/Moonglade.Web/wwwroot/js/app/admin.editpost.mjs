import { createPropertiesMixin } from './admin.editpost.properties.mjs';
import { estimateWordCount } from './admin.editpost.stats.mjs';
import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { success, error } from './toastService.mjs';
import { keepAlive } from './admin.editor.module.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';
import { getLocalizedString, parseUtcDate } from './utils.module.mjs';
import { createSlugMixin } from './admin.editpost.slug.mjs';
import { createEditorMixin } from './admin.editpost.editor.mjs?v=3';
import { createTagInput, loadTagNames } from './admin.tag-input.mjs';
import { createScheduleMixin } from './admin.editpost.schedule.mjs?v=4';
import { createFormMixin } from './admin.editpost.form.mjs?v=4';

const AUTO_SAVE_INTERVAL_MS = 60 * 1000;
const AUTO_SAVE_STORAGE_KEY = 'moonglade.postEditor.autoSaveEnabled';

Alpine.data('postEditor', () => ({
    postId: null,
    isLoading: true,
    isSaving: false,
    wordCount: 0,
    categories: [],
    languages: [],
    autoSaveTimerId: null,
    lastSavedSnapshot: '',

    formData: {
        postId: '',
        title: '',
        slug: '',
        author: '',
        editorContent: '',
        postStatus: 'Draft',
        enableComment: true,
        feedIncluded: true,
        featured: false,
        isOutdated: false,
        containsAiAssistedContent: false,
        languageCode: '',
        abstract: '',
        keywords: '',
        publishDate: null,
        scheduledPublishLocalTime: null,
        scheduledPublishTimeUtc: null,
        clientTimeZoneId: '',
        lastModifiedUtc: null,
        contentType: ''
    },

    ...createPropertiesMixin(),
    ...createSlugMixin(),
    ...createEditorMixin(),
    tagInput: createTagInput(),
    categoryInput: createTagInput(true),
    ...createScheduleMixin(),
    ...createFormMixin(),

    async init() {
        const pathSegments = window.location.pathname.split('/');
        const idFromPath = pathSegments[pathSegments.length - 1];

        if (idFromPath && idFromPath !== 'edit' && idFromPath !== window.emptyGuid) {
            this.postId = idFromPath;
        }

        this.formData.clientTimeZoneId = Intl.DateTimeFormat().resolvedOptions().timeZone;

        await this.loadMeta();

        this.categoryInput.options = this.categories;
        if (this.postId) {
            await this.loadPostData();
        }

        loadTagNames().then(names => this.tagInput.options = names);
        // Capture the loaded values before the title becomes editable during editor startup.
        this.lastSavedSnapshot = this.createPostSnapshot();
        this.isLoading = false;

        this.$nextTick(async () => {
            try {
                await this.initEditor();
            } catch {
                this.reportEditorError();
                return;
            }
            this.updateMinScheduleDate();
            this.initScheduleState();
            this.setupKeyboardShortcuts();
            this.setupDirtyFormWarning();
            this.setupAutoSave();
            this.setupWordCount();
            this.setupProperties();
            keepAlive();
        });
    },

    reportEditorError() {
        error(this.getString('editorLoadFailed'));
    },

    setupWordCount() {
        const refresh = () => {
            this.wordCount = estimateWordCount(this.formData.editorContent, this.formData.contentType);
        };
        refresh();
        let timer;
        const schedule = () => {
            clearTimeout(timer);
            timer = setTimeout(refresh, 300);
        };
        this.$watch('formData.editorContent', schedule);
        this.$watch('formData.contentType', schedule);
    },

    async loadMeta() {
        try {
            const meta = await fetch2('/api/post/meta', 'GET');
            if (meta) {
                this.categories = meta.categories || [];
                this.languages = meta.languages || [];

                if (!this.postId) {
                    this.formData.author = meta.defaultAuthor || '';
                    this.formData.contentType = meta.editorChoice || 'html';
                }

                if (this.languages.length > 0 && !this.formData.languageCode) {
                    this.formData.languageCode = this.languages[0].value;
                }
            }
        } catch (err) {
            error(err);
        }
    },

    async loadPostData() {
        if (!this.postId) return;

        try {
            const data = await fetch2(`/api/post/${this.postId}`, 'GET');
            if (!data) return;

            this.createTimeUtc = data.createTimeUtc;
            this.publishedUtc = data.publishDate;
            this.tagInput.reset((data.tags || '').split(',').filter(tag => tag.trim()));
            this.categoryInput.reset(data.selectedCatIds || [], this.categories);
            this.formData = {
                ...this.formData,
                postId: data.postId || '',
                title: data.title || '',
                slug: data.slug || '',
                author: data.author || '',
                editorContent: data.editorContent || '',
                postStatus: data.postStatus || 'Draft',
                enableComment: data.enableComment ?? true,
                feedIncluded: data.feedIncluded ?? true,
                featured: data.featured ?? false,
                isOutdated: data.isOutdated ?? false,
                containsAiAssistedContent: data.containsAiAssistedContent ?? false,
                languageCode: data.languageCode || '',
                abstract: data.contentAbstract || '',
                keywords: data.keywords || '',
                publishDate: data.publishDate ? data.publishDate.substring(0, 10) : null,
                scheduledPublishTimeUtc: data.scheduledPublishTimeUtc || null,
                lastModifiedUtc: data.lastModifiedUtc || null,
                contentType: data.contentType || 'html'
            };

            // Determine warnSlugModification: post published > 3 days ago
            if (data.publishDate) {
                const pubDate = parseUtcDate(data.publishDate);
                if (pubDate) {
                    const daysSincePublish = (Date.now() - pubDate.getTime()) / (1000 * 60 * 60 * 24);
                    this.warnSlugModification = !!data.slug && daysSincePublish > 3;
                }
            }
        } catch (err) {
            error(err);
        }
    },

    getString(key) {
        return getLocalizedString(key);
    },

    createPostRequestData() {
        return {
            postId: this.formData.postId || window.emptyGuid,
            title: this.formData.title,
            slug: this.formData.slug,
            author: this.formData.author,
            editorContent: this.formData.editorContent,
            postStatus: this.formData.postStatus,
            action: 'Save',
            enableComment: this.formData.enableComment,
            feedIncluded: this.formData.feedIncluded,
            featured: this.formData.featured,
            isOutdated: this.formData.isOutdated,
            containsAiAssistedContent: this.formData.containsAiAssistedContent,
            languageCode: this.formData.languageCode,
            abstract: this.formData.abstract,
            keywords: this.formData.keywords,
            tags: this.tagInput.values.join(','),
            selectedCatIds: this.categoryInput.values,
            publishDate: this.formData.publishDate,
            clientTimeZoneId: this.formData.clientTimeZoneId,
            lastModifiedUtc: this.formData.lastModifiedUtc || null,
            contentType: this.formData.contentType
        };
    },

    createPostSnapshot({ postId, lastModifiedUtc, action, scheduledPublishLocalTime, ...snapshot } = this.createPostRequestData()) {
        return JSON.stringify(snapshot);
    },

    validatePostForm(reportInvalid, draft) {
        const form = document.getElementById('post-edit-form');
        const fields = form.querySelectorAll('[data-publish-required]');
        for (const field of fields) {
            field.setCustomValidity(!draft && !field.value.trim() ? this.getString('incompletePost') : '');
        }
        try {
            if (reportInvalid ? !form.reportValidity() : form.querySelector(':invalid')) return false;
        } finally {
            // A failed publication must not block the next ordinary draft save.
            for (const field of fields) field.setCustomValidity('');
        }

        const { title, editorContent, contentType } = this.formData;
        const body = contentType === 'html'
            ? editorContent.replace(/<\/?(?:p|br|div|span|strong|em|h[1-6]|ul|ol|li|blockquote|pre|code)\b[^>]*>|&nbsp;|&#160;|[\u200B\uFEFF]/gi, '')
            : editorContent;
        if (body.trim() || (draft && title.trim())) return true;
        if (reportInvalid) error(this.getString(draft ? 'emptyDraft' : 'pleaseEnterContent'));
        return false;
    },

    confirmUpdate(action) {
        const scheduled = this.isScheduledPost();
        const title = this.getString(scheduled ? 'updateScheduled' : 'updatePublished');
        const message = scheduled
            ? this.getString('scheduledFor').replace('{0}', new Date(this.formData.scheduledPublishLocalTime).toLocaleString())
            : this.getString('updateWarning');
        showConfirmModal({
            title,
            body: escapeHtml(message),
            confirmText: action === 'preview' ? this.getString('updatePreview') : title,
            confirmClass: 'btn-accent',
            onConfirm: () => {
                hideConfirmModal();
                this.savePost(action);
            }
        });
    },

    async savePost(action) {
        if (this.isLoading || this.isSaving || !this.editorReady || this.switchingFormat) return;
        const automatic = action === 'autoSave';
        if (automatic && !this.isDraftPost()) return;

        this.syncEditorContent();
        if (this.tagInput.composing || this.categoryInput.composing) return;
        if (!automatic) {
            this.tagInput.commit();
            this.categoryInput.commit();
        }
        if (!this.validatePostForm(!automatic, action !== 'publish' && this.isDraftPost())) {
            if (automatic) this.updateAutoSaveStatus(this.getString('autoSaveWaiting'));
            return;
        }

        const payload = this.createPostRequestData();
        if (action === 'publish') {
            payload.action = this.enableSchedule ? 'Schedule' : 'Publish';
            payload.scheduledPublishLocalTime = this.enableSchedule ? this.publishTime : null;
            payload.feedIncluded = this.publishFeedIncluded;
        }
        const snapshot = this.createPostSnapshot(payload);
        if (automatic && snapshot === this.lastSavedSnapshot) return;

        this.isSaving = true;
        try {
            const resp = await fetch2('/api/post/createoredit', 'POST', payload);
            if (!resp?.postId) return error(this.getString('saveUnconfirmed'));

            if (!this.postId) {
                const url = new URL(window.location.href);
                url.pathname = `/admin/post/edit/${resp.postId}`;
                window.history.replaceState(window.history.state, '', url);
            }
            this.createTimeUtc = resp.createTimeUtc;
            this.publishedUtc = resp.publishDate;
            this.postId = resp.postId;
            this.formData.postId = resp.postId;
            this.formData.lastModifiedUtc = resp.lastModifiedUtc || this.formData.lastModifiedUtc;
            if (action === 'publish') {
                this.retryPublish = false;
                this.formData.postStatus = payload.action === 'Publish' ? 'Published' : 'Draft';
                this.formData.scheduledPublishTimeUtc = null;
                this.formData.scheduledPublishLocalTime = payload.scheduledPublishLocalTime;
                this.formData.feedIncluded = payload.feedIncluded;
                this.updateScheduleInfo();
            }
            if (resp.slug && this.formData.slug === payload.slug) this.formData.slug = resp.slug;
            this.lastSavedSnapshot = this.createPostSnapshot({
                ...payload, slug: resp.slug || payload.slug, postStatus: this.formData.postStatus
            });
            this.syncEditorContent();
            this.isFormDirty = this.hasUnsavedChanges();

            if (automatic) {
                const savedAt = new Date().toLocaleTimeString();
                this.updateAutoSaveStatus(this.getString('autoSavedAt').replace('{0}', savedAt));
                return;
            }

            success(this.getString('postSaved'));
            this.syncAutoSaveAvailability();
            if (action === 'preview') {
                window.open(`/admin/post/preview/${resp.postId}`);
            }
        } catch (err) {
            error(err);
        } finally {
            this.isSaving = false;
        }
    },

    setupAutoSave() {
        const toggle = document.getElementById('auto-save-toggle');
        if (!toggle) return;

        toggle.addEventListener('change', () => {
            this.setAutoSaveEnabled(toggle.checked);
        });

        this.syncAutoSaveAvailability();
    },

    isDraftPost() {
        return this.formData.postStatus === 'Draft' && !this.isScheduledPost();
    },

    syncAutoSaveAvailability() {
        const item = document.getElementById('auto-save-nav-item');
        const toggle = document.getElementById('auto-save-toggle');
        const isAvailable = this.isDraftPost();

        if (item) {
            item.classList.toggle('d-none', !isAvailable);
            item.classList.toggle('d-flex', isAvailable);
        }

        if (!isAvailable) {
            if (toggle) {
                toggle.checked = false;
            }
            this.stopAutoSave();
            this.updateAutoSaveStatus('');
            return;
        }

        const autoSaveEnabled = window.localStorage.getItem(AUTO_SAVE_STORAGE_KEY) === 'true';
        if (toggle) {
            toggle.checked = autoSaveEnabled;
        }
        this.setAutoSaveEnabled(autoSaveEnabled, false);
    },

    stopAutoSave() {
        window.clearInterval(this.autoSaveTimerId);
        this.autoSaveTimerId = null;
    },

    setAutoSaveEnabled(enabled, persist = true) {
        if (enabled && !this.isDraftPost()) {
            const toggle = document.getElementById('auto-save-toggle');
            if (toggle) {
                toggle.checked = false;
            }
            this.stopAutoSave();
            this.updateAutoSaveStatus('');
            return;
        }

        if (persist) {
            window.localStorage.setItem(AUTO_SAVE_STORAGE_KEY, enabled ? 'true' : 'false');
        }

        this.stopAutoSave();

        this.updateAutoSaveStatus(enabled ? this.getString('autoSaveOn') : this.getString('autoSaveOff'));

        if (!enabled) return;

        this.autoSaveTimerId = window.setInterval(() => this.savePost('autoSave'), AUTO_SAVE_INTERVAL_MS);
    },

    updateAutoSaveStatus(message) {
        const status = document.getElementById('auto-save-status');
        if (status) {
            status.textContent = message || '';
        }
    },

    openUnpublishModal() {
        showConfirmModal({
            title: this.getString('unpublishTitle'),
            body: `<div class="alert alert-warning">${escapeHtml(this.getString('unpublishWarning'))}</div><p>${escapeHtml(this.formData.title)}</p>`,
            confirmText: this.getString('confirm'),
            confirmClass: 'btn-danger',
            onConfirm: async () => {
                try {
                    if (!this.postId) return;
                    await fetch2(`/api/post/${this.postId}/unpublish`, 'PUT', {});
                    success(this.getString('postUnpublished'));
                    location.reload();
                } catch (err) {
                    error(err);
                } finally {
                    hideConfirmModal();
                }
            }
        });
    }
}));
