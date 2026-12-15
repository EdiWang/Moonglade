import { getLocalizedString } from './utils.module.mjs';

export function showUndoToast(message, onUndo) {
    const element = document.createElement('div');
    element.className = 'toast bg-body text-body border shadow';
    element.setAttribute('role', 'status');
    const body = document.createElement('div');
    body.className = 'toast-body d-flex align-items-center gap-2';
    body.textContent = message;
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
        await onUndo();
    }, { once: true });
    const modal = document.querySelector('.modal[aria-modal="true"]');
    if (modal) modal.addEventListener('hidden.bs.modal', () => toast.show(), { once: true });
    else toast.show();
}
