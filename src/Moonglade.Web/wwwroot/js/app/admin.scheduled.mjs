import { Alpine } from './alpine-init.mjs';
import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString } from './utils.module.mjs';
import { success, error } from './toastService.mjs';
import { showConfirmModal, hideConfirmModal, escapeHtml } from './adminModal.mjs';
import { createQuickOpen } from './admin.post.quick-open.mjs';
import { createScheduleFormatter, prepareSchedule } from './admin.scheduled.list.mjs';

const collapseKey = 'admin.scheduled.collapsed';

Alpine.data('scheduledManager', () => ({
    ...createQuickOpen(),
    posts: [],
    view: { groups: [], next: null, count: 0 },
    searchText: history.state?.scheduleSearch ?? '',
    zone: Intl.DateTimeFormat().resolvedOptions().timeZone,
    collapsed: false,
    isLoading: true,
    failed: false,
    saving: false,
    timer: null,

    init() {
        this.initFinder();
        const labels = document.getElementById('localizedStrings').dataset;
        this.formatSchedule = createScheduleFormatter(labels.locale, labels, labels.enabled === 'true');
        try {
            this.collapsed = localStorage.getItem(collapseKey) === 'true';
        } catch {
            // Browser storage is optional.
        }
        this.$watch('searchText', () => {
            this.refresh();
            history.replaceState({ ...history.state, scheduleSearch: this.searchText, scrollTop: 0 }, '');
            document.querySelector('.admin-main-body').scrollTop = 0;
        });
        this.timer = setInterval(() => this.refresh(), 60000);
        this.loadPosts();
    },

    destroy() {
        this.destroyFinder();
        clearInterval(this.timer);
    },

    refresh() {
        this.view = this.formatSchedule(this.posts, this.searchText, new Date());
    },

    toggleNext() {
        this.collapsed = !this.collapsed;
        try {
            localStorage.setItem(collapseKey, String(this.collapsed));
        } catch {
            // Retain the preference for this visit.
        }
    },

    async loadPosts(scrollTop = history.state?.scrollTop ?? 0) {
        this.isLoading = true;
        this.failed = false;
        try {
            this.posts = prepareSchedule(await fetch2('/api/schedule/list', 'GET'));
            this.refresh();
        } catch {
            this.failed = true;
        } finally {
            this.isLoading = false;
        }
        this.$nextTick(() => document.querySelector('.admin-main-body').scrollTop = scrollTop);
    },

    confirmAction(post, action) {
        if (this.saving || this.isLoading) return;
        const id = post.id;
        const actions = {
            postpone: ['PUT', '/api/schedule/postpone/' + id + '?hours=24', 'postPostponed', 'bi-clock-history'],
            publish: ['PUT', '/api/post/' + id + '/publish', 'postPublished', 'bi-send'],
            cancel: ['PUT', '/api/schedule/cancel/' + id, 'scheduleCancelled', 'bi-arrow-return-left'],
            recycle: ['DELETE', '/api/post/' + id + '/recycle', 'postDeleted', 'bi-trash']
        };
        const [method, url, message, icon] = actions[action];
        const title = getLocalizedString(action);
        const details = [getLocalizedString('scheduledFor').replace('{0}', post.timestamp)];
        if (action === 'postpone') details.push(getLocalizedString('newTime').replace('{0}', post.postponed));
        if (action === 'publish') details.push(getLocalizedString('confirmPublish'));
        showConfirmModal({
            title,
            body: '<strong class="text-break">' + escapeHtml(post.title) + '</strong><p class="mt-2 mb-0">' + details.map(escapeHtml).join('<br>') + '</p>',
            confirmText: title,
            confirmClass: action === 'recycle' ? 'btn-outline-danger' : 'btn-accent',
            confirmIcon: icon,
            onConfirm: async () => {
                if (this.saving) return;
                this.saving = true;
                try {
                    await fetch2(url, method);
                    success(getLocalizedString(message).replace('{0}', '24'));
                    if (action === 'postpone') {
                        await this.loadPosts(document.querySelector('.admin-main-body').scrollTop);
                    } else {
                        this.posts = this.posts.filter(item => item.id !== id);
                        this.refresh();
                    }
                } catch (err) {
                    error(err);
                } finally {
                    this.saving = false;
                    hideConfirmModal();
                }
            }
        });
    }
}));
