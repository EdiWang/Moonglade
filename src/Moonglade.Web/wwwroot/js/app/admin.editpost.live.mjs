import { articleContent } from './post.preview-content.mjs';
import { renderCodeHighlighter, renderLaTeX } from './post.highlight.mjs';
import { renderMermaid } from './post.mermaid.mjs';
import { resizeImages } from './post.imageutils.mjs';

const key = 'moonglade.postEditor.view';
const modes = ['edit', 'split', 'preview'];
const clamp = ratio => Math.max(30, Math.min(70, Math.round(ratio)));

export function previewQueue(render, display, failed) {
    let timer, active, revision = 0;

    function cancel() {
        revision++;
        clearTimeout(timer);
        active?.abort();
        active = undefined;
    }

    return {
        cancel,
        schedule(source, format, immediate = false) {
            cancel();
            const current = revision;
            if (!source.trim()) return display('', source, format);
            timer = setTimeout(async () => {
                active = new AbortController();
                try {
                    const html = await render(source, format, active.signal);
                    if (current === revision) display(html, source, format);
                } catch {
                    if (current === revision) failed();
                } finally {
                    if (current === revision) active = undefined;
                }
            }, immediate ? 0 : 400);
        }
    };
}

async function requestPreview(url, source, format, signal) {
    const data = new FormData();
    data.set('editorContent', source);
    data.set('contentType', format);
    const token = document.querySelector('#post-preview-form input[name="CSRF-TOKEN-MOONGLADE-FORM"]');
    const response = await fetch(url, {
        method: 'POST', body: data, signal, redirect: 'error',
        headers: { 'XSRF-TOKEN': token.value, 'Accept': 'application/json' }
    });
    if (!response.ok) throw new Error('Preview unavailable');
    const html = await response.json();
    if (typeof html !== 'string') throw new Error('Invalid preview');
    return html;
}

export function scrollRatio(element) {
    const range = element.scrollHeight - element.clientHeight;
    return range > 0 ? Math.max(0, Math.min(1, element.scrollTop / range)) : 0;
}

