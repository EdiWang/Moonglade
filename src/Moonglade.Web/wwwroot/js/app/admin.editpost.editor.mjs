import { codeSampleLanguages } from './admin.editor.module.mjs';

const richHtmlEditorModulePath = '/_content/Moonglade.Editor.StaticAssets/moonglade-editor/moonglade-editor.rich-html.js';
const codeEditorModulePath = '/_content/Moonglade.Editor.StaticAssets/moonglade-editor/moonglade-editor.code.js';
const htmlEditorImageExtensions = ['.png', '.jpg', '.jpeg', '.gif', '.webp', '.svg'];
const csrfFieldName = 'CSRF-TOKEN-MOONGLADE-FORM';

function getCsrfToken() {
    return document.querySelector(`input[name="${csrfFieldName}"]`)?.value ?? '';
}

async function uploadPostImage(file) {
    const formData = new FormData();
    formData.append('file', file);

    const response = await fetch('/image', {
        method: 'POST',
        credentials: 'include',
        headers: {
            'Accept': 'application/json',
            'XSRF-TOKEN': getCsrfToken()
        },
        body: formData
    });

    if (!response.ok) {
        const message = await response.text();
        throw new Error(message || `Image upload failed with status ${response.status}.`);
    }

    const result = await response.json();
    const url = result?.location || result?.filename;

    if (!url) {
        throw new Error('Image upload response did not include an image URL.');
    }

    return {
        src: url,
        alt: result?.filename || file.name,
        title: result?.title
    };
}

// Editors can normalize line endings or HTML on load. Keep the original source
// for metadata-only saves and when undo returns to the initial document.
export function sourceForEditorValue(source, initialValue, value) {
    return value === initialValue ? source : value;
}

export function createEditorMixin() {
    let activeEditor;
    let readSource;

    return {
        editorReady: false,
        switchingFormat: false,
        pendingUploads: 0,
        composingBody: false,

        formatLocked() {
            return !!this.postId || !!this.formData.editorContent;
        },

        canSwitchFormat() {
            return this.editorReady && !this.formatLocked() && !this.isSaving &&
                !this.pendingUploads && !this.composingBody;
        },

        async uploadEditorImage(file) {
            this.pendingUploads++;
            try {
                return await uploadPostImage(file);
            } finally {
                this.pendingUploads--;
            }
        },

        async initEditor(type = this.formData.contentType) {
            const html = type === 'html';
            if (!html && type !== 'markdown') throw new Error('Unsupported post format.');
            const module = await import(html ? richHtmlEditorModulePath : codeEditorModulePath);

            // Input and uploads can arrive while the other module is loading.
            if (activeEditor) {
                this.syncEditorContent();
                if (!this.canSwitchFormat()) return;
            }

            const source = this.formData.editorContent;
            const options = {
                content: source,
                height: '100%',
                onChange: value => {
                    if (activeEditor === editor) this.formData.editorContent = sourceForEditorValue(source, initialValue, value);
                }
            };
            const editor = html
                ? module.createMoongladeEditor({
                    ...options,
                    mode: 'rich-html',
                    element: document.getElementById('html-content-editor'),
                    spellcheck: true,
                    uploadImage: file => this.uploadEditorImage(file),
                    allowedImageExtensions: htmlEditorImageExtensions,
                    codesample_languages: codeSampleLanguages
                })
                : module.createMoongladeCodeEditor({
                    ...options,
                    language: 'markdown',
                    element: document.getElementById('markdown-content-editor'),
                    lineWrapping: true,
                    tabSize: 2,
                    markdownImageUpload: {
                        upload: async file => ({ url: (await this.uploadEditorImage(file)).src })
                    }
                });
            const read = () => html ? editor.getHTML() : editor.getValue();
            const initialValue = read();
            const previous = activeEditor;
            activeEditor = editor;
            readSource = () => sourceForEditorValue(source, initialValue, read());
            previous?.destroy();
            this.formData.contentType = type;
            this.editorReady = true;
        },

        async switchEditor() {
            this.syncEditorContent();
            if (this.switchingFormat || !this.canSwitchFormat()) return;
            this.switchingFormat = true;
            try {
                const target = this.formData.contentType === 'html' ? 'markdown' : 'html';
                await this.initEditor(target);
                await this.$nextTick();
                activeEditor.focus();
            } catch {
                this.reportEditorError();
            } finally {
                this.switchingFormat = false;
            }
        },

        focusEditor() {
            activeEditor?.focus();
        },

        syncEditorContent() {
            if (readSource) this.formData.editorContent = readSource();
        }
    };
}
