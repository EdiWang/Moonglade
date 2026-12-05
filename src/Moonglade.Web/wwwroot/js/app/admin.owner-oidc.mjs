const verifyDialog = document.getElementById('verifyOidcChangeModal');
const deleteDialog = document.getElementById('deleteOidcProviderModal');
const credential = verifyDialog.querySelector('.modal-body input');
const confirm = verifyDialog.querySelector('button[type="submit"]');
const modal = bootstrap.Modal.getOrCreateInstance(verifyDialog);
let opener;

for (const action of document.querySelectorAll('[data-oidc-verify]')) {
    const form = action.form;
    form.addEventListener('submit', event => {
        if (credential.form === form) return;

        event.preventDefault();
        opener = action;
        credential.setAttribute('form', form.id);
        confirm.setAttribute('form', form.id);
        confirm.textContent = action.textContent;
        modal.show(action);
    });
}

verifyDialog.addEventListener('shown.bs.modal', () => credential.focus());
verifyDialog.addEventListener('hide.bs.modal', () => {
    credential.value = '';
    credential.removeAttribute('form');
    confirm.removeAttribute('form');
});
verifyDialog.addEventListener('hidden.bs.modal', () => opener?.focus());

const deleteFields = deleteDialog.querySelectorAll('.modal-body input');
deleteDialog.addEventListener('shown.bs.modal', () => deleteFields[0].focus());
deleteDialog.addEventListener('hidden.bs.modal', () => {
    for (const field of deleteFields) field.value = '';
});
