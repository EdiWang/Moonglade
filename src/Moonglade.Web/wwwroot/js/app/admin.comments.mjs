import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1501';
import { getLocalizedString, localDateBoundaryToUtcIso, parseUtcDate } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { escapeHtml, showConfirmModal, hideConfirmModal } from './adminModal.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';

const commentBatchSize = 20;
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

Alpine.data('commentManager', () => ({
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
    isLoadingMore: false,
    loadMoreFailed: false,
    loadMoreObserver: null,
    loadedPageCount: 0,
    pageCount: 0,
    totalRows: 0,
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

    async init() {
        const status = new URL(window.location.href).searchParams.get('status');
        if (status === 'unpublished' || status === 'approved') this.status = status;
        this.filterCanvas = createOffcanvas(this.$refs.filterCanvas);
        await this.loadData();
    },

    destroy() {
        this.listRequestId++;
        this.articleRequestId++;
        this.loadMoreObserver?.disconnect();
        this.removeDraftListeners();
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

    get selectedLoadedIds() {
        if (!this.isMultiSelectEnabled) return [];
        const selectedIds = new Set(this.selectedCommentIds);
        return this.comments.filter(comment => selectedIds.has(comment.id)).map(comment => comment.id);
    },

    get areAllLoadedSelected() {
        return this.comments.length > 0 && this.selectedLoadedIds.length === this.comments.length;
    },

    toggleMultiSelect() {
        this.isMultiSelectEnabled = !this.isMultiSelectEnabled;
        this.selectedCommentIds = [];
    },

    selectLoadedComments(checked) {
        this.selectedCommentIds = checked ? this.comments.map(comment => comment.id) : [];
    },

    selectionLabel(count) {
        return getLocalizedString('selectedCount').replace('{0}', numberFormat.format(count));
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

    fetchComments(page) {
        const params = new URLSearchParams({ inbox: 'true', pageIndex: page,
            pageSize: commentBatchSize, sortDescending: this.filters.sortDescending });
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
        return fetch2(`/api/comment/list?${params}`, 'GET');
    },

    recordPage(page, data) {
        this.loadedPageCount = page;
        this.pageCount = data.pageCount;
        this.totalRows = data.totalItemCount;
        this.statusCounts = data.statusCounts;
    },

    async loadData(selectionIndex = 0) {
        const requestId = ++this.listRequestId;
        this.isLoading = true;
        this.loadFailed = false;
        this.isLoadingMore = false;
        this.loadMoreFailed = false;
        try {
            const items = new Map();
            let page = 1;
            let data = await this.fetchComments(page);
            while (requestId === this.listRequestId) {
                for (const comment of data.items) items.set(comment.id, comment);
                if (page >= Math.min(this.loadedPageCount, data.pageCount)) break;
                data = await this.fetchComments(++page);
            }
            if (requestId !== this.listRequestId) return false;
            this.comments = Array.from(items.values(), comment => ({ ...comment, excerpt: commentExcerpt(comment.commentContent) }));
            this.selectedCommentIds = this.selectedLoadedIds;
            this.recordPage(page, data);
            if (!this.selectedComment) this.selectComment(this.comments[Math.min(selectionIndex, this.comments.length - 1)]?.id ?? null);
            return true;
        } catch {
            if (requestId === this.listRequestId) this.loadFailed = true;
            return false;
        } finally {
            if (requestId === this.listRequestId) this.isLoading = false;
        }
    },

    get canLoadMore() {
        return this.loadedPageCount < this.pageCount && !this.isLoading && !this.loadFailed &&
            !this.isLoadingMore && !this.isMutating && !this.deleteDialogOpen;
    },

    observeListEnd(target, active) {
        this.loadMoreObserver?.disconnect();
        if (!active) return;
        this.loadMoreObserver ??= new IntersectionObserver(entries => {
            if (!this.loadMoreFailed && entries.some(entry => entry.isIntersecting)) this.loadMoreComments();
        }, { root: this.$refs.commentList, rootMargin: '0px 0px 160px' });
        this.loadMoreObserver.observe(target);
    },

    async loadMoreComments() {
        if (!this.canLoadMore) return false;
        const requestId = this.listRequestId;
        const page = this.loadedPageCount + 1;
        this.isLoadingMore = true;
        try {
            const data = await this.fetchComments(page);
            if (requestId !== this.listRequestId) return false;
            const ids = new Set(this.comments.map(comment => comment.id));
            const appended = data.items.filter(comment => !ids.has(comment.id))
                .map(comment => ({ ...comment, excerpt: commentExcerpt(comment.commentContent) }));
            this.comments = [...this.comments, ...appended];
            this.recordPage(page, data);
            this.loadMoreFailed = false;
            return true;
        } catch {
            if (requestId === this.listRequestId) this.loadMoreFailed = true;
            return false;
        } finally {
            if (requestId === this.listRequestId) this.isLoadingMore = false;
        }
    },

    async retryLoadMore(trigger) {
        const index = this.comments.length;
        if (await this.loadMoreComments() && [trigger, document.body].includes(document.activeElement)) {
            this.$nextTick(() => this.$refs.commentRows?.querySelectorAll('.comment-select')[index]?.focus());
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

    resetResults() {
        this.loadedPageCount = 0;
        this.selectedCommentIds = [];
        this.$refs.commentList?.scrollTo(0, 0);
        return this.loadData();
    },

    setStatus(status) {
        if (this.status === status) return;
        const url = new URL(window.location.href);
        if (status === 'all') url.searchParams.delete('status');
        else url.searchParams.set('status', status);
        window.history.replaceState(window.history.state, '', url);
        this.status = status;
        return this.resetResults();
    },

    submitSearch() {
        this.search = this.searchInput.trim();
        return this.resetResults();
    },

    async removeCriterion(key, trigger) {
        // The criterion element leaves the DOM while the list is loading.
        const { commentRows, searchInput } = this.$refs;
        if (key === 'search') this.search = this.searchInput = '';
        else this.filters[key] = emptyFilters[key];
        const refresh = this.resetResults();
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
        return this.resetResults();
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
        const targets = isBatch ? this.selectedLoadedIds : (this.selectedComment ? [commentId] : []);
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
                const selectedIds = new Set(this.selectedLoadedIds);
                if (this.isLoading || this.loadFailed || (isBatch && targets.some(id => !selectedIds.has(id)))) {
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
}));
