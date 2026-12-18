import { getLocalizedString } from './utils.module.mjs';

export function createFormMixin() {
    return {
        isFormDirty: false,

        hasUnsavedChanges() {
            return !!this.tagInput.text.trim() || !!this.categoryInput.text.trim()
                || this.createPostSnapshot() !== this.lastSavedSnapshot;
        },

        fillPreview(fields) {
            // Take a snapshot without committing pending tags or changing the save baseline.
            this.syncEditorContent();
            const post = this.formData;
            for (const key of ['title', 'author', 'languageCode', 'editorContent', 'contentType',
                'featured', 'isOutdated', 'containsAiAssistedContent']) {
                fields.set(key, post[key]);
            }
            for (const item of this.categoryInput.selected) fields.append('categories', item.displayName);
            for (const tag of this.tagInput.values) fields.append('tags', tag);
        },

        handleSubmit() {
            if (this.isLoading || this.conflict) return;
            if (this.isDraftPost()) return this.savePost('save');
            if (!this.isSaving) this.confirmUpdate();
        },

        setupKeyboardShortcuts() {
            window.addEventListener('keydown', (event) => {
                if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 's') {
                    event.preventDefault();
                    if (event.repeat || event.isComposing || document.querySelector('.modal.show, #publish-panel[open]')) return;
                    this.handleSubmit();
                }
            });
        },

        setupDirtyFormWarning() {
            const form = document.getElementById('post-edit-form');
            if (!form) return;

            form.addEventListener('input', () => {
                this.isFormDirty = true;
            });

            window.addEventListener('beforeunload', (event) => {
                this.syncEditorContent();
                if (!this.leaving && this.hasUnsavedChanges()) {
                    event.preventDefault();
                    const message = getLocalizedString('unsavedChanges');
                    event.returnValue = message;
                    return message;
                }
            });
        }
    };
}
