import { codeSampleLanguages } from './admin.editor.module.mjs';
import { toUtcDatePath } from './utils.module.mjs';

export async function searchPublishedLinks(query, signal) {
    const response = await fetch('/api/post/quick-open?publishedOnly=true&search=' + encodeURIComponent(query), { signal });
    if (!response.ok) throw new Error('Post search failed.');
    const posts = await response.json();
    return posts.flatMap(post => {
        const path = toUtcDatePath(post.pubDateUtc);
        return path && post.slug ? [{ text: post.title, url: `/post/${path}/${post.slug}` }] : [];
    });
}

const richHtmlEditorModulePath = '/_content/Moonglade.Editor.StaticAssets/moonglade-editor/moonglade-editor.rich-html.js?v=1.2.0';
const codeEditorModulePath = '/_content/Moonglade.Editor.StaticAssets/moonglade-editor/moonglade-editor.code.js?v=1.2.0';
const imageExtensions = ['.png', '.jpg', '.jpeg', '.gif', '.webp', '.svg'];
const csrfFieldName = 'CSRF-TOKEN-MOONGLADE-FORM';

function getCsrfToken() {
    return document.querySelector(`input[name="${csrfFieldName}"]`)?.value ?? '';
}

function sendImage(formData, progress) {
    return new Promise((resolve, reject) => {
        const request = new XMLHttpRequest();
        request.open('POST', '/image');
        request.responseType = 'json';
        request.setRequestHeader('Accept', 'application/json');
        request.setRequestHeader('XSRF-TOKEN', getCsrfToken());
        request.upload.onprogress = event => {
            if (event.lengthComputable) progress?.(100 * event.loaded / event.total);
        };
        const fail = () => reject(new Error(request.response?.detail || `Image upload failed with status ${request.status}.`));
        request.onerror = request.onabort = request.ontimeout = fail;
        request.onload = () => request.status >= 200 && request.status < 300 ? resolve(request.response) : fail();
        request.send(formData);
    });
}

async function uploadPostImage(file, progress) {
    const formData = new FormData();
    formData.append('file', file);

    const result = await sendImage(formData, progress);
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

        async uploadEditorImage(file, progress) {
            this.pendingUploads++;
            try {
                return await uploadPostImage(file, progress);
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
                    allowedImageExtensions: imageExtensions,
                    codesample_languages: codeSampleLanguages
                })
                : module.createMoongladeCodeEditor({
                    ...options,
                    language: 'markdown',
                    element: document.getElementById('markdown-content-editor'),
                    lineWrapping: true,
                    tabSize: 2,
                    markdownTools: {
                        labels: JSON.parse(document.getElementById('localizedStrings').dataset.markdownLabels),
                        languages: codeSampleLanguages.filter(language => language.value !== 'plaintext'),
                        searchLinks: searchPublishedLinks
                    },
                    markdownImageUpload: {
                        allowedImageExtensions: imageExtensions,
                        upload: async (file, progress) => ({ url: (await this.uploadEditorImage(file, progress)).src }),
                        getAltText: file => file.name,
                        onError: () => { /* The toolbar presents failed files with a retry action. */ }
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

        editorHeadings() {
            return activeEditor.getHeadings();
        },

        readingPosition(caret) {
            return activeEditor.getReadingPosition(caret);
        },

        jumpEditor(position) {
            return activeEditor.goToHeading(position);
        },

        applyWrapping() {
            activeEditor?.setLineWrapping?.(this.writing.wrap);
        },

        focusEditor() {
            activeEditor?.focus();
        },

        syncEditorContent() {
            if (readSource) this.formData.editorContent = readSource();
        }
    };
}
