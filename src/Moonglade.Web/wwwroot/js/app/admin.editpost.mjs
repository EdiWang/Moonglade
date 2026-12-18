import { createPropertiesMixin } from './admin.editpost.properties.mjs?v=2';
import { estimateWordCount } from './admin.editpost.stats.mjs';
import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { success, error } from './toastService.mjs';
import { keepAlive } from './admin.editor.module.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';
import { getLocalizedString, parseUtcDate } from './utils.module.mjs';
import { createReviewMixin } from './admin.editpost.review.mjs';
import { createSlugMixin } from './admin.editpost.slug.mjs?v=2';
import { createEditorMixin } from './admin.editpost.editor.mjs?v=6';
import { createTagInput, loadTagNames } from './admin.tag-input.mjs';
import { hasPostBody } from './admin.editpost.checks.mjs';
import { createScheduleMixin } from './admin.editpost.schedule.mjs?v=5';
import { createFormMixin } from './admin.editpost.form.mjs?v=8';
import { createWritingMixin } from './admin.editpost.writing.mjs?v=2';
import { createLivePreview } from './admin.editpost.live.mjs?v=3';
import { createSavingMixin } from './admin.editpost.saving.mjs?v=8';

Alpine.data('postEditor', () => ({
    postId: null,
    isLoading: true,
    isSaving: false,
    wordCount: 0,
    categories: [],
    languages: [],
    ...createSavingMixin(),
    ...createLivePreview(),
    ...createWritingMixin(),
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
    ...createReviewMixin(),
    ...createEditorMixin(),
    tagInput: createTagInput(),
    categoryInput: createTagInput(true),
    ...createScheduleMixin(fetch2),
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
        await this.prepareRecovery();
        if (this.loadFailed && !this.restored) return;
        this.isLoading = false;

        this.$nextTick(async () => {
            try {
                await this.initEditor();
            } catch {
                this.reportEditorError();
                return;
            }
            this.initScheduleState();
            this.setupKeyboardShortcuts();
            this.setupDirtyFormWarning();
            this.setupAutoSave();
            this.setupWordCount();
            this.setupProperties();
            this.setupWriting();
            this.setupLivePreview();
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
            if (!data) throw new Error(this.getString('editorLoadFailed'));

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

            // Keep the existing age rule for previously published drafts.
            if (data.postStatus === 'Published') this.warnSlugModification = true;
            else if (data.publishDate) {
                const pubDate = parseUtcDate(data.publishDate);
                if (pubDate) {
                    const daysSincePublish = (Date.now() - pubDate.getTime()) / (1000 * 60 * 60 * 24);
                    this.warnSlugModification = !!data.slug && daysSincePublish > 3;
                }
            }
        } catch (err) {
            this.loadFailed = true;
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

        if (hasPostBody(this.formData) || (draft && this.formData.title.trim())) return true;
        if (reportInvalid) error(this.getString(draft ? 'emptyDraft' : 'pleaseEnterContent'));
        return false;
    },

    confirmUpdate() {
        if (this.formData.postStatus === 'Published') return this.reviewUpdate();
        const title = this.getString('updateScheduled');
        const message = this.getString('scheduledFor').replace('{0}', new Date(this.formData.scheduledPublishLocalTime).toLocaleString());
        showConfirmModal({
            title,
            body: escapeHtml(message),
            confirmText: title,
            confirmClass: 'btn-accent',
            onConfirm: () => {
                hideConfirmModal();
                this.savePost('save');
            }
        });
    },

    async savePost(action) {
        if (this.isSaving) return this.queueSave(action);
        const copy = action === 'copy';
        if (this.isLoading || !this.editorReady || this.switchingFormat || (this.conflict && !copy)) return;
        const automatic = action === 'autoSave';
        if (automatic && (!this.autoEnabled || !this.isDraftPost() || this.offline || this.saveFailed)) return;

        this.syncEditorContent();
        if (this.tagInput.composing || this.categoryInput.composing || this.composingBody || this.pendingUploads) return;
        if (!automatic) {
            this.tagInput.commit();
            this.categoryInput.commit();
        }
        if (!this.validatePostForm(!automatic, copy || (action !== 'publish' && this.isDraftPost()))) {
            if (automatic) this.waiting = true;
            return;
        }

        const payload = this.createPostRequestData();
        if (copy) {
            payload.postId = window.emptyGuid;
            payload.postStatus = 'Draft';
            payload.lastModifiedUtc = null;
            payload.publishDate = null;
        }
        if (action === 'publish') {
            payload.action = this.enableSchedule ? 'Schedule' : 'Publish';
            payload.scheduledPublishLocalTime = this.enableSchedule ? this.publishTime : null;
            payload.feedIncluded = this.publishFeedIncluded;
        }
        const snapshot = this.createPostSnapshot(payload);
        if (automatic && snapshot === this.lastSavedSnapshot) return;

        let ok = false;
        this.beginSave();
        try {
            const resp = await fetch2('/api/post/createoredit', 'POST', payload, { includeStatus: true });
            if (!resp?.postId) throw new Error(this.getString('saveUnconfirmed'));

            if (copy) {
                this.conflict = false;
                this.loadFailed = false;
                this.formData.postStatus = 'Draft';
                this.formData.scheduledPublishTimeUtc = this.formData.scheduledPublishLocalTime = null;
                this.formData.publishDate = null;
                this.warnSlugModification = this.enableSchedule = this.publishPending = false;
                this.scheduleInfoHtml = '';
            }
            if (!this.postId || copy) {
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
                if (this.publishPending) this.closePublishPanel(true);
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

            if (this.formData.postStatus === 'Published') {
                this.warnSlugModification = true;
                this.slugUnlocked = false;
                this.$refs?.updatePanel?.close();
            }
            ok = true;
            if (!automatic) success(this.getString('postSaved'));
        } catch (err) {
            this.failedSave(action, err);
            if (action === 'publish') this.publishError = err.message || String(err);
            else if (this.$refs?.updatePanel?.open) this.updateError = err.message || String(err);
            else if (!automatic && err.status !== 409) error(err.message || String(err));
        } finally {
            this.finishSave(ok);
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
