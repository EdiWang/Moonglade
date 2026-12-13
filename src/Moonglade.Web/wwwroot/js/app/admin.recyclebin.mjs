import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { formatUtcTime, getLocalizedString, parseUtcDate } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showDeleteConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';

Alpine.data('recycleBinManager', () => ({
    pages: [],
    isLoading: true,

    async init() {
        await this.loadPages();
    },

    async loadPages() {
        this.isLoading = true;
        try {
            const data = await fetch2('/api/post/list/recyclebin', 'GET');
            this.pages = data.pages ?? [];
        } catch (err) {
            error(err);
        } finally {
            this.isLoading = false;
            this.$nextTick(() => formatUtcTime());
        }
    },

    confirmDeletePage(pageId, pageTitle) {
        const template = getLocalizedString('confirmDelete');
        const message = template.replace('{0}', escapeHtml(pageTitle));
        showDeleteConfirmModal(`<p>${message}</p>`, async () => {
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
        showDeleteConfirmModal('<p>Are you sure you want to empty the recycle bin? This action cannot be undone.</p>', async () => {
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
