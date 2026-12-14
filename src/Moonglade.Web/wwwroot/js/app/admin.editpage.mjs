import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { success, error } from './toastService.mjs';
import { getLocalizedString } from './utils.module.mjs';
import { createMoongladeCodeEditor } from '/_content/Moonglade.Editor.StaticAssets/moonglade-editor/moonglade-editor.code.js';

Alpine.data('pageEditor', () => ({
    pageId: null,
    isLoading: true,
    loadFailed: false,
    isSaving: false,
    isPublished: false,
    previewing: false,
    mobile: false,
    desktopWidth: 1200,
    desktopScale: 1,
    savedSnapshot: '',
    previewTimer: null,
    formData: {
        title: '',
        slug: '',
        metaDescription: '',
        rawHtmlContent: '',
        cssContent: '',
        hideSidebar: false
    },

    get dirty() {
        return this.savedSnapshot !== '' && JSON.stringify(this.formData) !== this.savedSnapshot;
    },

    async init() {
        await this.$nextTick();
        const id = this.$refs.editorForm.dataset.pageId;
        if (id && id !== window.emptyGuid) {
            try {
                const data = await fetch2(`/api/page/${id}`, 'GET');
                this.pageId = data.id;
                this.isPublished = data.isPublished;
                this.formData = {
                    title: data.title ?? '',
                    slug: data.slug ?? '',
                    metaDescription: data.metaDescription ?? '',
                    rawHtmlContent: data.htmlContent ?? '',
                    cssContent: data.cssContent ?? '',
                    hideSidebar: data.hideSidebar
                };
            } catch (err) {
                this.loadFailed = true;
                this.isLoading = false;
                error(err);
                return;
            }
        }

        this.savedSnapshot = JSON.stringify(this.formData);
        this.isLoading = false;
        await this.$nextTick();
        this.createEditor('RawHtmlContentEditor', 'html', 'rawHtmlContent', 'html-tab');
        document.getElementById('csscontent-tab').addEventListener('shown.bs.tab', () => {
            this.createEditor('CssContentEditor', 'css', 'cssContent', 'csscontent-tab');
        }, { once: true });

        this.previewObserver = new ResizeObserver(([entry]) => {
            this.desktopWidth = Math.max(1200, entry.contentRect.width);
            this.desktopScale = entry.contentRect.width / this.desktopWidth;
        });
        this.previewObserver.observe(this.$refs.previewStage);
        this.refreshPreview();
        this.leaveHandler = event => {
            if (!this.dirty && !this.isSaving) return;
            event.preventDefault();
            event.returnValue = true;
        };
        this.saveShortcut = event => {
            if (!(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 's') return;
            event.preventDefault();
            if (!event.repeat && !this.$refs.siteDialog.open) this.save(this.isPublished);
        };
        window.addEventListener('beforeunload', this.leaveHandler);
        window.addEventListener('keydown', this.saveShortcut, true);
    },

    destroy() {
        clearTimeout(this.previewTimer);
        this.previewObserver?.disconnect();
        window.removeEventListener('beforeunload', this.leaveHandler);
        window.removeEventListener('keydown', this.saveShortcut, true);
    },

    createEditor(id, language, field, labelId) {
        const element = document.getElementById(id);
        createMoongladeCodeEditor({
            language,
            element,
            content: this.formData[field],
            height: '100%',
            lineWrapping: true,
            tabSize: 2,
            onChange: value => {
                this.formData[field] = value;
                clearTimeout(this.previewTimer);
                this.previewTimer = setTimeout(() => this.refreshPreview(), 200);
            }
        });
        element.querySelector('.cm-content')?.setAttribute('aria-labelledby', labelId);
    },

    refreshPreview() {
        this.$refs.previewFrame.srcdoc = `<!DOCTYPE html>
<html>
<head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'self' 'unsafe-inline'; img-src 'self' https: http: data:; font-src 'self'; base-uri 'self'; form-action 'none'">
    <base href="/page/">
    <link rel="stylesheet" href="/lib/twitter-bootstrap/css/bootstrap.min.css">
    <link rel="stylesheet" href="/css/base.css">
    <style>${this.formData.cssContent.replaceAll('</', '<\\/')}</style>
</head>
<body><div class="page-content">${this.formData.rawHtmlContent}</div></body>
</html>`;
    },

    async previewSite() {
        if (this.previewing || !this.$refs.editorForm.reportValidity()) return;
        this.previewing = true;
        try {
            const response = await fetch2('/admin/page/preview?handler=Render', 'POST',
                { ...this.formData, isPublished: this.isPublished }, { rawResponse: true });
            this.$refs.siteFrame.srcdoc = await response.text();
            this.$refs.siteDialog.showModal();
        } catch (err) {
            error(err);
        } finally {
            this.previewing = false;
        }
    },

    async save(publish) {
        if (this.isSaving || !this.$refs.editorForm.reportValidity()) return;
        if (this.isPublished && !publish && !window.confirm(getLocalizedString('confirmUnpublish'))) return;

        const snapshot = { ...this.formData };
        const create = !this.pageId;
        this.isSaving = true;
        try {
            const data = await fetch2(create ? '/api/page' : `/api/page/${this.pageId}`,
                create ? 'POST' : 'PUT', { ...snapshot, isPublished: publish });
            this.pageId = data.pageId;
            this.isPublished = publish;
            this.savedSnapshot = JSON.stringify(snapshot);
            if (create) history.replaceState(history.state, '', `/admin/page/edit/${this.pageId}`);
            success(getLocalizedString('pageSaved'));
        } catch (err) {
            error(err);
        } finally {
            this.isSaving = false;
        }
    }
}));
