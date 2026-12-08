(() => {
  const menu = document.querySelector('.phase-menu-toggle');
  const setMenu = open => {
    document.body.classList.toggle('phase-menu-open', open);
    menu?.setAttribute('aria-expanded', String(open));
  };
  menu?.addEventListener('click', () => setMenu(menu.getAttribute('aria-expanded') !== 'true'));
  document.addEventListener('keydown', e => { if (e.key === 'Escape') setMenu(false); });
  document.querySelector('[data-phase-alerts]')?.addEventListener('click', () => document.getElementById('ride-alert-toggle')?.click());
  document.querySelectorAll('.phase-accept').forEach(form => {
    const button = form.querySelector('button[type=submit]');
    form.addEventListener('submit', () => { if (button) { button.disabled = true; button.textContent = 'Accepting…'; } });
    window.addEventListener('pageshow', () => { if (button) { button.disabled = false; button.textContent = 'Accept request'; } });
  });
})();
