import { Alpine } from './alpine-init.mjs';
import { showUndoToast } from './admin.undo.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { success, error } from './toastService.mjs';
import { getLocalizedString, formatDateString, parseUtcDate } from './utils.module.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';

const titles = new Intl.Collator(document.documentElement.lang || undefined, { numeric: true, sensitivity: 'base' });
const paneKey = `pages.pane.${getLocalizedString('account')}`;

Alpine.data('pageViewport', () => {
    let observer;
    return {
        width: 0,
        init() {
            observer = new ResizeObserver(([entry]) => this.width = entry.contentRect.width);
            observer.observe(this.$el);
        },
        destroy() {
            observer.disconnect();
        },
        get frameStyle() {
            const width = this.mobile ? 390 : 1280;
            const scale = Math.min(1, this.width / width) || 1;
            return { width: `${width}px`, height: `${100 / scale}%`, transform: `scale(${scale})` };
        }
    };
});

Alpine.data('pageManager', () => ({
    pages: [],
    isLoading: true,
    loadFailed: false,
    duplicating: false,
    search: '',
    status: 'all',
    sort: 'updated',
    paneOpen: false,
    paneWidth: 48,
    paneTab: 'preview',
    selectedId: null,
    selectedPage: null,
    mobile: false,
    previewHtml: '',
    previewFailed: false,
    previewVersion: 0,
    properties: null,
    savingProperties: false,

    async init() {
        const params = new URLSearchParams(location.search);
        this.selectedId = params.get('page');
        this.paneOpen = !!this.selectedId;
        try {
            this.paneOpen ||= localStorage.getItem(paneKey) === 'true';
            this.paneWidth = Math.max(38, Math.min(60, Number(localStorage.getItem(`${paneKey}.width`)) || 48));
        } catch (err) {
            console.warn('Cannot read page preview preferences.', err);
        }
        if (['usage', 'properties'].includes(params.get('tab'))) this.paneTab = params.get('tab');
        this.search = params.get('q') ?? '';
        if (['published', 'unpublished'].includes(params.get('status'))) this.status = params.get('status');
        if (['az', 'za', 'oldest', 'newest'].includes(params.get('sort'))) this.sort = params.get('sort');
        this.$watch('search', () => this.syncUrl());
        this.$watch('status', () => this.syncUrl());
        this.$watch('sort', () => this.syncUrl());
        this.$watch('results', () => this.reconcilePane());
        await this.loadPages();
    },

    get listQuery() {
        const params = new URLSearchParams();
        if (this.search) params.set('q', this.search);
        if (this.status !== 'all') params.set('status', this.status);
        if (this.sort !== 'updated') params.set('sort', this.sort);
        if (this.selectedPage) params.set('page', this.selectedPage.id);
        if (this.selectedPage && this.paneTab !== 'preview') params.set('tab', this.paneTab);
        return params.size ? `?${params}` : '';
    },

    editorUrl(page) {
        return `/admin/page/edit/${page.id}${this.listQuery}`;
    },

    syncUrl() {
        history.replaceState(history.state, '', location.pathname + this.listQuery + location.hash);
    },

    savePanePreferences() {
        try {
            localStorage.setItem(paneKey, String(this.paneOpen));
            localStorage.setItem(`${paneKey}.width`, String(this.paneWidth));
        } catch (err) {
            console.warn('Cannot save page preview preferences.', err);
        }
    },

    async loadPages() {
        if (!this.propertiesDirty || this.savingProperties) this.selectedPage = null;
        this.isLoading = true;
        this.duplicating = false;
        this.loadFailed = false;
        try {
            const pages = await fetch2('/api/page/segment/list', 'GET');
            this.pages = pages.map(page => ({
                ...page,
                url: new URL(`/page/${encodeURIComponent(page.slug)}`, location.origin).href,
                updated: page.updateTimeUtc ?? page.createTimeUtc
            }));
        } catch (err) {
            this.loadFailed = true;
            error(err);
        } finally {
            this.isLoading = false;
        }
    },

    reconcilePane() {
        if (!this.paneOpen || this.loadFailed || this.propertiesDirty) return;
        const items = this.results;
        const page = items.find(item => item.id === this.selectedId) ?? items[0];
        if (page === this.selectedPage) return;
        this.selectedPage = page ?? null;
        if (page) this.selectedId = page.id;
        this.resetProperties();
        this.syncUrl();
        this.refreshPreview();
    },

    inspect(page, tab = 'preview') {
        if (this.savingProperties || (this.propertiesDirty && !confirm(getLocalizedString('discard')))) return;
        this.resetProperties();
        this.paneOpen = true;
        this.savePanePreferences();
        this.selectedId = page.id;
        if (this.selectedPage?.id === page.id) return this.switchTab(tab);
        this.paneTab = tab;
        this.reconcilePane();
    },

    switchTab(tab) {
        if (this.savingProperties || this.paneTab === tab) return;
        if (this.propertiesDirty && !confirm(getLocalizedString('discard'))) return;
        this.resetProperties();
        this.paneTab = tab;
        this.syncUrl();
        this.refreshPreview();
    },

    closePane() {
        if (this.savingProperties || (this.propertiesDirty && !confirm(getLocalizedString('discard')))) return;
        this.paneOpen = false;
        this.savePanePreferences();
        this.selectedPage = null;
        this.selectedId = null;
        this.properties = null;
        this.syncUrl();
        this.refreshPreview();
        this.$refs.paneToggle.focus();
    },

    resizePane(value, persist = true) {
        this.paneWidth = Math.max(38, Math.min(60, Math.round(value)));
        if (persist) this.savePanePreferences();
    },

    startResize(event) {
        const handle = event.currentTarget;
        const rect = handle.parentElement.getBoundingClientRect();
        handle.setPointerCapture(event.pointerId);
        handle.onpointermove = move => this.resizePane(100 * (rect.right - move.clientX) / rect.width, false);
        handle.onlostpointercapture = () => {
            handle.onpointermove = null;
            this.savePanePreferences();
        };
    },

    async refreshPreview() {
        const version = ++this.previewVersion;
        this.previewHtml = '';
        this.previewFailed = false;
        if (!this.selectedPage || this.paneTab !== 'preview') return;
        try {
            const response = await fetch2(`/admin/page/preview/${this.selectedPage.id}?embedded=true`, 'GET', null, { rawResponse: true });
            if (response.redirected) throw getLocalizedString('previewError');
            const html = await response.text();
            if (version === this.previewVersion) this.previewHtml = html;
        } catch (err) {
            if (version !== this.previewVersion) return;
            this.previewFailed = true;
            error(err);
        }
    },

    resetProperties() {
        const page = this.selectedPage;
        this.properties = page && {
            title: page.title, metaDescription: page.metaDescription ?? '', hideSidebar: page.hideSidebar,
            expectedUpdateTimeUtc: page.updateTimeUtc ?? null
        };
    },

    get propertiesDirty() {
        const page = this.selectedPage;
        const draft = this.properties;
        return !!page && !!draft && (page.title !== draft.title || (page.metaDescription ?? '') !== draft.metaDescription ||
            page.hideSidebar !== draft.hideSidebar);
    },

    async saveProperties() {
        if (this.savingProperties || !this.propertiesDirty) return;
        this.savingProperties = true;
        try {
            await fetch2(`/api/page/${this.selectedPage.id}/properties`, 'PATCH', this.properties);
            success(getLocalizedString('pageSaved'));
            await this.loadPages();
        } catch (err) {
            error(err);
        } finally {
            this.savingProperties = false;
        }
    },

    get matches() {
        const query = this.search.trim().toLowerCase();
        return this.pages.filter(page => page.title.toLowerCase().includes(query) || page.url.toLowerCase().includes(query));
    },

    get counts() {
        const matches = this.matches;
        const published = matches.filter(page => page.isPublished).length;
        return { all: matches.length, published, unpublished: matches.length - published };
    },

    get results() {
        const pages = this.matches.filter(page => this.status === 'all' || page.isPublished === (this.status === 'published'));
        const sort = this.sort;
        const time = value => parseUtcDate(value)?.getTime() ?? 0;
        return pages.sort((a, b) => {
            switch (sort) {
                case 'az': return titles.compare(a.title, b.title);
                case 'za': return titles.compare(b.title, a.title);
                case 'newest': return time(b.createTimeUtc) - time(a.createTimeUtc);
                case 'oldest': return time(a.createTimeUtc) - time(b.createTimeUtc);
                default: return time(b.updated) - time(a.updated);
            }
        });
    },

    formatDate(dateString) {
        return formatDateString(dateString);
    },

    async copyUrl(page) {
        try {
            await navigator.clipboard.writeText(page.url);
            success(getLocalizedString('copied'));
        } catch {
            error(getLocalizedString('copyError'));
        }
    },

    async duplicate(page) {
        if (this.duplicating) return;
        this.duplicating = true;
        try {
            const { pageId } = await fetch2(`/api/page/${page.id}/duplicate`, 'POST');
            location.assign(`/admin/page/edit/${pageId}`);
        } catch (err) {
            this.duplicating = false;
            error(err);
        }
    },

    showDeleteModal(page) {
        const warning = page.isPublished ? `<p>${escapeHtml(getLocalizedString('offline'))}</p>` : '';
        showConfirmModal({
            title: getLocalizedString('recycle'),
            body: `<p><strong>${escapeHtml(page.title)}</strong><br>${escapeHtml(page.url)}</p>${warning}${escapeHtml(getLocalizedString('recycleInfo'))}`,
            confirmText: getLocalizedString('recycle'),
            confirmClass: 'btn-outline-danger',
            confirmIcon: 'bi-trash',
            onConfirm: async () => {
                try {
                    const version = encodeURIComponent(page.updateTimeUtc ?? '');
                    const response = await fetch2(`/api/page/${page.id}?updatedAt=${version}`, 'DELETE', null, { rawResponse: true });
                    this.pages = this.pages.filter(item => item.id !== page.id);
                    const deletedAt = response.headers.get('X-Deleted-At-Utc');
                    if (!deletedAt) return success(getLocalizedString('pageDeleted'));
                    showUndoToast(getLocalizedString('pageDeleted'), async () => {
                        try {
                            await fetch2(`/api/post/page/${page.id}/restore?deletedAt=${encodeURIComponent(deletedAt)}`, 'POST');
                            success(getLocalizedString('pageRestored'));
                        } catch (err) {
                            error(err);
                        } finally {
                            await this.loadPages();
                        }
                    });
                } catch (err) {
                    error(err);
                } finally {
                    hideConfirmModal();
                }
            }
        });
    }
}));
