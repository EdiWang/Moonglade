import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { success, error } from './toastService.mjs';
import { parseUtcDate, getLocalizedString, formatDateString, localDateBoundaryToUtcIso } from './utils.module.mjs';
import { showDeleteConfirmModal, hideConfirmModal } from './adminModal.mjs';
import { withPagination } from './admin.pagination.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';

const root = getLocalizedString('root');
const endpoint = root + 'api/mention';

const defaults = {
    domain: '', sourceTitle: '', targetPostTitle: '', startDate: '', endDate: '',
    sortBy: 'pingTimeUtc', sortDescending: 'true'
};

const relative = new Intl.RelativeTimeFormat(document.documentElement.lang || undefined, { numeric: 'auto' });

function calendarDay(date) {
    return Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()) / 86400000;
}

function present(item) {
    const domain = (item.domain || '').replace(/^www\./i, '');
    const date = parseUtcDate(item.pingTimeUtc);
    const age = date && calendarDay(new Date()) - calendarDay(date);
    return {
        ...item,
        title: item.displayTitle || item.sourceUrl,
        link: /^https?:\/\//i.test(item.sourceUrl) ? item.sourceUrl : null,
        post: item.publicRoute ? root + 'post/' + item.publicRoute : null,
        initial: domain.charAt(0).toUpperCase(),
        color: 'tone-' + Array.from(domain).reduce((hash, c) => (hash * 31 + c.charCodeAt(0)) % 5, 0),
        date: date && age >= 0 && age < 7 ? relative.format(-age, 'day') : date?.toLocaleDateString() ?? item.pingTimeUtc,
        time: date?.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
    };
}

