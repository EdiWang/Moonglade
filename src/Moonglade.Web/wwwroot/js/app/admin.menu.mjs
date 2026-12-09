import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1501';
import { escapeHtml, hideConfirmModal, showConfirmModal } from './adminModal.mjs';
import { getLocalizedString } from './utils.module.mjs';

const endpoint = '/api/settings/custom-menu';
const dragType = 'text/x-moonglade-menu';
const copy = value => JSON.parse(JSON.stringify(value));
const newLink = () => ({ key: crypto.randomUUID(), title: '', url: '', isOpenInNewTab: false });

Alpine.data('menuManager', () => ({
    published: null,
    draft: { isEnabled: false, menus: [] },
    isLoading: false,
    isPublishing: false,
    loadFailed: false,
    publishError: '',
    publicationConflict: false,
    publicationUnconfirmed: false,
    revision: null,
    selected: null,
    previewMode: 'desktop',
    mobileMenuOpen: true,
    draggingKey: null,
    dropKey: null,
    maxItems: 0,
    maxJsonLength: 0,
    t: getLocalizedString,

    get locked() { return !this.published || this.isLoading || this.isPublishing; },
    get dirty() {
        return !!this.published && (this.draft.isEnabled !== this.published.isEnabled
            || this.menuJson(this.draft) !== this.menuJson(this.published)
            || this.draft.menus.some((item, index) => item.type !== this.published.menus[index]?.type));
    },
    get canAdd() { return !this.locked && this.draft.menus.length < this.maxItems; },
    get reloadOnDiscard() { return this.publicationConflict || this.publicationUnconfirmed; },
    get parent() { return this.draft.menus.find(item => item.key === this.selected?.parentKey); },
    get entry() {
        return this.selected?.childKey
            ? this.parent?.subMenus.find(item => item.key === this.selected.childKey)
            : this.parent;
    },
    get canKeepOriginalLink() {
        return this.parent?.type === 'dropdown' && !!this.parent.url?.trim()
            && !this.parent.subMenus.some(child => child.url?.trim() === this.parent.url.trim());
    },
    get jsonTooLong() { return this.menuJson(this.draft).length > this.maxJsonLength; },

    init() {
        this.maxItems = Number(this.$refs.editor.dataset.maxItems);
        this.maxJsonLength = Number(this.$refs.editor.dataset.maxJsonLength);
        this.sortLocale = this.$refs.editor.dataset.sortLocale || undefined;
        this.leaveHandler = event => {
            if (this.dirty || this.isPublishing) event.preventDefault();
        };
        window.addEventListener('beforeunload', this.leaveHandler);
        this.load();
    },

    destroy() {
        window.removeEventListener('beforeunload', this.leaveHandler);
    },

    async load() {
        if (this.isLoading || this.isPublishing) return;
        this.isLoading = true;
        this.loadFailed = false;
        try {
            const response = await fetch2(endpoint, 'GET', null, { rawResponse: true });
            const { isEnabled, menus } = await response.json();
            const revision = response.headers.get('X-Menu-Revision');
            if (!revision) throw new Error('The menu revision is missing.');
            this.published = {
                isEnabled,
                menus: (menus ?? []).toSorted((a, b) => a.displayOrder - b.displayOrder).map(item => ({
                    ...item,
                    key: crypto.randomUUID(),
                    type: item.subMenus.length ? 'dropdown' : 'link',
                    legacyEmptyUrl: !item.url?.trim() && item.subMenus.length === 0,
                    subMenus: item.subMenus.map(child => ({ ...child, key: crypto.randomUUID() }))
                }))
            };
            this.revision = revision;
            this.resetDraft();
        } catch {
            this.loadFailed = true;
        } finally {
            this.isLoading = false;
        }
    },

    resetDraft() {
        this.draft = copy(this.published);
        this.publishError = '';
        this.publicationConflict = false;
        this.publicationUnconfirmed = false;
        this.select(this.draft.menus[0]?.key);
    },

    select(parentKey, childKey = null) {
        this.selected = parentKey ? { parentKey, childKey } : null;
    },

    itemName(item) { return item.title.trim() || this.t('untitledItem'); },

    orderedChildren(item) {
        return item.subMenus.toSorted((a, b) => a.title.localeCompare(b.title, this.sortLocale));
    },

    focusTitle() {
        this.$nextTick(() => this.$refs.itemTitle?.focus());
    },

    addItem() {
        if (!this.canAdd) return;
        const item = { ...newLink(), type: 'link', icon: 'bi-star', subMenus: [] };
        this.draft.menus.push(item);
        this.updateOrder();
        this.select(item.key);
        this.focusTitle();
    },

    addChild(useOriginal = false) {
        if (this.locked || this.parent?.type !== 'dropdown') return;
        const child = newLink();
        if (useOriginal) {
            child.title = this.parent.title;
            child.url = this.parent.url;
            child.isOpenInNewTab = this.parent.isOpenInNewTab;
        }
        this.parent.subMenus.push(child);
        this.select(this.parent.key, child.key);
        this.focusTitle();
    },

    changeType(type, input) {
        const item = this.parent;
        if (this.locked || !item || item.type === type) return;
        if (type === 'link' && item.subMenus.length) {
            input.value = item.type;
            this.confirm('confirmChangeType', 'removeChildLinks', () => {
                item.subMenus = [];
                item.type = type;
                item.legacyEmptyUrl = false;
                input.value = type;
            });
        } else {
            item.type = type;
            item.legacyEmptyUrl = false;
        }
    },

    confirm(message, label, action) {
        let confirmed = false;
        showConfirmModal({
            title: this.t(label),
            body: escapeHtml(this.t(message)),
            confirmText: this.t(label),
            confirmClass: 'btn-outline-danger',
            onConfirm: () => {
                if (confirmed || this.locked) return;
                confirmed = true;
                hideConfirmModal();
                return action();
            }
        });
    },

    removeSelected() {
        if (this.locked || !this.entry) return;
        const { parentKey, childKey } = this.selected;
        const message = !childKey && this.parent.subMenus.length ? 'confirmRemoveDropdown' : 'confirmRemoveItem';
        this.confirm(message, 'removeItem', () => {
            if (childKey) {
                this.parent.subMenus = this.parent.subMenus.filter(item => item.key !== childKey);
                this.select(parentKey);
            } else {
                const index = this.draft.menus.findIndex(item => item.key === parentKey);
                this.draft.menus.splice(index, 1);
                this.select((this.draft.menus[index] ?? this.draft.menus[index - 1])?.key);
            }
            this.$nextTick(() => (this.$refs.itemTitle?.offsetParent ? this.$refs.itemTitle : this.$refs.addItem)?.focus());
        });
    },

    clearDraft() {
        if (this.locked || !this.draft.menus.length) return;
        this.confirm('confirmClearDraft', 'clearMenus', () => {
            this.draft.menus = [];
            this.select(null);
            this.$nextTick(() => this.$refs.addItem.focus());
        });
    },

    discardChanges() {
        if (this.locked || (!this.dirty && !this.reloadOnDiscard)) return;
        this.confirm('confirmDiscard', 'discardChanges', () => this.reloadOnDiscard ? this.load() : this.resetDraft());
    },

    updateOrder() {
        this.draft.menus.forEach((item, index) => { item.displayOrder = index + 1; });
    },

    moveItem(from, to) {
        if (this.locked || from === to || from < 0 || to < 0 || to >= this.draft.menus.length) return;
        const [item] = this.draft.menus.splice(from, 1);
        this.draft.menus.splice(to, 0, item);
        this.updateOrder();
        this.$nextTick(() => document.getElementById(`menu-grip-${item.key}`)?.focus());
    },

    startDrag(item, event) {
        if (this.locked) { event.preventDefault(); return; }
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData(dragType, item.key);
        this.draggingKey = item.key;
    },

    hoverDrop(item, event) {
        if (!this.draggingKey || this.locked) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = 'move';
        this.dropKey = item.key;
    },

    drop(item, event) {
        if (this.draggingKey && event.dataTransfer.getData(dragType) === this.draggingKey) {
            this.moveItem(this.draft.menus.findIndex(menu => menu.key === this.draggingKey), this.draft.menus.indexOf(item));
        }
        this.endDrag();
    },

    endDrag() { this.draggingKey = this.dropKey = null; },

    menuJson(settings) {
        return JSON.stringify(settings.menus.map(item => ({
            title: item.title, url: item.url, icon: item.icon,
            displayOrder: item.displayOrder, isOpenInNewTab: item.isOpenInNewTab,
            subMenus: item.subMenus.map(child => ({
                title: child.title, url: child.url, isOpenInNewTab: child.isOpenInNewTab
            }))
        })));
    },

    validate() {
        for (const item of this.draft.menus) {
            if (!item.title.trim()) return this.invalid('titleRequired', item.key);
            if (item.type === 'link' && !item.legacyEmptyUrl && !item.url?.trim()) return this.invalid('urlRequired', item.key);
            if (item.type === 'dropdown' && !item.subMenus.length) return this.invalid('childRequired', item.key);
            for (const child of item.subMenus) {
                if (!child.title.trim()) return this.invalid('titleRequired', item.key, child.key);
                if (!child.url.trim()) return this.invalid('urlRequired', item.key, child.key);
            }
        }
        return this.jsonTooLong ? this.t('menuTooLong') : '';
    },

    invalid(message, parentKey, childKey) {
        this.select(parentKey, childKey);
        this.$nextTick(() => (message === 'urlRequired' ? this.$refs.itemUrl : this.$refs.itemTitle)?.focus());
        return this.t(message);
    },

    async publish() {
        if (this.locked || !this.dirty || this.publicationConflict) return;
        this.publishError = this.validate();
        if (this.publishError) return;
        this.isPublishing = true;
        const menuJson = this.menuJson(this.draft);
        const { isEnabled } = this.draft;
        try {
            const response = await fetch2(endpoint, 'POST', { isEnabled, menuJson, expectedRevision: this.revision },
                { includeStatus: true, rawResponse: true });
            const revision = response.headers.get('X-Menu-Revision');
            if (!revision) throw new Error('The menu revision is missing.');
            this.revision = revision;
            this.published = copy(this.draft);
            this.publicationUnconfirmed = false;
        } catch (error) {
            this.publicationConflict = error.status === 409;
            this.publicationUnconfirmed ||= !error.status || error.status >= 500;
            this.publishError = this.publicationConflict
                ? this.t('publishConflict')
                : [this.t('publishFailed'), String(error.message ?? error)].join(' ');
        } finally {
            this.isPublishing = false;
        }
    }
}));
