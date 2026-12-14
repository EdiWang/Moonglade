import { getLocalizedString } from './utils.module.mjs';

export function createFormMixin() {
    return {
        isFormDirty: false,

        hasUnsavedChanges() {
            return !!this.tagInput.text.trim() || !!this.categoryInput.text.trim()
                || this.createPostSnapshot() !== this.lastSavedSnapshot;
        },

        setupKeyboardShortcuts() {
            window.addEventListener('keydown', (event) => {
                if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 's') {
                    event.preventDefault();
                    this.submitAction = 'save';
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
                if (this.hasUnsavedChanges()) {
                    event.preventDefault();
                    const message = getLocalizedString('unsavedChanges');
                    event.returnValue = message;
                    return message;
                }
            });
        }
    };
}
