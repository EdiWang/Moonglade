import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { parseUtcDate, getLocalizedString, toUtcDatePath } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { escapeHtml, showConfirmModal, hideConfirmModal } from './adminModal.mjs';
import { withPagination } from './admin.pagination.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';
import { createPostTools } from './admin.post.tools.mjs';

const sizeKey = 'admin.posts.pageSize';
const densityKey = 'admin.posts.density';
const densities = ['comfortable', 'standard', 'compact'];
const emptyFilters = { categoryId: '', tag: '', contentAbstract: '', from: '', to: '', featured: '', outdated: '' };

function localBoundary(date, nextDay = false) {
    const boundary = new Date(date + 'T00:00:00');
    if (nextDay) boundary.setDate(boundary.getDate() + 1);
    return boundary.toISOString();
}

const sizes = [10, 20, 50, 100];
const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium' });

Alpine.data('postManager', () => withPagination(20, {
    ...createPostTools(),
    posts: [],
    totalPages: 0,
    isLoading: true,
    searchText: '',
    titleFilter: '',
    filters: { ...emptyFilters },
    draft: { ...emptyFilters },
    density: 'standard',
    categories: [],
    tags: [],
    selected: [],
    targets: [],
    targetSearch: '',
    bulkAction: '',
    bulkLabel: '',
    bulkDialog: null,
    saving: false,
    sortDescending: 'true',
    filterCanvas: null,
    popStateHandler: null,
    searchTimer: null,
    requestId: 0,

    init() {
        this.initTools();
        const density = localStorage.getItem(densityKey);
        if (densities.includes(density)) this.density = density;
        this.loadOptions('category', 'categories');
        this.popStateHandler = () => {
            clearTimeout(this.searchTimer);
            const savedSize = Number(localStorage.getItem(sizeKey));
            this.pageSize = sizes.includes(savedSize) ? savedSize : 20;
            const params = this.initPageFromUrl();
            this.readFilters(params);
            this.loadData(history.state?.scrollTop ?? 0);
        };
        window.addEventListener('popstate', this.popStateHandler);
        this.popStateHandler();
    },

    destroy() {
        this.destroyTools();
        window.removeEventListener('popstate', this.popStateHandler);
        clearTimeout(this.searchTimer);
        this.filterCanvas?.dispose();
        this.bulkDialog?.dispose();
    },

    readFilters(params) {
        this.searchText = this.titleFilter = params.get('title') || '';
        for (const key of Object.keys(emptyFilters)) {
            this.filters[key] = params.get(key) || '';
        }
        this.sortDescending = params.get('sortDescending') === 'false' ? 'false' : 'true';
    },

    buildQuery(forApi = false) {
        const params = new URLSearchParams({
            pageIndex: this.currentPage,
            pageSize: this.pageSize,
            sortDescending: this.sortDescending
        });
        if (this.titleFilter) params.set('title', this.titleFilter);
        for (const [key, value] of Object.entries(this.filters)) {
            if (!value) continue;
            if (forApi && key === 'from') params.set('publishedFrom', localBoundary(value));
            else if (forApi && key === 'to') params.set('publishedBefore', localBoundary(value, true));
            else params.set(key, value);
        }
        return params.toString();
    },

    async loadData(scrollTop = 0) {
        const previewId = this.previewPost?.id;
        this.closePreview();
        this.selected = [];
        const id = ++this.requestId;
        this.isLoading = true;
        try {
            const data = await fetch2(`/api/post/list?${this.buildQuery(true)}`, 'GET');
            if (id !== this.requestId) return;

            this.totalRows = data.totalItemCount ?? 0;
            this.totalPages = data.pageCount ?? 0;
            const lastPage = Math.max(1, this.totalPages);
            if (this.currentPage > lastPage) {
                this.currentPage = lastPage;
                history.replaceState(null, '', `?${this.buildQuery()}`);
                return this.loadData();
            }

            this.posts = data.items.map(post => {
                const date = parseUtcDate(post.pubDateUtc);
                return {
                    ...post,
                    categoriesLabel: post.categories.join(' · '),
                    tagsLabel: post.tags.join(' · '),
                    updated: parseUtcDate(post.lastModifiedUtc)?.toLocaleDateString(),
                    date: date ? dateFormat.format(date) : '',
                    timestamp: date?.toLocaleString() ?? ''
                };
            });
            if (previewId && this.posts.length) {
                this.preview(this.posts.find(p => p.id === previewId) ?? this.posts[0]);
            }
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
        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k' && !event.altKey &&
            !document.querySelector('.modal.show, .offcanvas.show')) {
            event.preventDefault();
            this.openFinder();
            return;
        }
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

    setDensity(value) {
        this.density = value;
        localStorage.setItem(densityKey, value);
    },

    async loadOptions(endpoint, key) {
        try {
            const options = await fetch2(`/api/${endpoint}/list`, 'GET');
            this[key] = options.sort((a, b) => a.displayName.localeCompare(b.displayName));
        } catch (err) {
            error(err);
        }
    },

    openFilter() {
        this.draft = { ...this.filters };
        this.filterCanvas ??= createOffcanvas(this.$refs.filterCanvas);
        this.filterCanvas.show();
    },

    handleFilter() {
        this.filters = { ...this.draft, tag: this.draft.tag.trim(), contentAbstract: this.draft.contentAbstract.trim() };
        this.filterCanvas.hide();
        this.refreshList();
    },

    clearAdvancedFilters() {
        this.draft = { ...emptyFilters };
        this.handleFilter();
    },

    clearFilter() {
        this.searchText = this.titleFilter = '';
        this.filters = { ...emptyFilters };
        this.refreshList();
    },

    filterLabel(key) {
        const value = this.filters[key];
        if (key === 'categoryId') return this.categories.find(c => String(c.id) === value)?.displayName ?? value;
        if (key === 'featured' || key === 'outdated') return getLocalizedString(value === 'true' ? 'yes' : 'no');
        return value;
    },

    get selectedLabel() {
        return getLocalizedString('selectedCount').replace('{0}', this.selected.length);
    },

    get targetSummary() {
        const options = this.bulkAction.endsWith('Tags') ? this.tags : this.categories;
        return options.filter(item => this.targets.includes(String(item.id))).map(item => item.displayName).join(' · ');
    },

    get selectedPosts() {
        return this.posts.filter(post => this.selected.includes(post.id));
    },

    get targetOptions() {
        const options = this.bulkAction.endsWith('Tags') ? this.tags : this.categories;
        const search = this.targetSearch.trim().toLowerCase();
        return options.filter(item => item.displayName.toLowerCase().includes(search));
    },

    openBulk(action, label) {
        this.bulkAction = action;
        this.bulkLabel = label;
        this.targets = [];
        this.targetSearch = '';
        if (action.endsWith('Tags')) this.loadOptions('tags', 'tags');
        if (action.endsWith('Categories')) this.loadOptions('category', 'categories');
        this.bulkDialog ??= new bootstrap.Modal(this.$refs.bulkDialog);
        this.bulkDialog.show();
    },

    async submitBulk() {
        if (this.saving || !this.selected.length || (this.bulkAction !== 'Recycle' && !this.targets.length)) return;
        this.saving = true;
        try {
            const count = await fetch2('/api/post/bulk', 'POST', {
                postIds: this.selected,
                action: this.bulkAction,
                targetIds: this.targets.map(Number)
            });
            this.bulkDialog.hide();
            success(getLocalizedString('bulkResult').replace('{0}', count));
            await this.loadData(document.querySelector('.admin-main-body').scrollTop);
        } catch (err) {
            error(err);
        } finally {
            this.saving = false;
        }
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
        history.pushState(null, '', `?${this.buildQuery()}`);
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
        return Object.values(this.filters).filter(Boolean).length;
    },

    getPostUrl(post) {
        const utcDatePath = toUtcDatePath(post.pubDateUtc);
        return utcDatePath ? `/Post/${utcDatePath}/${post.slug}` : '#';
    }
}, sizes));
