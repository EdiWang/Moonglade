import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1501';
import { getLocalizedString, localDateBoundaryToUtcIso, parseUtcDate } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { escapeHtml, showConfirmModal, hideConfirmModal } from './adminModal.mjs';
import { withPagination } from './admin.pagination.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';

const pageSizes = [5, 10, 20, 40];
const filterKeys = ['username', 'email', 'commentContent', 'startDate', 'endDate'];
const emptyFilters = { username: '', email: '', commentContent: '', startDate: '', endDate: '', post: null, sortDescending: true };
const timeFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
const numberFormat = new Intl.NumberFormat();

function commentExcerpt(html) {
    const template = document.createElement('template');
    template.innerHTML = html;
    for (const block of template.content.querySelectorAll('p, li, pre, blockquote, br, h1, h2, h3, h4, h5, h6')) {
        block.after(' ');
    }
    return template.content.textContent.replace(/\s+/g, ' ').trim().slice(0, 300);
}

function replyTimeKey(utc) {
    return utc.replace(/(?:\.(\d+))?Z$/, (_, ticks = '') => `.${ticks.padEnd(7, '0')}Z`);
}

Alpine.data('commentManager', () => withPagination(5, {
    comments: [],
    statusCounts: { all: 0, approved: 0, unpublished: 0 },
    status: 'all',
    searchInput: '',
    search: '',
    filters: { ...emptyFilters },
    filterDraft: { ...emptyFilters },
    filterCanvas: null,
    selectedId: null,
    isMultiSelectEnabled: false,
    selectedCommentIds: [],
    replyDrafts: {},
    pendingReplyIds: {},
    beforeUnloadHandler: null,
    pageHideHandler: null,
    contactExpanded: false,
    isLoading: true,
    loadFailed: false,
    listRequestId: 0,
    isMutating: false,
    deleteDialogOpen: false,
    articleSearchInput: '',
    articleSearch: '',
    articles: [],
    articlePage: 1,
    articlePageCount: 0,
    articleRequestId: 0,
    articleLoading: false,
    articleFailed: false,
    popStateHandler: null,

    async init() {
        this.readPageFromUrl();
        this.filterCanvas = createOffcanvas(this.$refs.filterCanvas);
        this.popStateHandler = () => {
            this.readPageFromUrl();
            this.selectedCommentIds = [];
            return this.loadData();
        };
        window.addEventListener('popstate', this.popStateHandler);
        await this.loadData();
    },

    destroy() {
        this.listRequestId++;
        this.articleRequestId++;
        window.removeEventListener('popstate', this.popStateHandler);
        this.removeDraftListeners();
    },

    readPageFromUrl() {
        this.pageSize = pageSizes[0];
        this.initPageFromUrl();
        if (this.currentPage < 1 || (this.currentPage - 1) * this.pageSize > 2147483647) this.currentPage = 1;
    },

    get selectedComment() {
        return this.comments.find(comment => comment.id === this.selectedId);
    },

    get replyContent() {
        return this.replyDrafts[this.selectedId] ?? '';
    },

    set replyContent(content) {
        if (!this.selectedId || this.pendingReplyIds[this.selectedId]) return;
        if (content) this.replyDrafts[this.selectedId] = content;
        else delete this.replyDrafts[this.selectedId];
        this.syncDraftWarning();
    },

    get isReplyPending() {
        return Boolean(this.pendingReplyIds[this.selectedId]);
    },

    syncDraftWarning() {
        if (Object.keys(this.replyDrafts).length) {
            if (this.beforeUnloadHandler) return;
            this.beforeUnloadHandler = event => {
                event.preventDefault();
                event.returnValue = '';
            };
            this.pageHideHandler = () => {
                this.replyDrafts = {};
                this.pendingReplyIds = {};
                this.removeDraftListeners();
            };
            window.addEventListener('beforeunload', this.beforeUnloadHandler);
            window.addEventListener('pagehide', this.pageHideHandler);
        } else {
            this.removeDraftListeners();
        }
    },

    removeDraftListeners() {
        window.removeEventListener('beforeunload', this.beforeUnloadHandler);
        window.removeEventListener('pagehide', this.pageHideHandler);
        this.beforeUnloadHandler = null;
        this.pageHideHandler = null;
    },

    get selectedPageIds() {
        if (!this.isMultiSelectEnabled) return [];
        return this.comments.filter(comment => this.selectedCommentIds.includes(comment.id)).map(comment => comment.id);
    },

    get isPageSelected() {
        return this.comments.length > 0 && this.selectedPageIds.length === this.comments.length;
    },

    toggleMultiSelect() {
        this.isMultiSelectEnabled = !this.isMultiSelectEnabled;
        this.selectedCommentIds = [];
    },

    selectPage(checked) {
        this.selectedCommentIds = checked ? this.comments.map(comment => comment.id) : [];
    },

    selectionLabel(count) {
        return getLocalizedString('selectedOnPage').replace('{0}', numberFormat.format(count));
    },

    get activeCriteria() {
        const criteria = filterKeys.filter(key => this.filters[key]).map(key => ({
            key, label: getLocalizedString(key), value: this.filters[key]
        }));
        if (this.filters.post) {
            criteria.push({ key: 'post', label: getLocalizedString('article'), value: this.filters.post.title });
        }
        if (!this.filters.sortDescending) {
            criteria.push({ key: 'sortDescending', label: getLocalizedString('sortOrder'), value: getLocalizedString('ascending') });
        }
        if (this.search) criteria.unshift({ key: 'search', label: getLocalizedString('search'), value: this.search });
        return criteria;
    },

    async loadData(selectionIndex = 0) {
        const requestId = ++this.listRequestId;
        this.isLoading = true;
        this.loadFailed = false;
        try {
            const params = new URLSearchParams({ inbox: 'true', pageIndex: this.currentPage,
                pageSize: this.pageSize, sortDescending: this.filters.sortDescending });
            if (this.status !== 'all') params.set('isApproved', this.status === 'approved');
            if (this.search) params.set('search', this.search);
            if (this.filters.post) params.set('postId', this.filters.post.id);
            for (const key of ['username', 'email', 'commentContent']) {
                if (this.filters[key]) params.set(key, this.filters[key]);
            }
            const start = localDateBoundaryToUtcIso(this.filters.startDate);
            const end = localDateBoundaryToUtcIso(this.filters.endDate, true);
            if (start) params.set('startTimeUtc', start);
            if (end) params.set('endTimeUtc', end);

            const data = await fetch2(`/api/comment/list?${params}`, 'GET');
            if (requestId !== this.listRequestId) return false;
            const lastPage = Math.max(1, data.pageCount);
            if (this.currentPage > lastPage) {
                this.currentPage = lastPage;
                this.selectedCommentIds = [];
                this.updateUrl();
                return await this.loadData();
            }
            this.comments = data.items.map(comment => ({ ...comment, excerpt: commentExcerpt(comment.commentContent) }));
            this.selectedCommentIds = this.selectedPageIds;
            this.totalRows = data.totalItemCount;
            this.statusCounts = data.statusCounts;
            if (!this.selectedComment) this.selectComment(this.comments[Math.min(selectionIndex, this.comments.length - 1)]?.id ?? null);
            return true;
        } catch {
            if (requestId === this.listRequestId) this.loadFailed = true;
            return false;
        } finally {
            if (requestId === this.listRequestId) this.isLoading = false;
        }
    },

    selectComment(id) {
        if (id === this.selectedId) return;
        this.selectedId = id;
        this.contactExpanded = false;
        this.$refs.detailPane?.scrollTo(0, 0);
    },

    focusComment(event, offset) {
        const buttons = Array.from(this.$refs.commentRows?.querySelectorAll('.comment-select') ?? []);
        const target = buttons[buttons.indexOf(event.currentTarget) + offset];
        target?.focus();
    },

    focusAfterUpdate(trigger, { commentRows, searchInput } = this.$refs) {
        this.$nextTick(() => {
            if (trigger?.isConnected && !trigger.disabled && trigger.getClientRects().length) {
                trigger.focus();
                return;
            }
            const selected = commentRows?.querySelector('.comment-select[aria-current="true"]');
            (selected?.getClientRects().length ? selected : searchInput)?.focus();
        });
    },

    formatTime(utc) {
        const date = parseUtcDate(utc);
        return date ? timeFormat.format(date) : utc;
    },

    orderedReplies(comment) {
        return comment.replies.toSorted((left, right) => replyTimeKey(left.replyTimeUtc).localeCompare(replyTimeKey(right.replyTimeUtc)));
    },

    async resetPage() {
        this.currentPage = 1;
        this.selectedCommentIds = [];
        if (await this.loadData()) this.updateUrl();
    },

    async goToPage(page, trigger) {
        if (page < 1 || page > this.totalPages || page === this.currentPage) return;
        this.currentPage = page;
        this.selectedCommentIds = [];
        if (await this.loadData()) {
            this.updateUrl();
            this.$refs.commentList.scrollTo(0, 0);
            this.focusAfterUpdate(trigger);
        }
    },

    async changePageSize(size) {
        this.pageSize = Number(size);
        await this.resetPage();
    },

    setStatus(status) {
        if (this.status === status) return;
        this.status = status;
        return this.resetPage();
    },

    submitSearch() {
        this.search = this.searchInput.trim();
        return this.resetPage();
    },

    async removeCriterion(key, trigger) {
        // The criterion element leaves the DOM while the list is loading.
        const { commentRows, searchInput } = this.$refs;
        if (key === 'search') this.search = this.searchInput = '';
        else this.filters[key] = emptyFilters[key];
        const refresh = this.resetPage();
        const requestId = this.listRequestId;
        await refresh;
        if (requestId === this.listRequestId) this.focusAfterUpdate(trigger, { commentRows, searchInput });
    },

    openFilter() {
        this.filterDraft = { ...this.filters };
        this.filterCanvas.show();
        this.articleSearch = this.articleSearchInput = '';
        return this.loadArticles(1);
    },

    applyFilters() {
        this.filters = { ...this.filterDraft };
        this.filterCanvas.hide();
        return this.resetPage();
    },

    clearFilters() {
        this.filterDraft = { ...emptyFilters };
        return this.applyFilters();
    },

    searchArticles() {
        this.articleSearch = this.articleSearchInput.trim();
        return this.loadArticles(1);
    },

    async loadArticles(page) {
        const requestId = ++this.articleRequestId;
        this.articlePage = page;
        this.articleLoading = true;
        this.articleFailed = false;
        try {
            const params = new URLSearchParams({ articleLookup: 'true', articleSearch: this.articleSearch,
                pageIndex: page, pageSize: 5 });
            const data = await fetch2(`/api/comment/list?${params}`, 'GET');
            if (requestId !== this.articleRequestId) return;
            this.articles = data.items;
            this.articlePageCount = data.pageCount;
        } catch {
            if (requestId === this.articleRequestId) this.articleFailed = true;
        } finally {
            if (requestId === this.articleRequestId) this.articleLoading = false;
        }
    },

    refreshAfterMutation() {
        return this.loadData(Math.max(0, this.comments.findIndex(comment => comment.id === this.selectedId)));
    },

    async setApproval(comment, trigger) {
        if (this.isMutating || this.isLoading || this.loadFailed) return;
        const target = !comment.isApproved;
        this.isMutating = true;
        try {
            await fetch2(`/api/comment/${comment.id}/approval/toggle?isApproved=${target}`, 'PUT', {});
            await this.refreshAfterMutation();
        } catch (err) {
            await this.refreshAfterMutation();
            error(err);
        } finally {
            this.isMutating = false;
            this.focusAfterUpdate(this.selectedId === comment.id ? trigger : null);
        }
    },

    confirmDelete(trigger, isBatch = false) {
        const commentId = this.selectedId;
        const targets = isBatch ? this.selectedPageIds : (this.selectedComment ? [commentId] : []);
        if (!targets.length || this.isLoading || this.loadFailed || this.isMutating || this.deleteDialogOpen) return;
        const modal = document.getElementById('adminSharedModal');
        this.deleteDialogOpen = true;
        modal.addEventListener('shown.bs.modal', () => {
            modal.querySelector('.modal-footer [data-bs-dismiss="modal"]')?.focus();
        }, { once: true });
        modal.addEventListener('hide.bs.modal', () => {
            if (modal.contains(document.activeElement)) document.activeElement.blur();
        }, { once: true });
        modal.addEventListener('hidden.bs.modal', () => {
            this.deleteDialogOpen = false;
            this.focusAfterUpdate(isBatch || this.selectedId === commentId ? trigger : null);
        }, { once: true });
        showConfirmModal({
            title: getLocalizedString('delete'),
            body: isBatch
                ? `<strong>${escapeHtml(this.selectionLabel(targets.length))}</strong><p class="mt-2 mb-0">${escapeHtml(getLocalizedString('confirmDeleteSelected'))}</p>`
                : escapeHtml(getLocalizedString('confirmDelete')),
            confirmText: getLocalizedString('delete'),
            confirmClass: 'btn-outline-danger',
            confirmIcon: 'bi-trash',
            onConfirm: async () => {
                if (this.isMutating) return;
                if (this.isLoading || this.loadFailed || (isBatch && targets.some(id => !this.selectedPageIds.includes(id)))) {
                    hideConfirmModal();
                    return;
                }
                this.isMutating = true;
                try {
                    await fetch2('/api/comment', 'DELETE', targets);
                    for (const id of targets) {
                        delete this.replyDrafts[id];
                        delete this.pendingReplyIds[id];
                    }
                    this.syncDraftWarning();
                    this.selectedCommentIds = this.selectedCommentIds.filter(id => !targets.includes(id));
                    await this.refreshAfterMutation();
                    success(getLocalizedString(isBatch ? 'commentsDeleted' : 'commentDeleted'));
                } catch (err) {
                    await this.refreshAfterMutation();
                    error(err);
                } finally {
                    this.isMutating = false;
                    hideConfirmModal();
                }
            }
        });
    },

    async sendReply(comment) {
        if (this.isMutating || this.isLoading || this.loadFailed || !comment) return;
        const id = comment.id;
        const pendingId = this.pendingReplyIds[id];
        if (!comment.isApproved && !pendingId) return;
        const content = this.replyDrafts[id];
        if (!content?.trim()) return;
        const replyId = pendingId ?? crypto.randomUUID();
        this.pendingReplyIds[id] = replyId;
        this.isMutating = true;
        try {
            const reply = await fetch2(`/api/comment/${id}/reply?replyId=${replyId}`, 'POST', content, { includeStatus: true });
            if (reply?.id !== replyId) throw new Error('Missing reply confirmation');
            delete this.replyDrafts[id];
            delete this.pendingReplyIds[id];
            this.syncDraftWarning();
            success(getLocalizedString('replySaved'));
            await this.refreshAfterMutation();
        } catch (err) {
            const status = err.status;
            const rejected = [400, 401, 403, 404, 409, 413, 415, 422].includes(status);
            if (rejected) {
                // A conflict examines the reply ID itself. Other rejections cannot resolve a previous attempt.
                if (status === 409 || !pendingId) {
                    delete this.pendingReplyIds[id];
                    await this.refreshAfterMutation();
                }
                error(status === 409 ? getLocalizedString('replyRefused') : err.message);
            } else if (this.selectedId !== id) {
                error(getLocalizedString('replyUnconfirmed'));
            }
        } finally {
            this.isMutating = false;
            if (this.selectedId === id && document.activeElement === document.body) {
                this.focusAfterUpdate(this.$refs.replyEditor);
            }
        }
    }
}, pageSizes));
