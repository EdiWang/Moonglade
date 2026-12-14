import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { success, error } from './toastService.mjs';
import { getLocalizedString, formatDateString, parseUtcDate } from './utils.module.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';

const titles = new Intl.Collator(document.documentElement.lang || undefined, { numeric: true, sensitivity: 'base' });

Alpine.data('pageManager', () => ({
    pages: [],
    isLoading: true,
    loadFailed: false,
    duplicating: false,
    search: '',
    status: 'all',
    sort: 'updated',

    async init() {
        const params = new URLSearchParams(location.search);
        this.search = params.get('q') ?? '';
        if (['published', 'unpublished'].includes(params.get('status'))) this.status = params.get('status');
        if (['az', 'za', 'oldest', 'newest'].includes(params.get('sort'))) this.sort = params.get('sort');
        this.$watch('search', () => this.syncUrl());
        this.$watch('status', () => this.syncUrl());
        this.$watch('sort', () => this.syncUrl());
        await this.loadPages();
    },

    syncUrl() {
        const url = new URL(location.href);
        for (const [key, value] of [['q', this.search], ['status', this.status !== 'all' && this.status], ['sort', this.sort !== 'updated' && this.sort]]) {
            if (value) url.searchParams.set(key, value);
            else url.searchParams.delete(key);
        }
        history.replaceState(history.state, '', url);
    },

    async loadPages() {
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
                    await fetch2(`/api/page/${page.id}`, 'DELETE');
                    this.pages = this.pages.filter(item => item.id !== page.id);
                    success(getLocalizedString('pageDeleted'));
                } catch (err) {
                    error(err);
                } finally {
                    hideConfirmModal();
                }
            }
        });
    }
}));
