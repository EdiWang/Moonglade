import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { createQuickOpen } from './admin.post.quick-open.mjs';
import { createPostPreview } from './admin.post.preview.mjs';
import { adjustSchedule } from './admin.scheduled.list.mjs';
import { applyBatch, summary } from './admin.recyclebin.batch.mjs';
import { selectRows, selectionRange, restoreTotals, prepareDeletedPosts, deletedPostView, restoreEffect, previousDays } from './admin.recyclebin.list.mjs';

const densityKey = 'admin.recyclebin.density';

Alpine.data('deletedPosts', () => ({
    ...createQuickOpen(),
    ...createPostPreview('/api/post/recyclebin/'),
    previewItems: [],
    selected: [],
    anchor: null,
    batch: [],
    processed: 0,
    report: '',
    skipped: false,
    actors: [],
    mode: 'Original',
    proposed: '',
    validation: '',
    zone: Intl.DateTimeFormat().resolvedOptions().timeZone,
    posts: [],
    categories: [],
    tags: [],
    filters: { search: '', status: 'All', category: '', tag: '', sort: 'deleted', actor: '', from: '', to: '' },
    view: { rows: [], groups: [], counts: {} },
    density: 'standard',
    expanded: null,
    filterOpen: false,
    isLoading: false,
    failed: false,
    saving: false,
    version: '',
    now: new Date(),
    action: '',
    target: null,
    effect: '',
    confirmation: '',

    init() {
        this.initFinder();
        this.labels = document.getElementById('localizedStrings').dataset;
        this.relative = new Intl.RelativeTimeFormat(this.labels.locale, { style: 'short' });
        this.modal = new bootstrap.Modal(this.$refs.confirm);
        this.$refs.confirm.addEventListener('shown.bs.modal', () => this.$refs.cancel.focus());
        this.$refs.confirm.addEventListener('hide.bs.modal', event => {
            if (this.saving) event.preventDefault();
        });
        this.$refs.confirm.addEventListener('hidden.bs.modal', () => {
            this.action = '';
            this.target = null;
            this.batch = [];
            this.trigger?.focus();
        });
        try {
            const value = localStorage.getItem(densityKey);
            if (['compact', 'comfortable'].includes(value)) this.density = value;
        } catch {
            // Storage is optional.
        }
        this.$watch('filters', () => {
            this.resetSelection();
            this.refresh();
            document.querySelector('.admin-main-body').scrollTop = 0;
        });
        this.timer = setInterval(() => {
            this.now = new Date();
            this.refresh();
        }, 30000);
        this.load();
    },

    destroy() {
        clearInterval(this.timer);
        this.destroyFinder();
        this.closePreview();
        this.modal.dispose();
    },

    setDensity(value) {
        this.density = value;
        try {
            localStorage.setItem(densityKey, value);
        } catch {
            // Keep the preference for this visit.
        }
    },

    refresh() {
        const index = this.previewItems.findIndex(p => p.id === this.previewPost?.id);
        this.view = deletedPostView(this.posts, this.filters, this.now);
        this.previewItems = this.view.rows;
        if (!this.previewPost) return;
        const current = this.previewItems.find(p => p.id === this.previewPost.id);
        if (current && current.deletedAtUtc === this.previewPost.deletedAtUtc) this.previewPost = current;
        else if (this.previewItems.length) this.preview(current ?? this.previewItems[Math.max(0, Math.min(index, this.previewItems.length - 1))]);
        else this.closePreview();
    },

    deletionTime(post) {
        if (!post.deleted) return this.labels.unknownDate;
        const minutes = Math.floor((this.now - post.deleted) / 60000);
        if (minutes < 1) return this.labels.justNow;
        if (minutes < 60) return this.relative.format(-minutes, 'minute');
        if (minutes < 1440) return this.relative.format(-Math.floor(minutes / 60), 'hour');
        return post.deletedLabel;
    },

    setRange(days) {
        Object.assign(this.filters, previousDays(new Date(), days));
    },

    changeDate(input, field) {
        if (input.reportValidity()) this.filters[field] = input.value;
        else input.value = this.filters[field];
    },

    clearFilters() {
        Object.assign(this.filters, { search: '', status: 'All', category: '', tag: '', actor: '', from: '', to: '' });
    },

    async load() {
        if (this.isLoading || this.saving || this.action) return;
        this.resetSelection();
        this.isLoading = true;
        try {
            const response = await fetch2('/api/post/list/recyclebin', 'GET', null, { rawResponse: true });
            const data = await response.json();
            this.posts = prepareDeletedPosts(data.posts, getLocalizedString('locale'));
            const actors = new Map();
            for (const post of this.posts) {
                post.actorName ||= post.actor === 'unknown' ? this.labels.unknown : this.labels.unknown + ' · ' + post.actor.slice(0, 8);
                post.statusLabel = getLocalizedString(post.status.toLowerCase());
                actors.set(post.actor, post.actorName);
            }
            this.actors = [...actors].map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name));
            if (!actors.has(this.filters.actor)) this.filters.actor = '';
            this.version = response.headers.get('X-Recycle-Bin-Version');
            const options = key => [...new Set(this.posts.flatMap(p => p[key]))].sort((a, b) => a.localeCompare(b));
            this.categories = options('categories');
            this.tags = options('tags');
            if (!this.categories.includes(this.filters.category)) this.filters.category = '';
            if (!this.tags.includes(this.filters.tag)) this.filters.tag = '';
            if (!this.posts.length) this.clearFilters();
            this.now = new Date();
            this.refresh();
            this.failed = false;
        } catch {
            this.failed = true;
        } finally {
            this.isLoading = false;
        }
    },

    resetSelection() {
        this.selected = [];
        this.anchor = null;
    },

    selectGroup(rows, checked) {
        this.selected = selectRows(this.selected, rows, checked);
        this.anchor = null;
    },

    selectPost(post, event) {
        const rows = event.shiftKey ? selectionRange(this.view.rows, this.anchor, post.id) : [post];
        this.selected = selectRows(this.selected, rows, event.target.checked);
        this.anchor = post.id;
    },

    groupCount(rows) {
        const ids = new Set(this.selected);
        return rows.filter(row => ids.has(row.id)).length;
    },

    get totals() {
        return restoreTotals(this.batch, this.mode === 'Draft', this.now);
    },

    openBatch(operation, trigger) {
        if (!this.selected.length || this.isLoading || this.saving || this.action || this.failed) return;
        const ids = new Set(this.selected);
        this.batch = this.view.rows.filter(p => ids.has(p.id));
        if (!this.batch.length) return;
        this.processed = 0;
        this.openAction(operation === 'delete' ? 'delete' : 'restore', null, trigger);
        this.mode = operation === 'draft' ? 'Draft' : 'Automatic';
    },

    async commitBatch() {
        this.saving = true;
        const operation = this.action === 'delete' ? 'delete' : this.mode === 'Draft' ? 'draft' : 'restore';
        try {
            const result = await applyBatch(this.batch, operation, count => { this.processed = count; });
            this.report = summary(result);
            document.querySelector('.admin-main-body').scrollTop = 0;
            this.skipped = !!(result.skipped || result.pending);
        } finally {
            this.saving = false;
            this.modal.hide();
            this.action = '';
            await this.load();
        }
    },

    openAction(action, post, trigger) {
        if (this.saving || this.isLoading || this.action) return;
        this.report = '';
        this.trigger = trigger;
        this.action = action;
        this.target = post;
        this.confirmation = '';
        this.effect = post ? restoreEffect(post, new Date()) : '';
        this.mode = ['overdue', 'missing'].includes(this.effect) ? 'Draft' : 'Original';
        this.validation = '';
        this.proposed = '';
        if (action === 'restore' && this.effect === 'draft') this.commit();
        else this.modal.show();
    },

    adjust(hours) {
        this.proposed = adjustSchedule(new Date(), hours, new Date());
        this.validation = '';
    },

    async commit() {
        const { action, target, version } = this;
        if (!action || this.saving || this.isLoading) return;
        if (action === 'empty' && (this.confirmation !== 'DELETE' || !version)) return;
        if (this.batch.length) {
            if (action === 'delete' && this.confirmation !== 'DELETE') return;
            return this.commitBatch();
        }
        if (action === 'restore' && this.effect !== restoreEffect(target, new Date())) {
            this.effect = restoreEffect(target, new Date());
            this.mode = 'Draft';
            this.$refs.cancel.focus();
            return;
        }
        const empty = action === 'empty';
        const restore = action === 'restore';
        const path = empty ? 'recyclebin?version=' + encodeURIComponent(version) :
            target.id + (restore ? '/restore' : '/destroy?deletedAt=' + encodeURIComponent(target.deletedAtUtc ?? ''));
        const payload = restore ? { mode: this.mode, expectedDeletedAtUtc: target.deletedAtUtc } : null;
        if (restore && this.mode === 'Reschedule') {
            if (!this.proposed) return;
            payload.scheduledPublishLocalTime = this.proposed;
            payload.clientTimeZoneId = this.zone;
        }
        this.saving = true;
        try {
            await fetch2('/api/post/' + path, restore ? 'POST' : 'DELETE', payload, { includeStatus: true });
            this.posts = this.posts.filter(p => !empty && p.id !== target.id);
            this.version = '';
            this.refresh();
            success(getLocalizedString(empty ? 'cleared' : restore ? 'postRestored' : 'postDeleted'));
        } catch (err) {
            if (err.status === 400 && this.mode === 'Reschedule') {
                this.validation = err.message;
                return;
            }
            error(err.message);
        } finally {
            this.saving = false;
        }
        this.modal.hide();
        this.action = '';
        await this.load();
    }
}));
