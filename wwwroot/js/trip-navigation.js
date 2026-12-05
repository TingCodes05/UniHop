(() => {
    'use strict';
    const root = document.getElementById('trip-navigation');
    if (!root) return;
    const el = id => document.getElementById(id);
    const stage = root.dataset.stage;
    const guiding = stage !== 'overview';
    const pickup = JSON.parse(root.dataset.pickup);
    const destination = JSON.parse(root.dataset.destination);
    const target = stage === 'pickup' ? pickup : destination;
    const targetLabel = stage === 'pickup' ? 'pickup' : 'destination';
    const summary = el('route-summary');
    const nextTurn = el('next-turn');
    const gpsText = el('gps-message');
    const gpsButton = el('nav-gps');
    const retry = el('nav-retry');
    const list = el('nav-steps');
    let map, layer, driverDot, current, route, requestedFrom;
    let steps = [], stepIndex = 0, watchId = null, tracking = false;
    let controller = null, lastRequestAt = 0, active = true;

    const xy = (point, origin) => [
        (point[1] - origin[1]) * 111320 * Math.cos(origin[0] * Math.PI / 180),
        (point[0] - origin[0]) * 111320
    ];
    const distance = (a, b) => Math.hypot(...xy(a, b));
    const metres = d => d >= 1000 ? (d / 1000).toFixed(1) + ' km' : Math.round(d / 5) * 5 + ' m';
    const coordinates = point => point[1] + ',' + point[0];

    function instruction(step) {
        const m = step.maneuver;
        const road = step.name ? ' onto ' + step.name : '';
        const side = m.modifier || 'straight';
        if (m.type === 'arrive') return 'Arrive at the ' + targetLabel;
        if (m.type === 'depart') return step.name ? 'Start on ' + step.name : 'Start driving';
        if (m.type.includes('roundabout') || m.type.includes('rotary'))
            return (m.exit ? 'At the roundabout take exit ' + m.exit : 'Follow the roundabout') + road;
        if (m.type === 'fork') return 'Keep ' + side + road;
        if (m.type === 'merge') return 'Merge ' + side + road;
        if (m.type === 'on ramp' || m.type === 'off ramp') return 'Take the ' + (m.type === 'on ramp' ? 'ramp' : 'exit') + road;
        if (side === 'uturn') return 'Make a U-turn' + road;
        return (side === 'straight' ? 'Continue straight' : 'Turn ' + side) + road;
    }

    // Find progress along the road segments. Raw GPS distance to an intersection can
    // be misleading when the same road curves around it.
    function progress(point) {
        let best = null;
        for (let i = Math.max(0, stepIndex - 1); i < steps.length; i++) {
            const line = steps[i].line;
            let remaining = 0;
            for (let k = line.length - 2; k >= 0; k--) {
                const [x, y] = xy(line[k + 1], line[k]);
                const [px, py] = xy(point, line[k]);
                const length2 = x * x + y * y;
                const t = length2 ? Math.max(0, Math.min(1, (px * x + py * y) / length2)) : 0;
                const off = Math.hypot(px - t * x, py - t * y);
                const length = Math.sqrt(length2);
                if (!best || off < best.off) best = { index: i, off, remaining: remaining + (1 - t) * length };
                remaining += length;
            }
        }
        return best;
    }

    function showProgress(point) {
        if (!guiding || !target || !steps.length) return null;
        const at = progress(point);
        if (!at) return null;
        if (distance(point, target) <= 30) nextTurn.textContent = 'Near the ' + targetLabel;
        else if (at.off <= 75) {
            stepIndex = at.index;
            const upcoming = steps[Math.min(stepIndex + 1, steps.length - 1)];
            nextTurn.textContent = 'In ' + metres(at.remaining) + ' · ' + upcoming.text;
        } else nextTurn.textContent = 'Checking the route from your position…';
        return at;
    }

    function markLocation() {
        if (!map || !current) return;
        if (driverDot) driverDot.setLatLng(current);
        else driverDot = L.circleMarker(current, { radius: 8, color: '#53334e', fillColor: '#df70a3', fillOpacity: 1 })
            .addTo(map).bindTooltip('Your position');
    }

    function drawRoute(fit) {
        if (!map || !route) return;
        if (layer) layer.remove();
        layer = L.geoJSON(route.geometry, { style: { color: '#a23770', weight: 6, opacity: 0.9 } }).addTo(map);
        if (fit) map.fitBounds(layer.getBounds(), { padding: [24, 24], maxZoom: 16 });
    }

    function attachMap() {
        if (!window.L || map || !active) return;
        const points = [pickup, destination].filter(Boolean);
        if (!points.length) { el('trip-map').hidden = true; return; }
        map = L.map('trip-map').setView(points[0], 15);
        L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
            maxZoom: 19, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap contributors</a>'
        }).addTo(map);
        if (pickup) L.marker(pickup).addTo(map).bindTooltip('Pickup');
        if (destination) L.marker(destination).addTo(map).bindTooltip('Destination');
        if (points.length > 1) map.fitBounds(points, { padding: [24, 24], maxZoom: 16 });
        markLocation();
        drawRoute(!current || !guiding);
        if (guiding && current) map.setView(current, 16);
        el('nav-center').hidden = false;
        requestAnimationFrame(() => map.invalidateSize());
    }

    async function directions(from) {
        if (!target || !from || !active) return;
        if (controller) controller.abort();
        const request = new AbortController();
        controller = request;
        requestedFrom = from;
        lastRequestAt = Date.now();
        retry.hidden = true;
        if (!route) summary.textContent = 'Loading driving directions…';
        const timeout = setTimeout(() => request.abort(), 12000);
        try {
            const url = 'https://router.project-osrm.org/route/v1/driving/' + coordinates(from) + ';' + coordinates(target)
                + '?steps=true&overview=full&geometries=geojson';
            const response = await fetch(url, { signal: request.signal });
            if (!response.ok) throw Error('routing');
            const result = await response.json();
            const path = result.routes?.[0];
            if (result.code !== 'Ok' || !path?.geometry?.coordinates?.length) throw Error('no route');
            if (!active || controller !== request) return;
            route = path;
            stepIndex = 0;
            steps = (path.legs?.[0]?.steps || []).filter(s => s.maneuver?.type).map(s => ({
                text: instruction(s), line: (s.geometry?.coordinates || []).map(c => [c[1], c[0]]),
                length: s.distance
            }));
            list.replaceChildren(...steps.map(s => {
                const li = document.createElement('li');
                li.textContent = s.text + (s.length > 0 ? ' · ' + metres(s.length) : '');
                return li;
            }));
            el('nav-directions').hidden = steps.length === 0;
            summary.textContent = metres(path.distance) + ' · about ' + Math.max(1, Math.round(path.duration / 60)) + ' min by road';
            nextTurn.textContent = steps[0]?.text || '';
            if (current) showProgress(current);
            drawRoute(!current || !guiding);
        } catch {
            if (!active || controller !== request) return;
            if (layer) { layer.remove(); layer = null; }
            route = null; steps = []; nextTurn.textContent = '';
            list.replaceChildren(); el('nav-directions').hidden = true;
            summary.textContent = guiding ? 'Driving directions are unavailable. Retry or open the address in Waze.'
                : 'Driving directions are unavailable. Retry when you have a connection.';
            retry.hidden = false;
        } finally {
            clearTimeout(timeout);
            if (controller === request) controller = null;
        }
    }

    function stopGps() {
        tracking = false;
        if (watchId !== null) navigator.geolocation.clearWatch(watchId);
        watchId = null;
        gpsButton.textContent = guiding ? 'Use my location' : 'Show my location';
    }

    function startGps() {
        if (tracking) return;
        if (!navigator.geolocation || window.isSecureContext === false) {
            gpsText.textContent = 'For live location open UniHop over HTTPS or localhost. The saved trip address is shown above.';
            return;
        }
        tracking = true;
        gpsButton.textContent = 'Stop location';
        gpsText.textContent = 'Waiting for location permission…';
        let first = true;
        watchId = navigator.geolocation.watchPosition(position => {
            if (!active || !tracking) return;
            const { latitude, longitude, accuracy } = position.coords;
            if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) return;
            if (accuracy > 200) { gpsText.textContent = 'Waiting for a more accurate location…'; return; }
            current = [latitude, longitude];
            gpsText.textContent = 'Location active · accuracy about ' + Math.round(accuracy) + ' m';
            markLocation();
            if (map && guiding) map.setView(current, 16);
            const state = showProgress(current);
            if (guiding && target) {
                const firstMoved = first && (!requestedFrom || distance(current, requestedFrom) > 35);
                const shouldRetry = (!route || (state && state.off > 75)) && !controller && Date.now() - lastRequestAt >= 30000;
                if (firstMoved || shouldRetry) directions(current);
            }
            first = false;
        }, error => {
            if (!active || !tracking) return;
            gpsText.textContent = error.code === 1 ? 'Location permission is off. You can still view the trip route or open directions on your phone.'
                : 'Live location is unavailable. You can retry or use the saved trip route.';
            stopGps();
        }, { enableHighAccuracy: true, maximumAge: 3000, timeout: 15000 });
    }

    gpsButton.addEventListener('click', () => {
        if (tracking) { stopGps(); gpsText.textContent = 'Location stopped.'; }
        else startGps();
    });
    el('nav-center').addEventListener('click', () => {
        if (!map) return;
        if (current) map.setView(current, 16);
        else if (layer) map.fitBounds(layer.getBounds(), { padding: [24, 24] });
        else if (target) map.setView(target, 15);
    });
    retry.addEventListener('click', () => directions(guiding && current ? current : (stage === 'pickup' ? null : pickup)));
    const library = el('trip-map-library');
    function mapUnavailable() {
        if (map || !active) return;
        el('trip-map').hidden = true;
        el('map-message').textContent = 'The map display could not load. The trip addresses and available directions are shown here.';
    }
    library.addEventListener('load', () => { el('trip-map').hidden = false; el('map-message').textContent = ''; attachMap(); });
    library.addEventListener('error', mapUnavailable);
    if (window.L) attachMap();
    else setTimeout(mapUnavailable, 9000);
    if (!target) summary.textContent = 'A map pin is unavailable for this saved address.' + (guiding ? ' Use the address search in Waze.' : '');
    else if (stage !== 'pickup' && pickup) directions(pickup);
    else if (stage !== 'pickup') summary.textContent = 'The pickup pin is unavailable.' + (guiding ? ' Using your location when available.' : '');
    if (stage === 'destination') startGps();
    window.addEventListener('pagehide', () => { active = false; stopGps(); controller?.abort(); });
    window.addEventListener('pageshow', event => { if (event.persisted) window.location.reload(); });
})();
