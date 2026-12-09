(() => {
  'use strict';
  const root = document.getElementById('p9-payments');
  if (!root) return;
  for (const image of root.querySelectorAll('[data-p9-proof]')) {
    const fail = () => {
      image.hidden = true;
      const note = image.parentElement.querySelector('.p9-proof-error');
      if (note) note.hidden = false;
    };
    image.addEventListener('error', fail);
    if (image.complete && image.naturalWidth === 0) fail();
  }
  const dialog = document.getElementById('p9-confirm');
  if (!dialog || typeof dialog.showModal !== 'function') return; // Native confirm remains active.
  const verified = document.getElementById('p9-verified');
  const confirmButton = document.getElementById('p9-submit');
  const cancelButton = document.getElementById('p9-cancel');
  const forms = [...root.querySelectorAll('.p9-confirm-form')];
  let selected = null;
  let approved = null;
  let submitting = false;
  for (const form of forms) {
    form.dataset.enhanced = 'true';
    form.addEventListener('submit', event => {
      if (submitting) { event.preventDefault(); return; }
      if (approved === form) {
        submitting = true;
        for (const f of forms) f.querySelector('button[type=submit]').disabled = true;
        return; // Existing antiforgery-protected POST, normal redirect and server validation.
      }
      event.preventDefault();
      if (dialog.open) return;
      selected = form;
      document.getElementById('p9-confirm-summary').textContent = `${form.dataset.booking} · ${form.dataset.method}`;
      document.getElementById('p9-confirm-amount').textContent = form.dataset.amount;
      document.getElementById('p9-confirm-message').textContent = form.dataset.message;
      verified.checked = false;
      confirmButton.disabled = true;
      dialog.showModal();
    });
  }
  verified.addEventListener('change', () => { confirmButton.disabled = !verified.checked; });
  cancelButton.addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', () => { selected = null; verified.checked = false; confirmButton.disabled = true; });
  confirmButton.addEventListener('click', () => {
    if (!selected || !verified.checked || submitting) return;
    const form = selected;
    approved = form;
    confirmButton.disabled = true;
    dialog.close();
    form.requestSubmit();
  });
  window.addEventListener('pageshow', event => {
    if (!event.persisted) return;
    submitting = false;
    approved = null;
    selected = null;
    if (dialog.open) dialog.close();
    for (const form of forms) form.querySelector('button[type=submit]').disabled = false;
  });
})();
