import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString, formatDateString, parseUtcDate } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';

Alpine.data('recycleBinManager', () => ({
    pages: [],
    version: '',
    isLoading: true,
    loadFailed: false,

    async init() {
        await this.loadPages();
    },

    async loadPages() {
        this.isLoading = true;
        this.loadFailed = false;
        try {
            const response = await fetch2('/api/post/list/recyclebin', 'GET', null, { rawResponse: true });
            const data = await response.json();
            this.version = response.headers.get('X-Page-Recycle-Bin-Version');
            this.pages = data.pages ?? [];
        } catch (err) {
            this.loadFailed = true;
            error(err);
        } finally {
            this.isLoading = false;
        }
    },

    confirmRemoval(action, body, onConfirm) {
        showConfirmModal({
            title: getLocalizedString(action),
            body,
            confirmText: getLocalizedString(action),
            confirmIcon: 'bi-trash',
            confirmClass: 'btn-outline-danger',
            onConfirm
        });
    },

    confirmDeletePage(page) {
        const pageId = page.id;
        const message = `<p><strong>${escapeHtml(page.title)}</strong><br>/page/${escapeHtml(page.slug)}</p>${escapeHtml(getLocalizedString('confirmDelete'))}`;
        this.confirmRemoval('delete', message, async () => {
            try {
                await fetch2(`/api/post/page/${pageId}/destroy?deletedAt=${encodeURIComponent(page.deletedAtUtc ?? '')}`, 'DELETE');
                success(getLocalizedString('pageDeleted'));
            } catch (err) {
                error(err);
            } finally {
                hideConfirmModal();
                await this.loadPages();
            }
        });
    },

    async restorePage(page, asUnpublished = false) {
        const params = new URLSearchParams({ deletedAt: page.deletedAtUtc ?? '', asUnpublished });
        try {
            await fetch2(`/api/post/page/${page.id}/restore?${params}`, 'POST');
            success(getLocalizedString('pageRestored'));
        } catch (err) {
            error(err);
        } finally {
            await this.loadPages();
        }
    },

    confirmEmptyRecycleBin() {
        const version = this.version;
        if (!version) return;
        this.confirmRemoval('empty', escapeHtml(getLocalizedString('confirmEmpty')), async () => {
            try {
                await fetch2(`/api/post/page/recyclebin?version=${version}`, 'DELETE');
                success(getLocalizedString('cleared'));
            } catch (err) {
                error(err);
            } finally {
                hideConfirmModal();
                await this.loadPages();
            }
        });
    },

    get hasPages() {
        return !this.isLoading && !this.loadFailed && this.pages.length > 0;
    },

    formatDateString,

    get sortedPages() {
        return [...this.pages].sort((a, b) =>
            (parseUtcDate(b.deletedAtUtc)?.getTime() ?? 0) -
            (parseUtcDate(a.deletedAtUtc)?.getTime() ?? 0)
        );
    }
}));
