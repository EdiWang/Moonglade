import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString, parseUtcDate, toUtcDatePath } from './utils.module.mjs';
import { error } from './toastService.mjs';

export function createQuickOpen() {
    let finder, searchTimer;
    let searchVersion = 0;

    return {
        matches: [],
        finding: false,
        searchIndex: 0,
        quickSearch: '',

        initFinder() {
            this.$refs.finder.addEventListener('shown.bs.modal', () => this.$refs.findInput.focus());
            this.$refs.finder.addEventListener('hidden.bs.modal', () => {
                clearTimeout(searchTimer);
                searchVersion++;
                this.$refs.findButton.focus();
            });
        },

        destroyFinder() {
            clearTimeout(searchTimer);
            searchVersion++;
            finder?.dispose();
        },

        openFinder() {
            this.quickSearch = '';
            finder ??= new bootstrap.Modal(this.$refs.finder);
            finder.show();
            this.findPosts(0);
        },

        findPosts(delay = 180) {
            const version = ++searchVersion;
            clearTimeout(searchTimer);
            this.matches = [];
            this.finding = true;
            this.searchIndex = 0;
            searchTimer = setTimeout(async () => {
                try {
                    const results = await fetch2('/api/post/quick-open?search=' + encodeURIComponent(this.quickSearch.trim()), 'GET');
                    if (version !== searchVersion) return;
                    this.matches = results.map(item => ({
                        ...item,
                        label: getLocalizedString(item.scheduledPublishTimeUtc ? 'scheduled' : item.status.toLowerCase()),
                        date: parseUtcDate(item.updatedUtc)?.toLocaleDateString(),
                        url: item.status === 'Published' ? this.getPostUrl(item) : '/admin/post/preview/' + item.id
                    }));
                    this.$refs.results.scrollTop = 0;
                } catch (err) {
                    if (version === searchVersion) error(err);
                } finally {
                    if (version === searchVersion) this.finding = false;
                }
            }, delay);
        },

        moveMatch(offset) {
            const length = this.matches.length;
            if (!length) return;
            this.searchIndex = (this.searchIndex + offset + length) % length;
            document.getElementById('match-' + this.searchIndex)?.scrollIntoView({ block: 'nearest' });
        },

        chooseMatch(event) {
            const post = this.matches[this.searchIndex];
            if (!post || event.isComposing) return;
            if (event.ctrlKey || event.metaKey) {
                window.open(post.url, '_blank', 'noopener');
            } else {
                this.rememberPosition();
                location.assign('/admin/post/edit/' + post.id);
            }
        },

        rememberPosition() {
            const scroller = this.$refs.postList ?? document.querySelector('.admin-main-body');
            history.replaceState({ ...history.state, scrollTop: scroller.scrollTop }, '');
        },

        focusSearch(event) {
            if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k' && !event.altKey &&
                !document.querySelector('.modal.show, .offcanvas.show')) {
                event.preventDefault();
                this.openFinder();
                return;
            }
            if (event.key !== '/' || event.ctrlKey || event.metaKey || event.altKey ||
                event.target.closest('input, textarea, select, [contenteditable]') ||
                document.querySelector('.modal.show, .offcanvas.show')) return;
            event.preventDefault();
            this.$refs.search.focus();
            this.$refs.search.select();
        },

        getPostUrl(post) {
            const utcDatePath = toUtcDatePath(post.pubDateUtc);
            return utcDatePath ? `/post/${utcDatePath}/${post.slug}` : '#';
        }
    };
}
