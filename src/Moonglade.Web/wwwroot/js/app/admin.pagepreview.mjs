import { Alpine } from './alpine-init.mjs';
import { getLocalizedString } from './utils.module.mjs';

export async function readPagePreview(response) {
    const type = response.headers.get('content-type')?.split(';')[0].trim().toLowerCase();
    if (response.redirected || type !== 'text/html') throw getLocalizedString('previewError');
    const html = await response.text();
    if (!html.trim()) throw getLocalizedString('previewError');
    return html;
}

Alpine.data('pageViewport', () => {
    let observer;
    return {
        width: 0,
        init() {
            observer = new ResizeObserver(([entry]) => this.width = entry.contentRect.width);
            observer.observe(this.$el);
        },
        destroy() {
            observer.disconnect();
        },
        get frameStyle() {
            const width = this.mobile ? 390 : 1280;
            const scale = Math.min(1, this.width / width) || 1;
            return { width: `${width}px`, height: `${100 / scale}%`, transform: `scale(${scale})` };
        }
    };
});