Alpine.data('mentionManager', () => withPagination(20, {
    rows: [],
    groups: [],
    view: 'all',
    group: null,
    groupPage: 1,
    groupSort: 'latest',
    isLoading: true,
    failed: false,
    busy: false,
    requestId: 0,
    selected: [],
    anchor: null,
    term: '',
    search: '',
    filters: { ...defaults },
    draft: { ...defaults },
    detail: null,
    detailsLabel: getLocalizedString('details'),
    filterCanvas: null,
    detailCanvas: null,
    formatTime: formatDateString,

    init() {
        const params = this.initPageFromUrl();
        if (['post', 'website'].includes(params.get('view'))) this.view = params.get('view');
        this.filterCanvas = createOffcanvas(this.$refs.filterCanvas);
        this.detailCanvas = createOffcanvas(this.$refs.details);
        this.loadData();
    },

    get grouped() {
        return this.view !== 'all' && !this.group;
    },

    get chips() {
        return ['domain', 'sourceTitle', 'targetPostTitle', 'startDate', 'endDate']
            .filter(key => this.filters[key])
            .map(key => ({ key, label: getLocalizedString(key) + ': ' + this.filters[key] }));
    },

    get filtered() {
        return this.group || this.search || this.chips.length;
    },

    get timeSort() {
        if (this.filters.sortBy !== 'pingTimeUtc') return 'none';
        return this.filters.sortDescending === 'true' ? 'descending' : 'ascending';
    },

    get timeIcon() {
        return { none: 'bi-arrow-down-up', ascending: 'bi-arrow-up', descending: 'bi-arrow-down' }[this.timeSort];
    },

    sortTime() {
        this.filters.sortDescending = String(this.timeSort !== 'descending');
        this.filters.sortBy = 'pingTimeUtc';
        this.refresh();
    },

    switchView(view) {
        this.group = null;
        this.view = view;
        this.refresh();
    },

    drill(item) {
        this.groupPage = this.currentPage;
        this.group = item;
        this.refresh();
    },

    back() {
        this.group = null;
        this.currentPage = this.groupPage;
        this.loadData();
    },

    updateUrl() {
        const params = new URLSearchParams({ pageIndex: this.group ? this.groupPage : this.currentPage, pageSize: this.pageSize });
        if (this.view !== 'all') params.set('view', this.view);
        history.replaceState(null, '', '?' + params);
    },

    refresh() {
        this.currentPage = 1;
        this.loadData();
        document.querySelector('.admin-main-body').scrollTop = 0;
    },

    async loadData() {
        const id = ++this.requestId;
        this.isLoading = true;
        this.failed = false;
        this.clearSelection();
        this.rows = [];
        this.groups = [];
        const params = new URLSearchParams({ pageIndex: this.currentPage, pageSize: this.pageSize });
        const { domain, sourceTitle, targetPostTitle, startDate, endDate, sortBy, sortDescending } = this.filters;
        if (domain) params.set('domain', domain);
        if (sourceTitle) params.set('sourceTitle', sourceTitle);
        if (targetPostTitle) params.set('targetPostTitle', targetPostTitle);
        if (startDate) params.set('startTimeUtc', localDateBoundaryToUtcIso(startDate));
        if (endDate) params.set('endTimeUtc', localDateBoundaryToUtcIso(endDate, true));
        if (this.search) params.set('search', this.search);
        if (this.grouped) {
            params.set('groupBy', this.view);
            params.set('sortBy', this.groupSort);
        } else {
            params.set('sortBy', sortBy);
            params.set('sortDescending', sortDescending);
            if (this.group?.postId) params.set('postId', this.group.postId);
            else if (this.group) params.set('website', this.group.name);
        }

        try {
            const data = await fetch2(endpoint + '/list?' + params, 'GET');
            if (id !== this.requestId) return;
            this.totalRows = data.totalItemCount;
            if (this.currentPage > Math.max(1, this.totalPages)) {
                this.currentPage = Math.max(1, this.totalPages);
                return this.loadData();
            }
            if (this.grouped) this.groups = data.items;
            else this.rows = data.items.map(present);
            this.updateUrl();
        } catch (err) {
            if (id !== this.requestId) return;
            this.failed = true;
            this.totalRows = 0;
            error(err);
        } finally {
            if (id === this.requestId) this.isLoading = false;
        }
    },

    searchNow() {
        if (this.term.trim() === this.search) return;
        this.search = this.term.trim();
        this.refresh();
    },

    openFilter() {
        this.draft = { ...this.filters };
        this.filterCanvas.show();
    },

    applyFilters() {
        this.filters = { ...this.draft };
        this.filterCanvas.hide();
        this.refresh();
    },

    filterSite(domain) {
        this.view = 'website';
        this.groupPage = 1;
        this.group = { name: domain };
        this.refresh();
    },

    removeFilter(key) {
        this.filters[key] = '';
        this.refresh();
    },

    resetFilters() {
        this.term = this.search = '';
        this.draft = { ...defaults };
        this.applyFilters();
    },

    clearSelection() {
        this.selected = [];
        this.anchor = null;
    },

    selectPage(checked) {
        this.selected = checked ? this.rows.map(row => row.id) : [];
        this.anchor = null;
    },

    select(index, event) {
        const start = event.shiftKey && this.anchor !== null ? this.anchor : index;
        const ids = new Set(this.selected);
        for (let i = Math.min(start, index); i <= Math.max(start, index); i++) {
            if (event.target.checked) ids.add(this.rows[i].id);
            else ids.delete(this.rows[i].id);
        }
        this.selected = [...ids];
        this.anchor = index;
    },

    showDetails(item, element) {
        this.detail = item;
        this.detailCanvas.show(element.querySelector('button.btn') || element);
    },

    async copyUrl() {
        try {
            await navigator.clipboard.writeText(this.detail.sourceUrl);
            success(getLocalizedString('copied'));
        } catch {
            error(getLocalizedString('copyError'));
        }
    },

    deleteDetail() {
        const id = this.detail.id;
        this.$refs.details.addEventListener('hidden.bs.offcanvas', () => this.remove([id]), { once: true });
        this.detailCanvas.hide();
    },

    remove(selection) {
        const ids = [...selection];
        const body = ids.length === 1 ? getLocalizedString('confirmDeleteMention')
            : getLocalizedString('confirmDeleteMentions').replace('{0}', ids.length);
        this.confirmRemoval(body, ids);
    },

    async clearAll() {
        this.busy = true;
        try {
            const data = await fetch2(endpoint + '/list?pageSize=1', 'GET');
            if (!data.totalItemCount) return;
            this.confirmRemoval(getLocalizedString('confirmClearAll').replace('{0}', data.totalItemCount));
        } catch (err) {
            error(err);
        } finally {
            this.busy = false;
        }
    },

    confirmRemoval(body, ids) {
        showDeleteConfirmModal(body, async () => {
            if (this.busy) return;
            this.busy = true;
            try {
                await fetch2(ids ? endpoint : endpoint + '/clear', 'DELETE', ids);
                if (!ids) this.group = null;
                await this.loadData();
                success(!ids ? getLocalizedString('mentionsCleared') : ids.length === 1
                    ? getLocalizedString('mentionDeleted') : getLocalizedString('mentionsDeleted').replace('{0}', ids.length));
            } catch (err) {
                error(err);
            } finally {
                this.busy = false;
                hideConfirmModal();
            }
        });
    }
}, [10, 20, 30, 40, 50]));
