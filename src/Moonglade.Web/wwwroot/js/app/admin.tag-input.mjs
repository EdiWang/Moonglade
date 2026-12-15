import { fetch2 } from './httpService.mjs?v=1500';

const key = name => name.trim().toLowerCase();

export async function loadTagNames() {
    try {
        return await fetch2('/api/tags/names', 'GET') ?? [];
    } catch (error) {
        console.error('Failed to load tag suggestions:', error);
        return [];
    }
}

export function createTagInput(categories = false) {
    return {
        categories,
        options: [],
        selected: [],
        limit: categories ? Infinity : 10,
        text: '',
        editing: -1,
        active: -1,
        open: false,
        above: false,
        composing: false,

        reset(values, options = []) {
            this.close();
            this.composing = false;
            this.options = options;
            this.limit = this.categories ? Infinity : Math.max(10, values.length);
            this.selected = this.categories
                ? values.map(id => options.find(item => item.id === Number(id))).filter(Boolean)
                : values.map(name => name.trim()).filter(Boolean);
        },

        get values() {
            return this.selected.map(item => this.categories ? item.id : item);
        },

        label(item) {
            return this.categories ? item.displayName : item;
        },

        identity(item) {
            return this.categories ? item.id : key(item);
        },

        get full() {
            return this.editing < 0 && this.selected.length >= this.limit;
        },

        get matches() {
            if (!this.open || this.full || this.composing) return [];
            const used = new Set(this.selected.map(item => this.identity(item)));
            const words = key(this.text).split(/\s+/);
            const result = [];
            for (const item of this.options) {
                const id = this.identity(item);
                if (used.has(id)) continue;
                const name = key(this.label(item));
                if (!words.every(word => name.includes(word))) continue;
                result.push(item);
                used.add(id);
                if (result.length === 30) break;
            }
            return result;
        },

        show(input) {
            const rect = input.parentElement.getBoundingClientRect();
            this.above = window.innerHeight - rect.bottom < 240 && rect.top > window.innerHeight - rect.bottom;
            this.open = true;
            this.active = -1;
        },

        close() {
            this.open = false;
            this.text = '';
            this.active = this.editing = -1;
        },

        edit(index, input) {
            if (this.categories) return;
            this.editing = index;
            this.text = this.selected[index];
            input.focus();
            this.show(input);
            input.select();
        },

        remove(index) {
            this.selected.splice(index, 1);
            if (index === this.editing) this.close();
            else if (index < this.editing) this.editing--;
            this.active = -1;
        },

        choose(item) {
            const id = this.identity(item);
            const duplicate = this.selected.some((other, i) => i !== this.editing && this.identity(other) === id);
            if (!duplicate && !this.full) {
                if (this.editing < 0) this.selected.push(item);
                else this.selected.splice(this.editing, 1, item);
            }
            this.text = '';
            this.active = this.editing = -1;
        },

        commit() {
            if (this.composing) return;
            const text = this.text.trim();
            if (text && !this.full) {
                if (this.categories) {
                    const match = this.options.find(item => key(item.displayName) === key(text));
                    if (match) this.choose(match);
                } else {
                    for (const name of text.split(',').map(value => value.trim()).filter(Boolean)) {
                        this.choose(this.options.find(item => key(item) === key(name)) ?? name);
                    }
                }
            }
            this.text = '';
            this.active = this.editing = -1;
        },

        change(event) {
            this.text = event.target.value;
            this.active = -1;
            this.open = true;
            if (event.isComposing || this.composing || this.categories) return;
            if (this.text.includes(',') || event.inputType === 'insertFromPaste') this.commit();
        },

        keydown(event, list) {
            if (this.composing || event.isComposing || event.keyCode === 229) return;
            switch (event.key) {
                case 'ArrowDown':
                case 'ArrowUp': {
                    if (!this.open) this.show(event.target);
                    const count = this.matches.length;
                    if (!count) return;
                    const down = event.key === 'ArrowDown';
                    this.active = this.active < 0 ? (down ? 0 : count - 1)
                        : (this.active + (down ? 1 : -1) + count) % count;
                    list.querySelectorAll('[role="option"]')[this.active]?.scrollIntoView({ block: 'nearest' });
                    break;
                }
                case 'Tab':
                case 'Enter': {
                    const tab = event.key === 'Tab';
                    if (tab && event.shiftKey) return;
                    const index = tab && this.text.trim() ? Math.max(this.active, 0) : this.active;
                    const match = index >= 0 ? this.matches[index] : undefined;
                    if (match !== undefined) this.choose(match);
                    else {
                        this.commit();
                        if (tab) return;
                    }
                    break;
                }
                case 'ArrowRight': {
                    if (!this.text || event.target.selectionStart !== this.text.length || event.shiftKey) return;
                    const match = this.matches[Math.max(this.active, 0)];
                    if (match === undefined || !key(this.label(match)).startsWith(key(this.text))) return;
                    this.text = this.label(match);
                    this.active = -1;
                    break;
                }
                case 'Escape':
                    if (!this.open && this.editing < 0) return;
                    this.close();
                    event.stopPropagation();
                    break;
                case 'Backspace':
                    if (this.text || !this.selected.length) return;
                    this.remove(this.editing < 0 ? this.selected.length - 1 : this.editing);
                    break;
                default:
                    return;
            }
            event.preventDefault();
        }
    };
}
