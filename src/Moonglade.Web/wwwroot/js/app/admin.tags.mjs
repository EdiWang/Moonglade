import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { success, error } from './toastService.mjs';
import { getLocalizedString } from './utils.module.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';

Alpine.data('tagManager', () => ({
    tags: [],
    isLoading: true,
    isSaving: false,
    saveError: '',
    tagFilter: '',
    editCanvas: null,
    editTrigger: null,
    selectedTag: null,
    tagName: '',
    tagPosts: null,
    postIdsToUnlink: [],
    isLoadingPosts: false,
    postsError: '',
    postListRequest: 0,

    async init() {
        const canvas = this.$refs.editTagCanvas;
        this.editCanvas = createOffcanvas(canvas);
        canvas.addEventListener('hide.bs.offcanvas', event => {
            if (this.isSaving) event.preventDefault();
        });
        await this.loadTags();
    },

    async loadTags() {
        this.isLoading = true;
        try {
            this.tags = (await fetch2('/api/tags/list/count', 'GET')) ?? [];
        } catch (err) {
            error(err);
        } finally {
            this.isLoading = false;
        }
    },

    get hasTags() {
        return this.tags.length > 0;
    },

    get sortedTags() {
        return [...this.tags]
            .sort((a, b) => a.displayName.localeCompare(b.displayName));
    },

    get filteredTags() {
        return this.filterTagList(this.sortedTags);
    },

    groupByLetter(tagList) {
        const groups = {};
        tagList.forEach(tag => {
            const first = tag.displayName.charAt(0).toUpperCase();
            const letter = /[A-Z]/.test(first) ? first : '#';
            if (!groups[letter]) groups[letter] = [];
            groups[letter].push(tag);
        });
        return Object.keys(groups).sort().map(letter => ({
            letter,
            tags: groups[letter]
        }));
    },

    get groupedTags() {
        return this.groupByLetter(this.filteredTags);
    },

    filterTagList(tagList) {
        if (!this.tagFilter) return tagList;
        const filterLower = this.tagFilter.toLowerCase();
        return tagList.filter(t =>
            t.displayName.toLowerCase().includes(filterLower)
        );
    },

    initCreateTag(trigger) {
        this.editTag(null, trigger);
    },

    editTag(tag, trigger) {
        this.editTrigger = trigger;
        this.selectedTag = tag;
        this.tagName = tag?.displayName ?? '';
        this.saveError = '';
        this.tagPosts = null;
        this.postIdsToUnlink = [];
        this.postsError = '';
        this.isLoadingPosts = Boolean(tag);
        const request = ++this.postListRequest;
        this.editCanvas.show(trigger);
        if (tag) this.loadTagPosts(tag, request);
    },

    async loadTagPosts(tag, request) {
        try {
            const posts = await fetch2(`/api/tags/${tag.id}/posts`, 'GET');
            if (request !== this.postListRequest) return;
            this.tagPosts = posts;
            tag.postCount = posts.length;
        } catch {
            if (request === this.postListRequest) this.postsError = getLocalizedString('loadPostsError');
        } finally {
            if (request === this.postListRequest) this.isLoadingPosts = false;
        }
    },

    unlinkPostLabel(title) {
        return getLocalizedString('unlinkPostLabel').replace('{post}', () => title);
    },

    stageUnlink(post, button) {
        if (this.isSaving) return;
        if (document.activeElement === button) {
            const row = button.closest('li');
            const nextRow = row.nextElementSibling ?? row.previousElementSibling;
            (nextRow?.querySelector('button') ?? this.$refs.tagPostsHeading).focus();
        }
        this.postIdsToUnlink.push(post.id);
        this.tagPosts = this.tagPosts.filter(item => item.id !== post.id);
    },

    async confirmDelete() {
        const tag = this.selectedTag;
        const canvas = this.$refs.editTagCanvas;
        if (!tag || this.isSaving || !canvas.classList.contains('show') || canvas.classList.contains('hiding')) return;

        const modal = document.getElementById('adminSharedModal');
        await new Promise(resolve => {
            canvas.addEventListener('hidden.bs.offcanvas', resolve, { once: true });
            this.editCanvas.hide();
        });

        let shown = false;
        let confirmed = false;
        const shouldDelete = await new Promise(resolve => {
            modal.addEventListener('shown.bs.modal', () => {
                shown = true;
                modal.querySelector('.modal-footer [data-bs-dismiss="modal"]').focus();
            }, { once: true });
            modal.addEventListener('hidden.bs.modal', () => resolve(confirmed), { once: true });

            showConfirmModal({
                title: getLocalizedString('confirmDeleteTitle'),
                body: escapeHtml(getLocalizedString('confirmDelete').replace('{tag}', () => tag.displayName)),
                confirmText: getLocalizedString('delete'),
                onConfirm: () => {
                    if (!shown) return;
                    confirmed = true;
                    hideConfirmModal();
                }
            });
        });

        if (shouldDelete && await this.saveTag(`/api/tags/${tag.id}`, 'DELETE', 'tagDeleted')) {
            this.$refs.tagFilter.focus();
            return;
        }

        canvas.addEventListener('shown.bs.offcanvas', () => this.$refs.deleteTagButton.focus(), { once: true });
        this.editCanvas.show(this.editTrigger);
    },

    async handleSubmit() {
        const tagName = this.tagName.trim();
        if (this.isSaving || !tagName) return;

        const tag = this.selectedTag;
        if (tag && this.postIdsToUnlink.length) {
            const edit = {
                name: tagName === tag.displayName ? null : tagName,
                postIdsToUnlink: this.postIdsToUnlink
            };
            if (await this.saveTag(`/api/tags/${tag.id}`, 'PATCH', 'tagUpdated', edit)) this.editCanvas.hide();
            return;
        }

        if (tagName === tag?.displayName) {
            this.editCanvas.hide();
            return;
        }

        const saved = await this.saveTag(tag ? `/api/tags/${tag.id}` : '/api/tags',
            tag ? 'PUT' : 'POST', tag ? 'tagUpdated' : 'tagAdded', tagName);
        if (saved) this.editCanvas.hide();
    },

    async saveTag(uri, method, messageKey, payload) {
        this.isSaving = true;
        this.saveError = '';
        try {
            await fetch2(uri, method, payload);
            await this.loadTags();
            success(getLocalizedString(messageKey));
            return true;
        } catch (err) {
            this.saveError = err.message ?? String(err);
            return false;
        } finally {
            this.isSaving = false;
        }
    }
}));
