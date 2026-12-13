import { fetch2 } from './httpService.mjs?v=1500';
import { getLocalizedString } from './utils.module.mjs';
import { success, warning, error } from './toastService.mjs';

export async function applyBatch(rows, operation, progress) {
    const result = { changed: 0, skipped: 0, pending: rows.length };
    const path = operation === 'delete' ? 'destroy' : operation === 'draft' ? 'restore?asDraft=true' : 'restore';
    try {
        for (let i = 0; i < rows.length; i += 100) {
            const batch = rows.slice(i, i + 100).map(({ id, deletedAtUtc }) => ({ id, deletedAtUtc }));
            const data = await fetch2('/api/post/recyclebin/' + path, 'POST', batch);
            result.changed += data.changedIds.length;
            result.skipped += data.skipped;
            result.pending -= batch.length;
            progress?.(rows.length - result.pending);
        }
    } catch (err) {
        error(String(err));
    }
    return result;
}

export function summary(result) {
    return getLocalizedString('batchSummary').replace('{0}', result.changed).replace('{1}', result.skipped)
        .replace('{2}', result.pending);
}

export function offerUndo(response, ids, reload) {
    const deletedAtUtc = response.headers.get('X-Deleted-At-Utc');
    if (!deletedAtUtc) return;
    const rows = ids.map(id => ({ id, deletedAtUtc }));
    const element = document.createElement('div');
    element.className = 'toast bg-body text-body border shadow';
    element.setAttribute('role', 'status');
    const body = document.createElement('div');
    body.className = 'toast-body d-flex align-items-center gap-2';
    body.textContent = getLocalizedString('movedCount').replace('{0}', rows.length);
    const undo = document.createElement('button');
    undo.className = 'btn btn-sm btn-outline-accent ms-auto';
    undo.textContent = getLocalizedString('undo');
    const close = document.createElement('button');
    close.className = 'btn-close';
    close.setAttribute('aria-label', getLocalizedString('dismissUndo'));
    close.dataset.bsDismiss = 'toast';
    body.append(undo, close);
    element.append(body);
    document.getElementById('toastPlacement').append(element);
    const toast = new bootstrap.Toast(element, { delay: 12000 });
    element.addEventListener('hidden.bs.toast', () => {
        toast.dispose();
        element.remove();
    }, { once: true });
    undo.addEventListener('click', async () => {
        undo.disabled = true;
        toast.hide();
        const result = await applyBatch(rows, 'restore');
        if (!result.pending) (result.skipped ? warning : success)(summary(result));
        await reload(result.changed);
    }, { once: true });
    const modal = document.querySelector('.modal[aria-modal="true"]');
    if (modal) modal.addEventListener('hidden.bs.modal', () => toast.show(), { once: true });
    else toast.show();
}
