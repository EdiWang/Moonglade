import { recoveryStore } from './admin.editpost.recovery.mjs';

const preference = 'moonglade.postEditor.autoSaveEnabled';
const idle = 4000;
const maximum = 30000;

// Match PostgreSQL microsecond precision after a save response with seven fractional digits.
function version(value) {
    return value?.replace(/(?:\.(\d+))?Z$/, (_, fraction = '') => '.' + fraction.slice(0, 6).padEnd(6, '0') + 'Z');
}

export function createSavingMixin() {
    let store, saveTimer, backupTimer, firstEdit, queued, retryTimer;
    let ready = false;
    let retries = 0;

    function cancel() {
        clearTimeout(saveTimer);
        clearTimeout(retryTimer);
        firstEdit = undefined;
    }

    return {
        autoEnabled: true,
        savedAt: '',
        saveFailed: false,
        uncertainCreation: false,
        copied: false,
        conflict: false,
        backupFailed: false,
        offline: false,
        leaving: false,
        restored: false,
        loadFailed: false,
        recoveryLabel: '',
        waiting: false,
        failedAction: '',
        isDraftPost() {
            return this.formData.postStatus === 'Draft' && !this.isScheduledPost();
        },

        async prepareRecovery() {
            let copy;
            try {
                this.autoEnabled = localStorage.getItem(preference) !== 'false';
                store = recoveryStore(localStorage, this.getString('account'), location.origin + this.getString('site'), crypto.randomUUID());
                copy = store.find(this.postId);
            } catch {
                this.backupFailed = true;
            }
            if (!copy) return;
            const body = copy.body;
            this.recoveryLabel = (body.title || body.editorContent).slice(0, 70) + ' · ' + new Date(copy.time).toLocaleString();
            const dialog = document.getElementById('draft-recovery');
            const choice = await new Promise(resolve => {
                dialog.addEventListener('close', () => resolve(dialog.returnValue), { once: true });
                dialog.showModal();
            });
            if (choice === 'discard') return this.clearBackup();
            if (choice !== 'restore') return store.skip();

            // Never take the server id, publication state or version from browser storage.
            this.conflict = !!this.postId && (this.loadFailed || !this.isDraftPost() ||
                version(body.version) !== version(this.formData.lastModifiedUtc) || body.contentType !== this.formData.contentType);
            for (const key of ['title', 'editorContent', 'slug', 'author', 'abstract', 'keywords', 'languageCode',
                'enableComment', 'featured', 'isOutdated', 'containsAiAssistedContent', 'feedIncluded', 'contentType']) {
                if (typeof body[key] === typeof this.formData[key]) this.formData[key] = body[key];
            }
            this.tagInput.reset(body.tags.split(',').filter(Boolean), this.tagInput.options);
            this.categoryInput.reset(body.selectedCatIds, this.categories);
            this.tagInput.text = body.pendingTag;
            this.categoryInput.text = body.pendingCategory;
            this.restored = true;
            this.recoveryVersion = body.version;
        },

        clearBackup() {
            clearTimeout(backupTimer);
            backupTimer = undefined;
            try { store?.clear(); } catch { this.backupFailed = true; }
        },

        backup() {
            clearTimeout(backupTimer);
            backupTimer = undefined;
            if (this.leaving || !store || !this.isDraftPost() || (this.loadFailed && !this.restored)) return;
            if (!this.hasUnsavedChanges() && !this.conflict) return this.clearBackup();
            try {
                store.write(this.postId, {
                    ...JSON.parse(this.createPostSnapshot()),
                    version: this.restored ? this.recoveryVersion : this.formData.lastModifiedUtc,
                    pendingTag: this.tagInput.text, pendingCategory: this.categoryInput.text
                });
                this.backupFailed = false;
            } catch { this.backupFailed = true; }
        },

        setupAutoSave() {
            ready = true;
            const modified = this.formData.lastModifiedUtc || this.createTimeUtc;
            if (modified) this.savedAt = new Date(modified).toLocaleTimeString();
            this.offline = navigator.onLine === false;
            for (const key of ['formData', 'tagInput.selected', 'categoryInput.selected', 'tagInput.text',
                'categoryInput.text', 'composingBody', 'pendingUploads']) {
                this.$watch(key, () => this.changed());
            }
            window.addEventListener('offline', () => {
                this.offline = true;
                cancel();
                this.backup();
            });
            window.addEventListener('online', () => {
                this.offline = false;
                if (this.saveFailed && this.failedAction === 'autoSave' && this.postId && this.autoEnabled) this.retrySave();
                else this.changed();
            });
            const flush = () => {
                this.syncEditorContent();
                this.backup();
            };
            window.addEventListener('pagehide', flush);
            document.addEventListener('visibilitychange', () => {
                if (document.hidden) flush();
            });
            this.changed();
        },

        toggleAutoSave(enabled) {
            this.autoEnabled = enabled;
            try { localStorage.setItem(preference, String(enabled)); } catch { this.backupFailed = true; }
            cancel();
            this.changed();
        },

        changed() {
            if (!ready) return;
            this.isFormDirty = this.hasUnsavedChanges();
            clearTimeout(saveTimer);
            if (!this.isFormDirty && !this.isSaving && !this.conflict) {
                this.clearBackup();
                this.waiting = false;
                if (!this.saveFailed) cancel();
                return;
            }
            if (this.isDraftPost()) backupTimer ??= setTimeout(() => this.backup(), 500);
            if (!this.isDraftPost() || !this.autoEnabled || this.conflict || this.offline ||
                this.isSaving || this.saveFailed || this.loadFailed) return;
            if (this.createPostSnapshot() === this.lastSavedSnapshot) return cancel();
            this.waiting = false;
            firstEdit ??= Date.now();
            const delay = Math.min(idle, Math.max(0, firstEdit + maximum - Date.now()));
            saveTimer = setTimeout(() => {
                firstEdit = undefined;
                this.savePost('autoSave');
            }, delay);
        },

        beginSave() {
            cancel();
            this.saveFailed = this.waiting = false;
            this.isSaving = true;
            this.backup();
        },

        queueSave(action) {
            if (action === 'save' && this.isDraftPost()) queued = true;
        },

        failedSave(action, err) {
            this.backup();
            if (err.status === 409) {
                this.conflict = true;
                this.$refs?.updatePanel?.close();
                if (this.$refs?.publishPanel?.open) this.closePublishPanel();
                return;
            }
            this.saveFailed = true;
            this.failedAction = action;
            this.uncertainCreation = (!this.postId || action === 'copy') && (!err.status || err.status >= 500);
            // A lost response on first creation may mean the draft already exists.
            if (action === 'autoSave' && this.autoEnabled && this.postId && !this.offline &&
                (!err.status || err.status >= 500) && retries < 3) {
                retryTimer = setTimeout(() => this.retrySave(), 5000 * 2 ** retries++);
            }
        },

        retrySave() {
            if (this.offline || this.isSaving || (this.conflict && this.failedAction !== 'copy')) return;
            clearTimeout(retryTimer);
            this.saveFailed = false;
            if (this.failedAction === 'publish') return this.openPublishPanel();
            if (this.failedAction === 'copy') return this.savePost('copy');
            if (this.failedAction === 'autoSave' && this.autoEnabled) return this.savePost('autoSave');
            this.handleSubmit();
        },

        finishSave(ok) {
            this.isSaving = false;
            const flush = queued;
            queued = false;
            if (!ok) return;
            retries = 0;
            this.restored = false;
            this.savedAt = new Date().toLocaleTimeString();
            if (!this.isDraftPost()) this.clearBackup();
            else this.backup();
            if (flush && this.isDraftPost() && this.hasUnsavedChanges()) return this.savePost('save');
            this.changed();
        },

        async copyBody() {
            this.syncEditorContent();
            try {
                await navigator.clipboard.writeText(this.formData.editorContent);
                this.copied = true;
                setTimeout(() => this.copied = false, 2000);
            } catch {
                const field = document.getElementById('copy-source');
                field.value = this.formData.editorContent;
                field.parentElement.showModal();
                field.select();
            }
        },

        reloadLatest() {
            if (!window.confirm(this.getString('discardEdits'))) return;
            this.clearBackup();
            this.leaving = true;
            location.reload();
        }
    };
}
