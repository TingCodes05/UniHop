(() => {
    const root = document.querySelector('.p11-centre');
    if (!root) return;
    root.querySelectorAll('[data-p11-photo]').forEach(img => {
        const sync = () => { img.hidden = !img.naturalWidth; };
        img.addEventListener('load', sync); img.addEventListener('error', () => { img.hidden = true; });
        if (img.complete) sync();
    });
    root.querySelectorAll('[data-p11-confirm]').forEach(form => form.addEventListener('submit', e => {
        if (!window.confirm(form.dataset.p11Confirm)) e.preventDefault();
    }, true));
    root.querySelectorAll('[data-p11-chat]').forEach(btn => btn.addEventListener('click', () => {
        if (typeof window.openUniHopChat === 'function') window.openUniHopChat(Number(btn.dataset.p11Chat));
        else window.alert('Chat is temporarily unavailable. Open Live Trip Centre to try again.');
    }));
    const filters = root.querySelector('.p11-filters');
    filters?.addEventListener('submit', e => {
        const from = filters.elements.from, to = filters.elements.to;
        to.setCustomValidity('');
        if (from.value && to.value && from.value > to.value) { e.preventDefault(); to.setCustomValidity('End date must be on or after the start date.'); to.reportValidity(); }
    });
    filters?.elements.to.addEventListener('input', () => filters.elements.to.setCustomValidity(''));
    filters?.elements.from.addEventListener('input', () => filters.elements.to.setCustomValidity(''));
})();
