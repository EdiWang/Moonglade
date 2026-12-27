const preferenceKey = 'moonglade.postEditor.writing';
const selectors = 'h1,h2,h3,h4,h5,h6';
export const defaults = { width: 0, size: 15, spacing: 1.55, numbers: true, wrap: true, outline: false };

export function preferences(saved) {
    const values = { ...defaults };
    for (const [key, choices] of Object.entries({
        width: [0, 760, 960, 1160], size: [13, 15, 17, 19, 21], spacing: [1.35, 1.55, 1.8, 2]
    })) {
        if (choices.includes(saved?.[key])) values[key] = saved[key];
    }
    for (const key of ['numbers', 'wrap', 'outline']) {
        if (typeof saved?.[key] === 'boolean') values[key] = saved[key];
    }
    return values;
}

export function outlineRows(headings, collapsed) {
    const stack = [];
    const rows = [];
    let previous = 1; // The post title supplies the first level.
    for (const [index, heading] of headings.entries()) {
        while (stack.length && stack.at(-1).level >= heading.level) stack.pop();
        const parent = stack.at(-1);
        const row = {
            ...heading, index, depth: stack.length,
            skipped: heading.level > previous + 1,
            branch: headings[index + 1]?.level > heading.level,
            hiddenBy: parent?.hiddenBy ?? (parent?.closed ? parent.index : null),
            closed: collapsed.includes(index)
        };
        previous = row.level;
        stack.push(row);
        rows.push(row);
    }
    return rows;
}

export function currentHeading(rows, position) {
    const row = rows.findLast(item => item.position <= position);
    return row?.hiddenBy ?? row?.index ?? -1;
}

export function createWritingMixin() {
    let previous, frame, refreshTimer, scrollFrame, jumped;
    let previewNodes = [];
    return {
        writing: { ...defaults },
        splitOutline: false,
        focusMode: false,
        headings: [],
        collapsed: [],
        rows: [],
        activeHeading: -1,

        outlineVisible() {
            return !this.focusMode && (this.viewMode === 'split' ? this.splitOutline : this.writing.outline);
        },

        setupWriting() {
            try { this.writing = preferences(JSON.parse(localStorage.getItem(preferenceKey))); } catch { /* Use defaults. */ }
            this.applyWrapping();
            this.$watch('writing', () => {
                try { localStorage.setItem(preferenceKey, JSON.stringify(this.writing)); } catch { /* Session only. */ }
            });
            this.$watch('writing.wrap', () => this.applyWrapping());
            this.$watch('formData.contentType', () => {
                this.applyWrapping();
                this.collapsed = [];
                this.refreshOutline();
            });
            this.$watch('formData.editorContent', () => {
                clearTimeout(refreshTimer);
                if (this.outlineVisible()) refreshTimer = setTimeout(() => this.refreshOutline(), 150);
            });
            this.$watch('viewMode', () => {
                this.splitOutline = false;
                jumped = undefined;
                this.$nextTick(() => this.refreshOutline());
            });
            const pane = this.$refs.sourcePane;
            pane.addEventListener('scroll', event => {
                if (event.target === this.sourceScroll()) this.trackSection();
            }, true);
            for (const name of ['keyup', 'pointerup', 'input']) {
                pane.addEventListener(name, () => this.trackSection(true));
            }
            frame = this.$refs.liveFrame;
            frame.addEventListener('load', () => {
                frame.contentDocument.addEventListener('scroll', () => {
                    if (this.viewMode === 'preview') this.trackSection();
                });
                frame.contentDocument.addEventListener('pointerdown', () => { this.splitOutline = false; });
            });
            this.refreshOutline();
        },

        resetWriting() {
            this.writing = { ...defaults, outline: this.writing.outline };
        },

        toggleOutline() {
            if (this.viewMode === 'split') this.splitOutline = !this.splitOutline;
            else this.writing.outline = !this.writing.outline;
            this.$nextTick(() => this.refreshOutline());
        },

        refreshOutline() {
            if (this.viewMode !== 'preview') previewNodes = [];
            if (!this.outlineVisible()) return;
            if (this.viewMode === 'preview') {
                previewNodes = Array.from(frame.contentDocument.querySelectorAll('.post-content :is(' + selectors + ')'))
                    .filter(node => !node.closest('pre,code,.mermaid'));
                this.headings = previewNodes.map((node, position) => ({
                    level: Number(node.tagName[1]), text: node.textContent.trim(), position
                }));
            } else {
                this.headings = this.editorHeadings();
            }
            this.rows = outlineRows(this.headings, this.collapsed);
            this.trackSection(this.$refs.sourcePane.contains(document.activeElement));
        },

        toggleBranch(index) {
            this.collapsed = this.collapsed.includes(index)
                ? this.collapsed.filter(item => item !== index) : [...this.collapsed, index];
            this.rows = outlineRows(this.headings, this.collapsed);
            this.trackSection();
        },

        trackSection(caret = false) {
            if (!this.outlineVisible()) return;
            cancelAnimationFrame(scrollFrame);
            scrollFrame = requestAnimationFrame(() => {
                if (!this.outlineVisible()) return;
                const preview = this.viewMode === 'preview';
                const pane = preview ? frame.contentDocument.scrollingElement : this.sourceScroll();
                const bottom = pane.scrollTop > 0 && pane.scrollHeight - pane.clientHeight - pane.scrollTop < 2;
                let position;
                if (caret && !preview) {
                    jumped = undefined;
                    position = this.readingPosition(true);
                } else if (bottom) {
                    // A heading near the end cannot scroll all the way to the top.
                    position = jumped ?? Infinity;
                } else {
                    jumped = undefined;
                    position = preview
                        ? previewNodes.findLastIndex(node => node.getBoundingClientRect().top <= 36)
                        : this.readingPosition(false);
                }
                const index = currentHeading(this.rows, position);
                if (this.activeHeading === index) return;
                this.activeHeading = index;
                this.$nextTick(() => {
                    const current = this.$refs.outline.querySelector('[aria-current="location"]');
                    current?.scrollIntoView({ block: 'nearest' });
                });
            });
        },

        jumpSection(item) {
            if (this.viewMode === 'preview') {
                previewNodes[item.position]?.scrollIntoView({ block: 'start' });
            } else if (!this.jumpEditor(item.position)) {
                this.refreshOutline();
                return;
            }
            jumped = item.position;
            this.activeHeading = item.index;
            this.splitOutline = false;
        },

        toggleFocus() {
            if (!this.focusMode) {
                previous = { mode: this.viewMode, properties: this.propertiesOpen, splitOutline: this.splitOutline };
                this.focusMode = true;
                this.propertiesOpen = false;
                this.setView('edit', true);
                this.$nextTick(() => this.focusEditor());
            } else {
                this.focusMode = false;
                this.propertiesOpen = previous.properties;
                this.setView(previous.mode, true);
                this.$nextTick(() => {
                    this.splitOutline = previous.splitOutline;
                    this.refreshOutline();
                    if (previous.mode !== 'preview') this.focusEditor();
                });
            }
        },

        exitFocus(event) {
            if (!this.focusMode || event.isComposing || event.defaultPrevented ||
                document.querySelector('dialog[open], .modal.show, .dropdown-menu.show:not([hidden]), .cm-search, .cm-tooltip-autocomplete')) return;
            // Handle Escape before the rich editor's base keymap selects a parent node.
            event.preventDefault();
            event.stopPropagation();
            this.toggleFocus();
        }
    };
}
