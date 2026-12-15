import { fetch2 } from './httpService.mjs?v=1500';
import { error } from './toastService.mjs';

export function createPostPreview(baseUrl = '/api/post/') {
    let previewVersion = 0;

    return {
        previewPost: null,
        previewHtml: '',
        previewError: false,
        previewWidth: 48,

        closePreview() {
            previewVersion++;
            this.previewPost = null;
            this.previewHtml = '';
        },

        async preview(post) {
            if (!post) return;
            const version = ++previewVersion;
            this.previewPost = post;
            this.previewHtml = '';
            this.previewError = false;
            this.$nextTick(() => {
                if (version !== previewVersion) return;
                const row = document.getElementById('post-' + post.id);
                row?.scrollIntoView({ block: 'nearest' });
                if (document.activeElement.matches('.post-title')) row?.querySelector('.post-title')?.focus({ preventScroll: true });
            });
            try {
                const response = await fetch2(baseUrl + post.id + '/preview', 'POST', null, { rawResponse: true });
                const html = await response.text();
                await this.$nextTick();
                if (version === previewVersion) this.previewHtml = html;
            } catch (err) {
                if (version !== previewVersion) return;
                this.previewError = true;
                error(err);
            }
        },

        movePreview(offset) {
            const index = this.previewItems.findIndex(p => p.id === this.previewPost?.id);
            if (index >= 0) this.preview(this.previewItems[index + offset]);
        },

        startResize(event) {
            const handle = event.currentTarget;
            const rect = handle.parentElement.getBoundingClientRect();
            handle.setPointerCapture(event.pointerId);
            handle.onpointermove = move => {
                this.previewWidth = Math.max(38, Math.min(60, Math.round(100 * (rect.right - move.clientX) / rect.width)));
            };
            handle.onlostpointercapture = () => handle.onpointermove = null;
        }
    };
}
