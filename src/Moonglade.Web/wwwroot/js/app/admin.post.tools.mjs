import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { createOffcanvas } from './admin.offcanvas.mjs';
import { escapeHtml, showConfirmModal, hideConfirmModal } from './adminModal.mjs';
import { createQuickOpen } from './admin.post.quick-open.mjs';

const scroller = () => document.querySelector('.admin-main-body');
const sameSet = (a, b) => a.length === b.length && a.every(item => b.includes(item));

export function createPostTools() {
    let editor, tagInput, viewsKey;
    let previewVersion = 0, editVersion = 0;

    return {
        previewPost: null,
        previewHtml: '',
        previewError: false,
        previewWidth: 48,
        ...createQuickOpen(),
        editPost: null,
        editDraft: null,
        editCategories: [],
        editLoading: false,
        savedViews: [],
        viewName: '',

        initTools() {
            const account = getLocalizedString('account');
            if (account) {
                viewsKey = 'admin.posts.views.' + account;
                try {
                    const views = JSON.parse(localStorage.getItem(viewsKey) || '[]');
                    if (Array.isArray(views)) {
                        this.savedViews = views.filter(v => typeof v?.name === 'string' && typeof v.query === 'string');
                    }
                } catch {
                    error(getLocalizedString('viewsError'));
                }
            }
            this.initFinder();
            this.$refs.quickEditor.addEventListener('hidden.bs.offcanvas', () => {
                editVersion++;
                tagInput?.destroy();
                tagInput = null;
                this.editDraft = null;
            });
        },

        destroyTools() {
            this.destroyFinder();
            previewVersion++;
            editVersion++;
            tagInput?.destroy();
            editor?.dispose();
        },

        saveViews(views) {
            try {
                if (!viewsKey) throw new Error();
                localStorage.setItem(viewsKey, JSON.stringify(views));
                this.savedViews = views;
                return true;
            } catch {
                error(getLocalizedString('viewsError'));
                return false;
            }
        },

        saveView() {
            const name = this.viewName.trim();
            if (!name || this.savedViews.some(v => v.name === name)) return;
            this.search();
            const query = new URLSearchParams(this.buildQuery());
            query.delete('pageIndex');
            query.delete('pageSize');
            if (this.saveViews([...this.savedViews, { name, query: query.toString() }])) {
                this.viewName = '';
                success(getLocalizedString('saved'));
            }
        },

        applyView(view) {
            const params = new URLSearchParams(view.query);
            this.readFilters(params);
            bootstrap.Dropdown.getOrCreateInstance(this.$refs.viewsButton).hide();
            this.refreshList();
        },

        deleteView(view) {
            showConfirmModal({
                title: getLocalizedString('deleteView'),
                body: escapeHtml(view.name),
                confirmText: getLocalizedString('delete'),
                onConfirm: () => {
                    this.saveViews(this.savedViews.filter(v => v.name !== view.name));
                    hideConfirmModal();
                }
            });
        },

        closePreview() {
            previewVersion++;
            this.previewPost = null;
            this.previewHtml = '';
        },

        async preview(post) {
            if (!post) return;
            const version = ++previewVersion;
            this.previewPost = post;
            this.previewHtml = '';
            this.previewError = false;
            this.$nextTick(() => {
                if (version !== previewVersion) return;
                const row = document.getElementById('post-' + post.id);
                row?.scrollIntoView({ block: 'nearest' });
                if (document.activeElement.matches('.post-title')) row?.querySelector('.post-title')?.focus({ preventScroll: true });
            });
            try {
                const response = await fetch2('/api/post/' + post.id + '/preview', 'POST', null, { rawResponse: true });
                const html = await response.text();
                await this.$nextTick();
                if (version === previewVersion) this.previewHtml = html;
            } catch (err) {
                if (version !== previewVersion) return;
                this.previewError = true;
                error(err);
            }
        },

        movePreview(offset) {
            const index = this.posts.findIndex(p => p.id === this.previewPost?.id);
            if (index >= 0) this.preview(this.posts[index + offset]);
        },

        startResize(event) {
            const handle = event.currentTarget;
            const rect = handle.parentElement.getBoundingClientRect();
            handle.setPointerCapture(event.pointerId);
            handle.onpointermove = move => {
                this.previewWidth = Math.max(38, Math.min(60, Math.round(100 * (rect.right - move.clientX) / rect.width)));
            };
            handle.onlostpointercapture = () => handle.onpointermove = null;
        },

        async openQuickEdit(post) {
            const version = ++editVersion;
            this.editPost = post;
            this.editLoading = true;
            this.editDraft = null;
            editor ??= createOffcanvas(this.$refs.quickEditor);
            editor.show();
            try {
                const [detail, categories, names] = await Promise.all([
                    fetch2('/api/post/' + post.id, 'GET'),
                    fetch2('/api/category/list', 'GET'),
                    fetch2('/api/tags/names', 'GET')
                ]);
                if (version !== editVersion) return;
                this.editCategories = categories.sort((a, b) => a.displayName.localeCompare(b.displayName));
                const tags = detail.tags.split(',').filter(Boolean);
                this.editPost = { ...post, ...detail, tags };
                this.editDraft = {
                    categoryIds: detail.selectedCatIds.map(String),
                    featured: detail.featured,
                    outdated: detail.isOutdated
                };
                // Tagify leaves its serialized selection on the original input after destroy().
                this.$refs.quickTags.value = '';
                tagInput = new Tagify(this.$refs.quickTags, {
                    whitelist: names, maxTags: Math.max(10, tags.length),
                    dropdown: { enabled: 0, maxItems: 30, classname: 'tags-dropdown', closeOnSelect: false }
                });
                tagInput.addTags(tags);
            } catch (err) {
                if (version === editVersion) {
                    editor.hide();
                    error(err);
                }
            } finally {
                if (version === editVersion) this.editLoading = false;
            }
        },

        async saveQuickEdit() {
            if (this.saving || !tagInput || !this.editDraft) return;
            const original = this.editPost;
            const draft = this.editDraft;
            const changes = {};
            const ids = draft.categoryIds.map(Number);
            const tags = tagInput.value.map(t => t.value);
            if (!sameSet(ids, original.selectedCatIds)) changes.categoryIds = ids;
            if (!sameSet(tags, original.tags)) changes.tags = tags;
            if (draft.featured !== original.featured) changes.featured = draft.featured;
            if (draft.outdated !== original.isOutdated) changes.outdated = draft.outdated;
            if (!Object.keys(changes).length) return editor.hide();
            this.saving = true;
            try {
                await fetch2('/api/post/' + original.id + '/metadata', 'PATCH', changes);
                editor.hide();
                success(getLocalizedString('saved'));
                await this.loadData(scroller().scrollTop);
            } catch (err) {
                error(err);
            } finally {
                this.saving = false;
            }
        }
    };
}
