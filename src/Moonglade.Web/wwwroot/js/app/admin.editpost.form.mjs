import { getLocalizedString } from './utils.module.mjs';

export function createFormMixin() {
    return {
        isFormDirty: false,

        hasUnsavedChanges() {
            return !!this.tagInput.text.trim() || !!this.categoryInput.text.trim()
                || this.createPostSnapshot() !== this.lastSavedSnapshot;
        },

        handleSubmit(event) {
            if (this.isLoading || this.conflict) return;
            if (this.isSaving && !this.isDraftPost()) return;
            const action = event?.submitter?.id === 'btn-preview' ? 'preview' : 'save';
            if (this.isDraftPost()) return this.savePost(action);
            this.confirmUpdate(action);
        },

        setupKeyboardShortcuts() {
            window.addEventListener('keydown', (event) => {
                if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 's') {
                    event.preventDefault();
                    if (event.repeat || event.isComposing || document.querySelector('.modal.show')) return;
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
