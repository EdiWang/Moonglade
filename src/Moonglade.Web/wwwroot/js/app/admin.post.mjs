import { offerUndo } from './admin.recyclebin.batch.mjs';
import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { parseUtcDate, getLocalizedString } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { escapeHtml, showConfirmModal, hideConfirmModal } from './adminModal.mjs';
import { withPagination } from './admin.pagination.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';
import { createPostTools } from './admin.post.tools.mjs?v=2';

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
    categoryRequest: null,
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
        this.loadCategories().catch(error);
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

    filterParams(title = this.titleFilter) {
        const params = { sortDescending: this.sortDescending };
        if (title) params.title = title;
        for (const [key, value] of Object.entries(this.filters)) {
            if (value) params[key] = value;
        }
        return params;
    },

    buildQuery(filters = this.filterParams()) {
        return new URLSearchParams({ pageIndex: this.currentPage, pageSize: this.pageSize, ...filters });
    },

    apiQuery() {
        const { from, to, ...filters } = this.filterParams();
        if (from) filters.publishedFrom = localBoundary(from);
        if (to) filters.publishedBefore = localBoundary(to, true);
        return this.buildQuery(filters);
    },

    async loadData(scrollTop = 0) {
        const previewId = this.previewPost?.id;
        this.closePreview();
        this.selected = [];
        const id = ++this.requestId;
        this.isLoading = true;
        try {
            const data = await fetch2(`/api/post/list?${this.apiQuery()}`, 'GET');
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
        const options = await fetch2(`/api/${endpoint}/list`, 'GET');
        this[key] = options.sort((a, b) => a.displayName.localeCompare(b.displayName));
    },

    loadCategories() {
        return this.categoryRequest ??= this.loadOptions('category', 'categories').catch(err => {
            this.categoryRequest = null;
            throw err;
        });
    },

    openFilter() {
        this.loadCategories().catch(error);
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
        if (action.endsWith('Tags')) this.loadOptions('tags', 'tags').catch(error);
        if (action.endsWith('Categories')) this.loadCategories().catch(error);
        this.bulkDialog ??= new bootstrap.Modal(this.$refs.bulkDialog);
        this.bulkDialog.show();
    },

    async submitBulk() {
        if (this.saving || !this.selected.length || (this.bulkAction !== 'Recycle' && !this.targets.length)) return;
        this.saving = true;
        try {
            const ids = [...this.selected];
            const response = await fetch2('/api/post/bulk', 'POST', {
                postIds: ids,
                action: this.bulkAction,
                targetIds: this.targets.map(Number)
            }, { rawResponse: true });
            if (this.bulkAction === 'Recycle') offerUndo(response, ids, () => this.loadData());
            this.bulkDialog.hide();
            if (this.bulkAction !== 'Recycle') success(getLocalizedString('bulkResult').replace('{0}', await response.json()));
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
                    const response = await fetch2(`/api/post/${post.id}/recycle`, 'DELETE', null, { rawResponse: true });
                    offerUndo(response, [post.id], () => this.loadData());
                    await this.loadData(document.querySelector('.admin-main-body').scrollTop);
                } catch (err) {
                    error(err);
                } finally {
                    hideConfirmModal();
                }
            }
        });
    },

    get previewItems() {
        return this.posts;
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
    }
}, sizes));
