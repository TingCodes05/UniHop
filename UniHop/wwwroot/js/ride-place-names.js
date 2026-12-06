(() => {
    const nodes = Array.from(document.querySelectorAll('[data-ride-pin]'));
    if (!nodes.length) return;
    const url = document.currentScript.dataset.url;
    const groups = new Map(), queued = new Set(), queue = [];
    let running = false;
    for (const node of nodes) {
        const pin = node.dataset.ridePin;
        if (!groups.has(pin)) groups.set(pin,[]);
        groups.get(pin).push(node);
    }
    async function load() {
        if (running) return;
        running = true;
        while (queue.length) {
            const pin = queue.shift(), query = new URL(url,location.href);
            query.searchParams.set('pin',pin);
            try {
                const response = await fetch(query, {credentials:'same-origin'});
                if (!response.ok || response.redirected) continue;
                const {name} = await response.json();
                if (name) {
                    for (const node of groups.get(pin)) node.textContent = name;
                    groups.delete(pin);
                }
            } catch { /* Keep the selected pin available when a name cannot be loaded. */ }
            finally { queued.delete(pin); }
        }
        running = false;
    }
    function enqueue(node) {
        const pin = node.dataset.ridePin;
        if (!groups.has(pin) || queued.has(pin)) return;
        queued.add(pin); queue.push(pin); load();
    }
    if ('IntersectionObserver' in window) {
        const observer = new IntersectionObserver(entries => {
            for (const e of entries) if (e.isIntersecting) { observer.unobserve(e.target); enqueue(e.target); }
        });
        nodes.forEach(n => observer.observe(n));
    } else nodes.forEach(enqueue);
    window.addEventListener('online', () => nodes.filter(n => n.getClientRects().length).forEach(enqueue));
})();
