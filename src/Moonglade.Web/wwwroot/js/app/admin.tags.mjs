import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { success, error } from './toastService.mjs';
import { getLocalizedString } from './utils.module.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';

Alpine.data('tagManager', () => ({
    tags: [],
    isLoading: true,
    isSaving: false,
    isConfirmingDelete: false,
    saveError: '',
    tagFilter: '',
    editCanvas: null,
    selectedTag: null,
    tagName: '',

    async init() {
        this.editCanvas = createOffcanvas(this.$refs.editTagCanvas);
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
        this.selectedTag = tag;
        this.tagName = tag?.displayName ?? '';
        this.isConfirmingDelete = false;
        this.saveError = '';
        this.editCanvas.show(trigger);
    },

    get deleteMessage() {
        return getLocalizedString('confirmDelete').replace('{tag}', () => this.selectedTag?.displayName ?? '');
    },

    confirmDelete() {
        this.isConfirmingDelete = true;
        this.saveError = '';
        this.$nextTick(() => this.$refs.cancelDeleteButton.focus());
    },

    cancelDelete() {
        this.isConfirmingDelete = false;
        this.saveError = '';
        this.$nextTick(() => this.$refs.deleteTagButton.focus());
    },

    async handleSubmit() {
        const tagName = this.tagName.trim();
        if (this.isSaving || !tagName) return;

        const tag = this.selectedTag;
        if (tagName === tag?.displayName) {
            this.editCanvas.hide();
            return;
        }

        await this.saveTag(tag ? `/api/tags/${tag.id}` : '/api/tags',
            tag ? 'PUT' : 'POST', tag ? 'tagUpdated' : 'tagAdded', tagName);
    },

    async deleteTag() {
        if (this.isSaving || !this.selectedTag || !this.isConfirmingDelete) return;

        await this.saveTag(`/api/tags/${this.selectedTag.id}`, 'DELETE', 'tagDeleted');
    },

    async saveTag(uri, method, messageKey, tagName) {
        this.isSaving = true;
        this.saveError = '';
        try {
            await fetch2(uri, method, tagName);
            await this.loadTags();
            this.editCanvas.hide();
            success(getLocalizedString(messageKey));
        } catch (err) {
            this.saveError = err.message ?? String(err);
        } finally {
            this.isSaving = false;
        }
    }
}));