export function createLivePreview() {
    let queue, frame, writer, reader, observer, drag, restorePanel, lastRatio = 0;
    let displayedSource, displayedFormat, resumeWriting;
    const moved = new WeakMap();
    const setScroll = (element, fraction) => {
        if (!element) return;
        element.scrollTop = fraction * Math.max(0, element.scrollHeight - element.clientHeight);
        moved.set(element, element.scrollTop);
    };

    return {
        viewMode: 'edit',
        splitPercent: 50,
        linked: true,
        previewBusy: false,
        previewError: false,

        rememberView() {
            try {
                localStorage.setItem(key, JSON.stringify({ mode: this.viewMode, percent: this.splitPercent, linked: this.linked }));
            } catch { /* Preferences are optional. */ }
        },

        setupLivePreview() {
            const pane = this.$refs.livePane;
            frame = this.$refs.liveFrame;
            queue = previewQueue(
                (source, format, signal) => requestPreview(pane.dataset.url, source, format, signal),
                (html, source, format) => this.displayPreview(html, source, format),
                () => { this.previewBusy = false; this.previewError = true; });
            const refresh = () => this.refreshPreview();
            for (const field of ['formData.editorContent', 'formData.contentType', 'composingBody']) this.$watch(field, refresh);
            this.$refs.sourcePane.addEventListener('scroll', event => {
                if (event.target === this.sourceScroll()) this.syncScroll(event.target, reader);
            }, true);
            frame.addEventListener('load', () => {
                const doc = frame.contentDocument;
                if (this.viewMode === 'edit' || !doc.querySelector('.post-content')) return;
                reader = doc.scrollingElement;
                doc.addEventListener('pointerdown', () => {
                    if (this.propertiesOpen && (!this.propertiesPinned || this.viewMode === 'split')) this.closeProperties(false);
                });
                doc.addEventListener('scroll', () => this.syncScroll(reader, this.sourceScroll()));
                observer = new ResizeObserver(() => {
                    if (this.viewMode === 'split' && this.linked) setScroll(reader, scrollRatio(this.sourceScroll()));
                });
                observer.observe(doc.body);
                this.refreshPreview(true);
            });
            try {
                const saved = JSON.parse(localStorage.getItem(key));
                if (Number.isFinite(saved?.percent)) this.splitPercent = clamp(saved.percent);
                if (typeof saved?.linked === 'boolean') this.linked = saved.linked;
                if (modes.includes(saved?.mode)) this.setView(saved.mode);
            } catch { /* Use the initial view. */ }
        },

        sourceScroll() {
            const selector = this.formData.contentType === 'html' ? '.mg-editor-body' : '.cm-scroller';
            return this.$refs.sourcePane.querySelector(selector) || this.$refs.sourcePane;
        },

        syncScroll(from, to) {
            if (!to || this.viewMode !== 'split' || !this.linked) return;
            if (Math.abs(from.scrollTop - moved.get(from)) < 1) return;
            moved.delete(from);
            setScroll(to, scrollRatio(from));
        },

        toggleLinked() {
            this.linked = !this.linked;
            if (this.linked) setScroll(reader, scrollRatio(this.sourceScroll()));
            this.rememberView();
        },

        setView(mode, temporary = false) {
            if (this.viewMode === mode) return;
            this.syncEditorContent();
            if (mode === 'preview') resumeWriting = this.$refs.sourcePane.contains(document.activeElement);
            if (this.viewMode !== 'preview') writer = scrollRatio(this.sourceScroll());
            if (reader && this.viewMode !== 'edit') lastRatio = scrollRatio(reader);
            if (!temporary && mode === 'split') {
                restorePanel = this.propertiesOpen && this.propertiesPinned;
                this.propertiesOpen = false;
            } else if (!temporary && this.viewMode === 'split') {
                this.propertiesOpen = restorePanel || this.propertiesOpen;
            }
            this.viewMode = mode;
            if (!temporary) this.rememberView();
            if (mode === 'edit') {
                queue.cancel();
                observer?.disconnect();
                observer = reader = displayedSource = displayedFormat = undefined;
                frame.removeAttribute('srcdoc');
                this.previewBusy = false;
            }
            this.$nextTick(() => {
                if (mode !== this.viewMode) return;
                if (mode !== 'preview') {
                    if (resumeWriting) this.focusEditor();
                    resumeWriting = false;
                    setScroll(this.sourceScroll(), writer ?? 0);
                }
                if (mode === 'edit') return;
                if (!frame.hasAttribute('srcdoc')) {
                    frame.srcdoc = '<!doctype html>' + this.$refs.liveDocument.innerHTML;
                } else {
                    setScroll(reader, mode === 'split' && this.linked ? writer : lastRatio);
                    this.refreshPreview(true);
                }
            });
        },

        refreshPreview(immediate = false) {
            if (!reader || this.viewMode === 'edit') return;
            this.previewError = false;
            this.previewBusy = true;
            if (this.composingBody) return queue.cancel();
            const { editorContent, contentType } = this.formData;
            if (editorContent === displayedSource && contentType === displayedFormat) {
                this.previewBusy = false;
                return queue.cancel();
            }
            queue.schedule(editorContent, contentType, immediate);
        },

        displayPreview(html, source, format) {
            const doc = frame.contentDocument;
            const ratio = this.viewMode === 'split' && this.linked
                ? scrollRatio(this.sourceScroll())
                : displayedSource === undefined ? lastRatio : scrollRatio(reader);
            const article = doc.querySelector('.post-content');
            doc.documentElement.dataset.bsTheme = document.documentElement.dataset.bsTheme || 'light';
            article.replaceChildren(articleContent(html));
            if (this.viewMode === 'preview') this.refreshOutline();
            resizeImages('img', article);
            renderCodeHighlighter(article);
            renderLaTeX('pre.language-latex code', article);
            renderMermaid(article).catch(err => console.error(err));
            setScroll(reader, ratio);
            displayedSource = source;
            displayedFormat = format;
            this.previewBusy = false;
        },

        startResize(event) {
            if (event.button !== 0) return;
            const handle = event.currentTarget;
            drag = handle.parentElement.getBoundingClientRect();
            handle.setPointerCapture(event.pointerId);
        },

        resizeSplit(event) {
            if (!drag || !event.currentTarget.hasPointerCapture(event.pointerId)) return;
            this.splitPercent = clamp(100 * (event.clientX - drag.left) / drag.width);
        },

        endResize() {
            drag = null;
            this.rememberView();
        },

        adjustSplit(percent) {
            this.splitPercent = clamp(percent);
            this.rememberView();
        },

        destroy() {
            queue?.cancel();
            observer?.disconnect();
        }
    };
}
