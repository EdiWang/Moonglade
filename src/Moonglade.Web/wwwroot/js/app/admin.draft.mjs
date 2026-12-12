import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';
import { createQuickOpen } from './admin.post.quick-open.mjs';
import { draftList, prepareDrafts } from './admin.draft.list.mjs';

const collapseKey = 'admin.drafts.collapsed';

Alpine.data('draftManager', () => ({
    ...createQuickOpen(),
    posts: [],
    groups: [],
    resume: null,
    collapsed: false,
    isLoading: true,
    failed: false,
    searchText: history.state?.draftSearch ?? '',
    sort: history.state?.draftSort ?? 'recent',
    timer: null,

    init() {
        this.initFinder();
        try {
            this.collapsed = localStorage.getItem(collapseKey) === 'true';
        } catch {
            // Browser storage is optional.
        }
        this.$watch('searchText', () => this.refresh());
        this.$watch('sort', () => this.refresh());
        this.timer = setInterval(() => this.refresh(false), 60000);
        this.loadPosts();
    },

    destroy() {
        this.destroyFinder();
        clearInterval(this.timer);
    },

    async loadPosts() {
        this.isLoading = true;
        this.failed = false;
        try {
            const data = await fetch2('/api/post/drafts', 'GET');
            this.posts = prepareDrafts(data.posts);
            this.refresh(false);
        } catch {
            this.failed = true;
        } finally {
            this.isLoading = false;
        }
        this.$nextTick(() => document.querySelector('.admin-main-body').scrollTop = history.state?.scrollTop ?? 0);
    },

    refresh(reset = true) {
        const groups = draftList(this.posts, this.searchText, this.sort, new Date(), getLocalizedString('locale'));
        this.resume = this.searchText.trim() ? null : groups.flatMap(group => group.posts).find(post => post.id === this.posts[0]?.id);
        this.groups = this.resume && !this.collapsed && this.posts.length === 1 ? [] : groups;
        if (reset) {
            history.replaceState({ ...history.state, draftSearch: this.searchText, draftSort: this.sort, scrollTop: 0 }, '');
            document.querySelector('.admin-main-body').scrollTop = 0;
        }
    },

    toggleResume() {
        this.collapsed = !this.collapsed;
        this.refresh(false);
        try {
            localStorage.setItem(collapseKey, String(this.collapsed));
        } catch {
            // Keep the current state for this visit.
        }
    },

    label: getLocalizedString,

    recycle(post) {
        showConfirmModal({
            title: getLocalizedString('recycle'),
            body: escapeHtml(getLocalizedString('confirmDelete')) + '<br><strong>' + escapeHtml(post.title) + '</strong>',
            confirmText: getLocalizedString('recycle'),
            confirmClass: 'btn-outline-danger',
            confirmIcon: 'bi-trash',
            onConfirm: async () => {
                try {
                    await fetch2('/api/post/' + post.id + '/recycle', 'DELETE');
                    this.posts = this.posts.filter(item => item.id !== post.id);
                    this.refresh(false);
                    success(getLocalizedString('postDeleted'));
                } catch (err) {
                    error(err);
                } finally {
                    hideConfirmModal();
                }
            }
        });
    }
}));
