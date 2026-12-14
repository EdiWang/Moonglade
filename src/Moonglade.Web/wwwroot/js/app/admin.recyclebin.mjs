import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString, parseUtcDate } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';

Alpine.data('recycleBinManager', () => ({
    pages: [],
    isLoading: true,
    loadFailed: false,

    async init() {
        await this.loadPages();
    },

    async loadPages() {
        this.isLoading = true;
        this.loadFailed = false;
        try {
            const data = await fetch2('/api/post/list/recyclebin', 'GET');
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
                await fetch2(`/api/post/page/${pageId}/destroy`, 'DELETE');
                this.pages = this.pages.filter(p => p.id !== pageId);
                success(getLocalizedString('pageDeleted'));
            } catch (err) {
                error(err);
            } finally {
                hideConfirmModal();
            }
        });
    },

    async restorePage(pageId) {
        try {
            await fetch2(`/api/post/page/${pageId}/restore`, 'POST');
            this.pages = this.pages.filter(p => p.id !== pageId);
            success(getLocalizedString('pageRestored'));
        } catch (err) {
            error(err);
        }
    },

    confirmEmptyRecycleBin() {
        this.confirmRemoval('empty', escapeHtml(getLocalizedString('confirmEmpty')), async () => {
            try {
                await fetch2('/api/post/page/recyclebin', 'DELETE');
                this.pages = [];
                success(getLocalizedString('cleared'));
            } catch (err) {
                error(err);
            } finally {
                hideConfirmModal();
            }
        });
    },

    get hasPages() {
        return this.pages.length > 0;
    },

    get sortedPages() {
        return [...this.pages].sort((a, b) =>
            (parseUtcDate(b.createTimeUtc)?.getTime() ?? 0) -
            (parseUtcDate(a.createTimeUtc)?.getTime() ?? 0)
        );
    }
}));
