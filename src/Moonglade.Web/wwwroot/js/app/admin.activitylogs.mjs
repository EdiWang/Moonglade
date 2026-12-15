import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { formatUtcTime, getLocalizedString, localDateBoundaryToUtcIso } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showConfirmModal, hideConfirmModal } from './adminModal.mjs';
import { withPagination } from './admin.pagination.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';

Alpine.data('activityLogManager', () => withPagination(10, {
    logs: [],
    eventTypeGroups: [],
    isLoading: true,
    exportUrl: null,
    selectedEventKeys: [],
    startDate: '',
    endDate: '',
    filterCanvas: null,
    currentDetail: null,
    selectedLogId: null,
    isDetailLoading: false,
    detailRequestId: 0,
    detailWidth: 350,
    minDetailWidth: 200,
    maxDetailWidth: 640,
    columnWidths: { time: 224, actor: 208 },
    minColumnWidth: 128,
    maxColumnWidth: 640,
    activeResize: null,

    async init() {
        this.initPageFromUrl();

        this.filterCanvas = createOffcanvas(this.$refs.filterCanvas);

        await this.loadEventTypes();
        await this.loadData();
    },

    async loadEventTypes() {
        try {
            this.eventTypeGroups = await fetch2('/api/activitylog/eventtypes', 'GET');
        } catch (err) {
            error(err);
        }
    },

    async loadData() {
        this.isLoading = true;
        this.detailRequestId++;
        this.selectedLogId = null;
        this.currentDetail = null;
        this.isDetailLoading = false;
        try {
            const params = new URLSearchParams({
                pageIndex: this.currentPage,
                pageSize: this.pageSize
            });

            if (this.selectedEventKeys.length > 0) {
                this.selectedEventKeys.forEach(key => params.append('eventKeys', key));
            }

            if (this.startDate) {
                const startUtc = localDateBoundaryToUtcIso(this.startDate);
                if (startUtc) params.append('startTimeUtc', startUtc);
            }

            if (this.endDate) {
                const endUtc = localDateBoundaryToUtcIso(this.endDate, true);
                if (endUtc) params.append('endTimeUtc', endUtc);
            }

            const data = await fetch2(`/api/activitylog/list?${params.toString()}`, 'GET');
            this.logs = data.items ?? [];
            this.totalRows = data.totalItemCount ?? 0;

            // Export the filters that produced the displayed rows, even if the filter form has pending edits.
            params.delete('pageIndex');
            params.delete('pageSize');
            this.exportUrl = '/api/activitylog/export' + (params.size ? `?${params}` : '');

            this.$nextTick(() => {
                this.$refs.logTable.scrollTop = 0;
                formatUtcTime();
            });
        } catch (err) {
            error(err);
        } finally {
            this.isLoading = false;
        }
    },

    async handleFilter() {
        this.currentPage = 1;
        await this.loadData();
        this.updateUrl();
        this.filterCanvas.hide();
    },

    async clearFilter() {
        this.selectedEventKeys = [];
        this.startDate = '';
        this.endDate = '';
        this.currentPage = 1;
        await this.loadData();
        this.updateUrl();
        this.filterCanvas.hide();
    },

    clearAllLogs() {
        const clearAll = getLocalizedString('clearAll');
        showConfirmModal({
            title: clearAll,
            body: getLocalizedString('confirmClearAllLogs'),
            confirmText: clearAll,
            confirmClass: 'btn-outline-danger',
            confirmIcon: 'bi-trash',
            onConfirm: async () => {
                try {
                    await fetch2('/api/activitylog/clear', 'DELETE');
                    this.currentPage = 1;
                    await this.loadData();
                    success(getLocalizedString('logsCleared'));
                } catch (err) {
                    error(err);
                } finally {
                    hideConfirmModal();
                }
            }
        });
    },

    setDetailWidth(width) {
        this.detailWidth = Math.max(this.minDetailWidth, Math.min(width, this.maxDetailWidth));
    },

    setColumnWidth(column, width) {
        this.columnWidths[column] = Math.max(this.minColumnWidth, Math.min(width, this.maxColumnWidth));
    },

    startResize(event, column = null) {
        if (event.button !== 0 || this.activeResize) return;
        event.currentTarget.setPointerCapture(event.pointerId);
        const width = column === null ? this.detailWidth : this.columnWidths[column];
        this.activeResize = { pointerId: event.pointerId, x: event.clientX, width, column };
    },

    moveResize(event) {
        const drag = this.activeResize;
        if (drag?.pointerId !== event.pointerId) return;
        const delta = event.clientX - drag.x;
        if (drag.column === null) {
            this.setDetailWidth(drag.width - delta);
        } else {
            this.setColumnWidth(drag.column, drag.width + delta);
        }
    },

    endResize(event) {
        if (this.activeResize?.pointerId === event.pointerId) this.activeResize = null;
    },

    async showDetail(logId) {
        const requestId = ++this.detailRequestId;
        this.selectedLogId = logId;
        this.currentDetail = null;
        this.isDetailLoading = true;
        try {
            const detail = await fetch2(`/api/activitylog/${logId}/metadata`, 'GET');
            if (requestId !== this.detailRequestId) return;
            this.currentDetail = detail;
            this.$nextTick(() => {
                this.$refs.detailBody.scrollTop = 0;
                formatUtcTime();
            });
        } catch (err) {
            if (requestId === this.detailRequestId) {
                this.selectedLogId = null;
                error(err);
            }
        } finally {
            if (requestId === this.detailRequestId) this.isDetailLoading = false;
        }
    },

    get hasLogs() {
        return this.logs.length > 0;
    },

    openFilter() {
        this.filterCanvas.show();
    },

    toggleEventKey(value) {
        const index = this.selectedEventKeys.indexOf(value);
        if (index === -1) {
            this.selectedEventKeys.push(value);
        } else {
            this.selectedEventKeys.splice(index, 1);
        }
    },

    get activeFilterCount() {
        let count = this.selectedEventKeys.length;
        if (this.startDate) count++;
        if (this.endDate) count++;
        return count;
    },

    get hasDetailContext() {
        const detail = this.currentDetail;
        return !!(detail?.targetId || detail?.targetDisplayName || detail?.ipAddress || detail?.userAgent);
    },

    get hasSettingsChanges() {
        return Array.isArray(this.currentDetail?.changes);
    },

    formatActorKind(kind) {
        return kind ? getLocalizedString(`actor${kind}`) : '';
    },

    formatDetailValue(value, key) {
        if (value === null || value === undefined) return '\u2014';
        if (typeof value === 'boolean') return getLocalizedString(value ? 'yes' : 'no');
        if (Array.isArray(value)) return value.map(item => this.formatDetailValue(item, key)).join(', ');
        if (key === 'PostStatus' && ['Draft', 'Published', 'Scheduled'].includes(value)) {
            return getLocalizedString(value.toLowerCase());
        }
        const choices = {
            SideBarOption: { Right: 'right', Left: 'left', Disabled: 'disabled' },
            DefaultEditor: { Html: 'html', Markdown: 'markdown' },
            PostTitleAlignment: { Left: 'left', Center: 'center' },
            CommentProvider: { BuiltIn: 'builtIn', ThirdParty: 'thirdParty' },
            CommentOrder: { OldToNew: 'oldToNew', NewToOld: 'newToOld' },
            WordFilterMode: { Mask: 'maskWord', Block: 'blockComment' },
            FeedType: { Rss: 'rss', Atom: 'atom', Both: 'both' }
        };
        const label = choices[key]?.[value];
        if (label) return getLocalizedString(label);
        return String(value);
    }
}, [10, 20, 30, 40, 50]));
