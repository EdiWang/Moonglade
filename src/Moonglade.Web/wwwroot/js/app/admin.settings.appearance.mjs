import { Alpine } from './alpine-init.mjs';
import { escapeHtml, hideConfirmModal, showConfirmModal } from './adminModal.mjs';
import { fetch2 } from './httpService.mjs?v=1501';
import { initializeSettings } from './admin.settings.mjs?v=2';
import { success } from './toastService.mjs';
import { getLocalizedString } from './utils.module.mjs';
import { createMoongladeCodeEditor } from '/_content/Moonglade.Editor.StaticAssets/moonglade-editor/moonglade-editor.code.js';

const hexColor = /^#?[0-9a-f]{6}$/i;

function lighten(hex) {
    return '#' + hex.slice(1).match(/../g).map(pair => {
        const value = parseInt(pair, 16);
        return Math.round(value + (255 - value) * .2).toString(16).padStart(2, '0');
    }).join('');
}

Alpine.data('appearance', () => ({
    themes: [],
    active: null,
    choice: null,
    previous: null,
    creating: false,
    busy: false,
    article: false,
    name: '',
    hex: '',
    message: '',
    cssEnabled: false,
    css: '',
    t: getLocalizedString,

    init() {
        this.endpoint = this.$el.dataset.endpoint;
        this.themes = JSON.parse(this.$el.dataset.themes);
        this.active = this.themes.find(theme => theme.id === Number(this.$el.dataset.active)) ?? this.builtIn[0];
        this.choice = this.active;
        this.cssEnabled = document.getElementById('ViewModel_EnableCustomCss').checked;
        this.css = document.getElementById('ViewModel_CssCode').value;
        initializeSettings({
            createEditor(name, textarea) {
                if (name !== 'CssCode') return;

                const element = document.createElement('div');
                textarea.classList.add('d-none');
                textarea.before(element);
                const editor = createMoongladeCodeEditor({
                    language: 'css',
                    element,
                    textarea,
                    height: 'min(50vh, 24rem)',
                    lineWrapping: true,
                    tabSize: 2
                });
                const editable = element.querySelector('.cm-content');
                editable.setAttribute('aria-labelledby', textarea.getAttribute('aria-labelledby'));
                editable.setAttribute('aria-describedby', textarea.getAttribute('aria-describedby'));
                return editor;
            },
            onSaved: fields => {
                this.cssEnabled = fields.EnableCustomCss ?? this.cssEnabled;
                this.css = fields.CssCode ?? this.css;
            }
        });
    },

    get builtIn() { return this.themes.filter(theme => !theme.custom); },
    get custom() { return this.themes.filter(theme => theme.custom); },
    get dirty() { return this.creating || this.choice.id !== this.active.id; },
    get color() {
        return this.creating && hexColor.test(this.hex)
            ? '#' + this.hex.slice(-6).toUpperCase()
            : this.choice.color.toUpperCase();
    },
    get ratio() {
        const [r, g, b] = this.color.slice(1).match(/../g).map(pair => {
            const value = parseInt(pair, 16) / 255;
            return value <= .04045 ? value / 12.92 : ((value + .055) / 1.055) ** 2.4;
        });
        return 1.05 / (.2126 * r + .7152 * g + .0722 * b + .05);
    },

    refreshPreview() {
        const { color, creating, choice, article, cssEnabled, css } = this;
        const doc = this.$refs.frame?.contentDocument;
        const colors = doc?.getElementById('scheme-colors');
        if (!colors) return;
        doc.documentElement.dataset.bsTheme = document.documentElement.dataset.bsTheme;
        const light = creating ? lighten(color) : choice.light;
        colors.textContent = `:root { --accent-color1: ${color}; --accent-color2: ${light}; }`;
        // Assign raw CSS as text only inside the sandbox, after the theme rules.
        doc.getElementById('scheme-css').textContent = cssEnabled ? css : '';
        doc.getElementById('scheme-home').hidden = article;
        doc.getElementById('scheme-article').hidden = !article;
        doc.body.classList.toggle('body-home-index', !article);
        doc.body.classList.toggle('body-post-slug', article);
    },

    select(theme) {
        this.creating = false;
        this.choice = theme;
        this.message = '';
    },

    focusChoice() {
        this.$nextTick(() => this.$root.querySelector('.scheme-option[aria-pressed="true"]')?.focus({ preventScroll: true }));
    },

    startCreate() {
        this.name = '';
        this.hex = this.choice.color;
        this.message = '';
        this.creating = true;
        this.$nextTick(() => this.$refs.name.focus());
    },

    cancelCreate() {
        if (this.busy) return;
        this.select(this.choice);
        this.$nextTick(() => this.$refs.newColor.focus());
    },

    async create() {
        if (this.busy || !this.creating || this.custom.length >= 10 || !this.name.trim() || !hexColor.test(this.hex)) return;
        this.busy = true;
        this.message = '';
        const name = this.name.trim();
        const color = this.color;
        try {
            const id = await fetch2(this.endpoint, 'POST', { name, accentColor: color.toLowerCase() }, { includeStatus: true });
            const theme = { id, name, color, light: lighten(color), custom: true };
            this.themes.push(theme);
            this.select(theme);
            this.focusChoice();
        } catch (error) {
            this.message = error.status === 409 ? this.t('duplicate') : String(error.message ?? error);
        } finally {
            this.busy = false;
        }
    },

    async apply(theme) {
        if (this.busy || this.creating || !theme || theme.id === this.active.id) return;
        this.busy = true;
        this.message = '';
        try {
            await fetch2(document.getElementById('form-settings').action, 'PATCH', { ThemeId: theme.id });
            this.previous = theme.id === this.previous?.id && !this.dirty ? null : this.active;
            this.active = theme;
            this.select(theme);
            document.documentElement.style.setProperty('--accent-color1', theme.color);
            document.documentElement.style.setProperty('--accent-color2', theme.light);
            success(this.t('applied'));
            this.focusChoice();
        } catch (error) {
            this.message = String(error.message ?? error);
        } finally {
            this.busy = false;
        }
    },

    confirmDelete(theme) {
        if (this.busy || !theme.custom || this.active.id === theme.id) return;
        showConfirmModal({
            title: this.t('deleteTitle'),
            body: escapeHtml(this.t('deleteTheme') + ' ' + theme.name),
            confirmText: this.t('deleteLabel'),
            confirmClass: 'btn-outline-danger',
            confirmIcon: 'bi-trash',
            onConfirm: async () => {
                if (this.busy || this.active.id === theme.id) return;
                hideConfirmModal();
                this.busy = true;
                this.message = '';
                try {
                    await fetch2(this.endpoint + '/' + theme.id, 'DELETE', {}, { includeStatus: true });
                    this.themes = this.themes.filter(item => item.id !== theme.id);
                    if (this.choice.id === theme.id) this.choice = this.active;
                    if (this.previous?.id === theme.id) this.previous = null;
                    success(this.t('themeDeleted'));
                } catch (error) {
                    this.message = error.status === 409 ? this.t('inUse') : String(error.message ?? error);
                } finally {
                    this.busy = false;
                }
            }
        });
    }
}));
