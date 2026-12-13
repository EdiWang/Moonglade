import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { createQuickOpen } from './admin.post.quick-open.mjs';
import { prepareDeletedPosts, deletedPostView, restoreEffect } from './admin.recyclebin.list.mjs';

const densityKey = 'admin.recyclebin.density';

Alpine.data('deletedPosts', () => ({
    ...createQuickOpen(),
    posts: [],
    categories: [],
    tags: [],
    filters: { search: '', status: 'All', category: '', tag: '', sort: 'recent' },
    view: { rows: [], counts: {} },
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
        this.modal = new bootstrap.Modal(this.$refs.confirm);
        this.$refs.confirm.addEventListener('shown.bs.modal', () => this.$refs.cancel.focus());
        this.$refs.confirm.addEventListener('hide.bs.modal', event => {
            if (this.saving) event.preventDefault();
        });
        this.$refs.confirm.addEventListener('hidden.bs.modal', () => {
            this.action = '';
            this.target = null;
            this.trigger?.focus();
        });
        try {
            const value = localStorage.getItem(densityKey);
            if (['compact', 'comfortable'].includes(value)) this.density = value;
        } catch {
            // Storage is optional.
        }
        this.$watch('filters', () => {
            this.refresh();
            document.querySelector('.admin-main-body').scrollTop = 0;
        });
        this.timer = setInterval(() => this.now = new Date(), 30000);
        this.load();
    },

    destroy() {
        clearInterval(this.timer);
        this.destroyFinder();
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
        this.view = deletedPostView(this.posts, this.filters);
    },

    clearFilters() {
        Object.assign(this.filters, { search: '', status: 'All', category: '', tag: '' });
    },

    async load() {
        if (this.isLoading || this.saving || this.action) return;
        this.isLoading = true;
        try {
            const response = await fetch2('/api/post/list/recyclebin', 'GET', null, { rawResponse: true });
            const data = await response.json();
            this.posts = prepareDeletedPosts(data.posts, getLocalizedString('locale'));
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

    openAction(action, post, trigger) {
        if (this.saving || this.isLoading || this.action) return;
        this.trigger = trigger;
        this.action = action;
        this.target = post;
        this.confirmation = '';
        this.effect = post ? restoreEffect(post, new Date()) : '';
        if (action === 'restore' && this.effect === 'draft') this.commit();
        else this.modal.show();
    },

    async commit() {
        const { action, target, version } = this;
        if (!action || this.saving || this.isLoading) return;
        if (action === 'empty' && (this.confirmation !== 'DELETE' || !version)) return;
        if (action === 'restore' && this.effect !== restoreEffect(target, new Date())) {
            this.effect = restoreEffect(target, new Date());
            this.$refs.cancel.focus();
            return;
        }
        const empty = action === 'empty';
        const restore = action === 'restore';
        const path = empty ? 'recyclebin?version=' + encodeURIComponent(version) :
            target.id + (restore ? '/restore' : '/destroy');
        this.saving = true;
        try {
            await fetch2('/api/post/' + path, restore ? 'POST' : 'DELETE', null, { includeStatus: true });
            this.posts = this.posts.filter(p => !empty && p.id !== target.id);
            this.version = '';
            this.refresh();
            success(getLocalizedString(empty ? 'cleared' : restore ? 'postRestored' : 'postDeleted'));
        } catch (err) {
            error(err.message);
        } finally {
            this.saving = false;
            this.modal.hide();
            this.action = '';
            await this.load();
        }
    }
}));
