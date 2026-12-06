import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { success, error } from './toastService.mjs';
import { getLocalizedString } from './utils.module.mjs';
import { showDeleteConfirmModal, hideConfirmModal } from './adminModal.mjs';

Alpine.data('menuManager', () => ({
    settings: {
        isEnabled: false,
        menus: []
    },
    isLoading: true,
    isLoaded: false,
    isSaving: false,
    dragIndex: null,
    dropIndex: null,
    expandedMenus: new Set(),
    currentMenuItem: {},
    currentSubMenuItem: {},
    editingIndex: null,
    editingSubIndex: null,
    editingParentIndex: null,
    menuItemModal: null,
    subMenuItemModal: null,

    get isLocked() {
        return !this.isLoaded || this.isSaving;
    },

    async init() {
        this.initializeModals();
        await this.loadSettings();
    },

    initializeModals() {
        this.menuItemModal = new bootstrap.Modal(this.$refs.menuItemModal);
        this.subMenuItemModal = new bootstrap.Modal(this.$refs.subMenuItemModal);
        for (const dialog of [this.$refs.menuItemModal, this.$refs.subMenuItemModal]) {
            dialog.addEventListener('hide.bs.modal', event => {
                if (this.isSaving) event.preventDefault();
            });
        }
    },

    async loadSettings() {
        this.isLoading = true;
        try {
            const data = await fetch2('/api/settings/custom-menu', 'GET');
            if (data) {
                this.settings = {
                    isEnabled: data.isEnabled || false,
                    menus: data.menus || []
                };
                this.expandedMenus.clear();
                this.isLoaded = true;
            }
        } catch (err) {
            error(err);
        } finally {
            this.isLoading = false;
        }
    },

    toggleMenuItem(item) {
        if (this.expandedMenus.has(item)) this.expandedMenus.delete(item);
        else this.expandedMenus.add(item);
    },

    async saveSettings(menus, isEnabled = this.settings.isEnabled) {
        if (this.isLocked) return false;
        this.isSaving = true;
        try {
            await fetch2('/api/settings/custom-menu', 'POST', { isEnabled, menuJson: JSON.stringify(menus) });
            this.settings = { isEnabled, menus };
            success(getLocalizedString('settingsSaved'));
            return true;
        } catch (err) {
            error(err);
            return false;
        } finally {
            this.isSaving = false;
        }
    },

    async toggleCustomMenus(control) {
        await this.saveSettings(this.settings.menus, control.checked);
        control.checked = this.settings.isEnabled;
    },

    replaceExpandedMenu(previous, replacement) {
        if (this.expandedMenus.delete(previous)) this.expandedMenus.add(replacement);
    },

    async replaceMenu(index, menu) {
        const previous = this.settings.menus[index];
        const menus = this.settings.menus.slice();
        menus[index ?? menus.length] = menu;
        if (!await this.saveSettings(menus)) return false;
        this.replaceExpandedMenu(previous, menu);
        return true;
    },

    openMenuItemModal(index = null) {
        if (this.isLocked) return;
        this.editingIndex = index;
        
        if (index !== null && this.settings.menus[index]) {
            // Edit mode
            this.currentMenuItem = { ...this.settings.menus[index] };
        } else {
            // Add mode
            this.currentMenuItem = {
                title: '',
                url: '',
                icon: 'bi-star',
                displayOrder: this.settings.menus.length + 1,
                isOpenInNewTab: false,
                subMenus: []
            };
        }

        this.menuItemModal.show();
    },

    async saveMenuItem() {
        if (this.isLocked) return;
        if (!this.currentMenuItem.title?.trim()) {
            alert(getLocalizedString('titleRequired'));
            return;
        }

        const menuItem = {
            title: this.currentMenuItem.title.trim(),
            url: this.currentMenuItem.url?.trim() || '',
            icon: this.currentMenuItem.icon?.trim() || 'bi-star',
            displayOrder: this.currentMenuItem.displayOrder || 1,
            isOpenInNewTab: this.currentMenuItem.isOpenInNewTab || false,
            subMenus: this.editingIndex !== null ? this.settings.menus[this.editingIndex].subMenus : []
        };

        if (!await this.replaceMenu(this.editingIndex, menuItem)) return;
        this.menuItemModal.hide();
        this.currentMenuItem = {};
        this.editingIndex = null;
    },

    openSubMenuItemModal(parentIndex, subIndex = null) {
        if (this.isLocked) return;
        this.editingParentIndex = parentIndex;
        this.editingSubIndex = subIndex;

        if (subIndex !== null && this.settings.menus[parentIndex]?.subMenus[subIndex]) {
            // Edit mode
            this.currentSubMenuItem = { ...this.settings.menus[parentIndex].subMenus[subIndex] };
        } else {
            // Add mode
            this.currentSubMenuItem = {
                title: '',
                url: '',
                isOpenInNewTab: false
            };
        }

        this.subMenuItemModal.show();
    },

    async saveSubMenuItem() {
        if (this.isLocked) return;
        if (!this.currentSubMenuItem.title?.trim() || !this.currentSubMenuItem.url?.trim()) {
            alert(getLocalizedString('titleUrlRequired'));
            return;
        }

        const subMenuItem = {
            title: this.currentSubMenuItem.title.trim(),
            url: this.currentSubMenuItem.url.trim(),
            isOpenInNewTab: this.currentSubMenuItem.isOpenInNewTab || false
        };

        const parent = this.settings.menus[this.editingParentIndex];
        const subMenus = [...(parent.subMenus ?? [])];
        subMenus[this.editingSubIndex ?? subMenus.length] = subMenuItem;
        if (!await this.replaceMenu(this.editingParentIndex, { ...parent, subMenus })) return;
        this.subMenuItemModal.hide();
        this.currentSubMenuItem = {};
        this.editingSubIndex = null;
        this.editingParentIndex = null;
    },

    confirmRemoval(message, save) {
        if (this.isLocked) return;
        let confirmed = false;
        showDeleteConfirmModal(getLocalizedString(message), async () => {
            if (confirmed || this.isLocked) return;
            confirmed = true;
            if (await save()) hideConfirmModal();
            else confirmed = false;
        });
    },

    deleteMenuItem(index) {
        this.confirmRemoval('confirmDeleteMenu', async () => {
            const previous = this.settings.menus[index];
            const menus = this.settings.menus.toSpliced(index, 1);
            if (!await this.saveSettings(menus)) return false;
            this.expandedMenus.delete(previous);
            return true;
        });
    },

    deleteSubMenuItem(parentIndex, subIndex) {
        this.confirmRemoval('confirmDeleteSubmenu', () => {
            const parent = this.settings.menus[parentIndex];
            const subMenus = parent.subMenus.toSpliced(subIndex, 1);
            return this.replaceMenu(parentIndex, { ...parent, subMenus });
        });
    },

    clearMenus() {
        this.confirmRemoval('confirmClearMenus', async () => {
            if (!await this.saveSettings([])) return false;
            this.expandedMenus.clear();
            return true;
        });
    },

    startMenuDrag(index, event) {
        if (this.isLocked) {
            event.preventDefault();
            return;
        }

        this.dragIndex = index;
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData('text/x-moonglade-menu', String(index));
    },

    hoverMenuDrop(index, event) {
        const canDrop = !this.isLocked && this.dragIndex !== null && this.dragIndex !== index;
        event.dataTransfer.dropEffect = canDrop ? 'move' : 'none';
        this.dropIndex = canDrop ? index : null;
    },

    finishMenuDrag() {
        this.dragIndex = null;
        this.dropIndex = null;
    },

    async dropMenuItem(index, event) {
        const fromIndex = this.dragIndex;
        this.finishMenuDrag();
        if (fromIndex !== null && event.dataTransfer.getData('text/x-moonglade-menu') === String(fromIndex)) {
            await this.moveMenuItem(fromIndex, index);
        }
    },

    async moveMenuItem(fromIndex, toIndex, focusedHandle) {
        const currentMenus = this.settings.menus;
        if (this.isLocked || fromIndex === toIndex || toIndex < 0 || toIndex >= currentMenus.length) return;

        const reordered = currentMenus.slice();
        const [moved] = reordered.splice(fromIndex, 1);
        reordered.splice(toIndex, 0, moved);
        const menus = reordered.map((item, index) => item.displayOrder === index + 1
            ? item
            : { ...item, displayOrder: index + 1 });

        if (!await this.saveSettings(menus)) return;
        reordered.forEach((item, index) => {
            if (item !== menus[index]) this.replaceExpandedMenu(item, menus[index]);
        });

        if (focusedHandle) {
            this.$nextTick(() => {
                if (document.activeElement === focusedHandle) {
                    this.$refs.menuList.querySelectorAll('.menu-drag-handle')[toIndex]?.focus();
                }
            });
        }
    }
}));
