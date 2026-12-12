import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { parseUtcDate, getLocalizedString, toUtcDatePath } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { escapeHtml, showConfirmModal, hideConfirmModal } from './adminModal.mjs';
import { withPagination } from './admin.pagination.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';

const sizeKey = 'admin.posts.pageSize';
const sizes = [10, 20, 50, 100];
const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium' });

Alpine.data('postManager', () => withPagination(20, {
    posts: [],
    totalPages: 0,
    isLoading: true,
    searchText: '',
    titleFilter: '',
    abstractFilter: '',
    tagFilter: '',
    draftAbstract: '',
    draftTag: '',
    sortDescending: 'true',
    filterCanvas: null,
    popStateHandler: null,
    searchTimer: null,
    requestId: 0,

    init() {
        this.popStateHandler = () => {
            clearTimeout(this.searchTimer);
            const savedSize = Number(localStorage.getItem(sizeKey));
            this.pageSize = sizes.includes(savedSize) ? savedSize : 20;
            const params = this.initPageFromUrl();
            this.searchText = this.titleFilter = params.get('title') || '';
            this.abstractFilter = params.get('contentAbstract') || '';
            this.tagFilter = params.get('tag') || '';
            this.sortDescending = params.get('sortDescending') === 'false' ? 'false' : 'true';
            this.loadData(history.state?.scrollTop ?? 0);
        };
        window.addEventListener('popstate', this.popStateHandler);
        this.popStateHandler();
    },

    destroy() {
        window.removeEventListener('popstate', this.popStateHandler);
        clearTimeout(this.searchTimer);
        this.filterCanvas?.dispose();
    },

    get query() {
        const params = new URLSearchParams({
            pageIndex: this.currentPage,
            pageSize: this.pageSize,
            sortDescending: this.sortDescending
        });
        if (this.titleFilter) params.set('title', this.titleFilter);
        if (this.abstractFilter) params.set('contentAbstract', this.abstractFilter);
        if (this.tagFilter) params.set('tag', this.tagFilter);
        return params.toString();
    },

    async loadData(scrollTop = 0) {
        const id = ++this.requestId;
        this.isLoading = true;
        try {
            const data = await fetch2(`/api/post/list?${this.query}`, 'GET');
            if (id !== this.requestId) return;

            this.totalRows = data.totalItemCount ?? 0;
            this.totalPages = data.pageCount ?? 0;
            const lastPage = Math.max(1, this.totalPages);
            if (this.currentPage > lastPage) {
                this.currentPage = lastPage;
                history.replaceState(null, '', `?${this.query}`);
                return this.loadData();
            }

            this.posts = data.items.map(post => {
                const date = parseUtcDate(post.pubDateUtc);
                return {
                    ...post,
                    date: date ? dateFormat.format(date) : '',
                    timestamp: date?.toLocaleString() ?? ''
                };
            });
        } catch (err) {
            if (id !== this.requestId) return;
            this.posts = [];
            this.totalRows = 0;
            this.totalPages = 0;
            error(err);
        } finally {
            if (id === this.requestId) {
                this.isLoading = false;
                this.$nextTick(() => document.querySelector('.admin-main-body').scrollTop = scrollTop);
            }
        }
    },

    rememberPosition() {
        history.replaceState({ ...history.state, scrollTop: document.querySelector('.admin-main-body').scrollTop }, '');
    },

    focusSearch(event) {
        if (event.key !== '/' || event.ctrlKey || event.metaKey || event.altKey ||
            event.target.closest('input, textarea, select, [contenteditable]') ||
            document.querySelector('.modal.show, .offcanvas.show')) return;
        event.preventDefault();
        this.$refs.search.focus();
        this.$refs.search.select();
    },

    queueSearch(event) {
        clearTimeout(this.searchTimer);
        if (!event.isComposing) {
            this.searchTimer = setTimeout(() => this.search(), 300);
        }
    },

    search() {
        clearTimeout(this.searchTimer);
        if (this.titleFilter === this.searchText.trim()) return;
        this.titleFilter = this.searchText.trim();
        this.refreshList();
    },

    openFilter() {
        this.draftAbstract = this.abstractFilter;
        this.draftTag = this.tagFilter;
        this.filterCanvas ??= createOffcanvas(this.$refs.filterCanvas);
        this.filterCanvas.show();
    },

    handleFilter() {
        this.abstractFilter = this.draftAbstract.trim();
        this.tagFilter = this.draftTag.trim();
        this.filterCanvas.hide();
        this.refreshList();
    },

    clearAdvancedFilters() {
        this.draftTag = this.draftAbstract = '';
        this.handleFilter();
    },

    clearFilter() {
        this.searchText = this.titleFilter = this.abstractFilter = this.tagFilter = '';
        this.refreshList();
    },

    refreshList() {
        this.currentPage = 1;
        this.updateUrl();
        this.loadData();
    },

    changePageSize(size) {
        this.pageSize = Number(size);
        localStorage.setItem(sizeKey, size);
        this.refreshList();
    },

    updateUrl() {
        history.pushState(null, '', `?${this.query}`);
    },

    async copyUrl(post) {
        try {
            await navigator.clipboard.writeText(new URL(this.getPostUrl(post), location.origin).href);
            success(getLocalizedString('copied'));
        } catch {
            error(getLocalizedString('copyError'));
        }
    },

    deletePost(post) {
        showConfirmModal({
            title: getLocalizedString('recycle'),
            body: `${escapeHtml(getLocalizedString('confirmDelete'))}<br><strong>${escapeHtml(post.title)}</strong>`,
            confirmText: getLocalizedString('recycle'),
            confirmClass: 'btn-outline-danger',
            confirmIcon: 'bi-trash',
            onConfirm: async () => {
                try {
                    await fetch2(`/api/post/${post.id}/recycle`, 'DELETE');
                    await this.loadData(document.querySelector('.admin-main-body').scrollTop);
                    success(getLocalizedString('postDeleted'));
                } catch (err) {
                    error(err);
                } finally {
                    hideConfirmModal();
                }
            }
        });
    },

    get hasPosts() {
        return this.posts.length > 0;
    },

    get rangeLabel() {
        if (!this.hasPosts) return '';
        const start = (this.currentPage - 1) * this.pageSize + 1;
        return `${start}–${start + this.posts.length - 1} / ${this.totalRows}`;
    },

    get activeFilterCount() {
        return Number(!!this.abstractFilter) + Number(!!this.tagFilter);
    },

    getPostUrl(post) {
        const utcDatePath = toUtcDatePath(post.pubDateUtc);
        return utcDatePath ? `/Post/${utcDatePath}/${post.slug}` : '#';
    }
}, sizes));
