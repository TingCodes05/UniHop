/* UniHop Google Maps + Current Location (ASP.NET Core MVC)
 * Browser-only geolocation. Does not store or send coordinates to UniHop server.
 * Embedded Google Maps requires a referrer-restricted Maps JavaScript API key.
 */
(() => {
  'use strict';
  let googlePromise;

  const byId = id => document.getElementById(id);
  const coordString = p => `${p.lat.toFixed(6)}, ${p.lng.toFixed(6)}`;
  const validPoint = p => p && Number.isFinite(p.lat) && Number.isFinite(p.lng);

  function getPosition() {
    return new Promise((resolve, reject) => {
      if (!window.isSecureContext) {
        reject(new Error('Location requires HTTPS or localhost. Open the HTTPS UniHop address.'));
        return;
      }
      if (!navigator.geolocation) {
        reject(new Error('This browser does not support current location.'));
        return;
      }
      navigator.geolocation.getCurrentPosition(
        pos => resolve({ lat: pos.coords.latitude, lng: pos.coords.longitude, accuracy: pos.coords.accuracy }),
        err => {
          const messages = {
            1: 'Location permission denied. Allow Location for this website in your browser and Windows settings.',
            2: 'Location is unavailable. Check device Location Services, Wi-Fi and internet connection.',
            3: 'Location timed out. Try again or use a phone with GPS.'
          };
          reject(new Error(messages[err.code] || 'Unable to obtain current location.'));
        },
        { enableHighAccuracy: true, timeout: 15000, maximumAge: 10000 }
      );
    });
  }

  async function loadGoogleMaps() {
    if (window.google && window.google.maps) return window.google.maps;
    if (googlePromise) return googlePromise;
    googlePromise = (async () => {
      const res = await fetch('/CampusMap/Config', { cache: 'no-store', credentials: 'same-origin' });
      if (!res.ok) throw new Error('Unable to load UniHop Google Maps settings.');
      const config = await res.json();
      const key = String(config.apiKey || '').trim();
      if (!key || key.startsWith('PASTE_') || key.startsWith('YOUR_')) {
        throw new Error('Google Maps API Key is not configured.');
      }
      return new Promise((resolve, reject) => {
        const callback = '__unihopGoogleMapReady';
        const timer = setTimeout(() => {
          delete window[callback];
          reject(new Error('Google Maps did not load. Check your API key, billing, internet and API restrictions.'));
        }, 20000);
        window[callback] = () => {
          clearTimeout(timer);
          delete window[callback];
          resolve(window.google.maps);
        };
        const script = document.createElement('script');
        script.async = true;
        script.defer = true;
        script.src = `https://maps.googleapis.com/maps/api/js?key=${encodeURIComponent(key)}&v=weekly&callback=${callback}`;
        script.onerror = () => {
          clearTimeout(timer);
          delete window[callback];
          reject(new Error('Unable to load Google Maps API. Check your connection and API key.'));
        };
        document.head.appendChild(script);
      });
    })();
    googlePromise.catch(() => { googlePromise = undefined; });
    return googlePromise;
  }

  async function formatAddress(point) {
    try {
      await loadGoogleMaps();
      const geocoder = new google.maps.Geocoder();
      const result = await geocoder.geocode({ location: { lat: point.lat, lng: point.lng } });
      return result.results && result.results[0] && result.results[0].formatted_address
        ? result.results[0].formatted_address
        : coordString(point);
    } catch {
      return coordString(point);
    }
  }

  function googleMapsUrlFromTexts(origin, target, start, end) {
    const from = String(origin || '').trim();
    const to = String(target || '').trim();
    if (from && to) {
      return `https://www.google.com/maps/dir/?api=1&origin=${encodeURIComponent(from)}&destination=${encodeURIComponent(to)}&travelmode=driving`;
    }
    const query = from || to;
    if (query) return `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(query)}`;
    return googleMapsUrl(start, end);
  }

  function googleMapsUrl(start, end) {
    if (validPoint(start) && validPoint(end)) {
      return `https://www.google.com/maps/dir/?api=1&origin=${encodeURIComponent(coordString(start))}&destination=${encodeURIComponent(coordString(end))}&travelmode=driving`;
    }
    const p = validPoint(start) ? start : end;
    return validPoint(p)
      ? `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(coordString(p))}`
      : 'https://www.google.com/maps';
  }

  function showFieldStatus(input, msg, isError) {
    let el = input.parentElement.querySelector('.uh-field-location-status');
    if (!el) {
      el = document.createElement('small');
      el.className = 'uh-field-location-status';
      el.style.cssText = 'display:block;margin-top:5px;font-size:12px;line-height:1.4;';
      input.parentElement.appendChild(el);
    }
    el.style.color = isError ? '#b23535' : '#35618c';
    el.textContent = msg;
  }

  function initForms() {
    // These forms already manage their own OpenStreetMap pins and place names.
    if (document.querySelector('[data-ride-search-map], [data-request-map], [data-free-map-target]')) return;
    // /m/rides/create: Origin, Destination
    // /m/bookings/create: PickupPoint
    // /Home/Explore: origin, destination
    const selector = 'input[name="Origin"],input[name="PickupPoint"],input[name="Destination"],input[name="origin"],input[name="destination"]';
    const fields = [...document.querySelectorAll(selector)].filter(e => !e.readOnly && !e.disabled && e.type === 'text');
    if (!fields.length) return;

    // Preserve non-sensitive ride/search form values during map selection.
    try {
      const saved = JSON.parse(sessionStorage.getItem('unihop-map-form-draft') || 'null');
      if (saved && saved.returnPath === window.location.pathname + window.location.search) {
        for (const [name, value] of Object.entries(saved.values || {})) {
          if (!/^(VehicleId|Origin|Destination|Departure|SeatsOffered|EstimatedTripCost|Notes|RideOfferId|Seats|PickupPoint|origin|destination|date)$/i.test(name)) continue;
          const f = document.querySelector(`[name="${name}"]`);
          if (f && !f.disabled && !f.readOnly && typeof value === 'string') f.value = value;
        }
        sessionStorage.removeItem('unihop-map-form-draft');
      }
    } catch { /* ignore invalid draft */ }

    let pending;
    try { pending = JSON.parse(sessionStorage.getItem('unihop-map-pending') || 'null'); } catch { /* ignore malformed storage */ }
    if (pending && pending.returnPath === window.location.pathname + window.location.search) {
      const field = fields.find(e => e.name === pending.field);
      if (field && pending.value) {
        field.value = pending.value.slice(0, 110);
        field.dispatchEvent(new Event('input', { bubbles: true }));
        showFieldStatus(field, 'Selected location has been filled from the map.', false);
      }
      sessionStorage.removeItem('unihop-map-pending');
    }

    for (const input of fields) {
      const fieldName = input.name;
      // Ride offer form uses its own OpenStreetMap modal for both fields.
      // Leave Google Map links and the outside GPS button on other forms only.
      if ((document.getElementById('unihopFreeMapDialog') &&
          (fieldName === 'Origin' || fieldName === 'Destination')) ||
          (document.getElementById('rideRequestMapDialog') &&
          (fieldName === 'origin' || fieldName === 'destination'))) continue;
      const wrapper = document.createElement('div');
      wrapper.style.cssText = 'display:flex;flex-wrap:wrap;gap:8px;margin-top:8px;';
      const link = document.createElement('a');
      link.href = '/CampusMap';
      link.textContent = 'Choose on Google Map';
      link.style.cssText = 'padding:8px 10px;border:1px solid #bbd4ef;border-radius:9px;background:#f3f8ff;color:#1c5fa7;font-size:12px;font-weight:700;text-decoration:none;';
      link.addEventListener('click', () => {
        const draft = {};
        const allowed = /^(VehicleId|Origin|Destination|Departure|SeatsOffered|EstimatedTripCost|Notes|RideOfferId|Seats|PickupPoint|origin|destination|date)$/i;
        document.querySelectorAll('form input[name],form select[name],form textarea[name]').forEach(f => {
          if (allowed.test(f.name) && typeof f.value === 'string') draft[f.name] = f.value;
        });
        sessionStorage.setItem('unihop-map-form-draft', JSON.stringify({
          returnPath: window.location.pathname + window.location.search, values: draft
        }));
        sessionStorage.setItem('unihop-map-return', JSON.stringify({
          returnPath: window.location.pathname + window.location.search,
          field: fieldName
        }));
      });
      wrapper.appendChild(link);
      if (fieldName === 'Origin' || fieldName === 'PickupPoint' || fieldName === 'origin') {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.textContent = 'Current Location';
        btn.style.cssText = 'padding:8px 10px;border:0;border-radius:9px;background:#226bc3;color:#fff;font-size:12px;font-weight:700;cursor:pointer;';
        btn.addEventListener('click', async () => {
          btn.disabled = true;
          btn.textContent = 'Locating...';
          showFieldStatus(input, 'Requesting browser location permission...', false);
          try {
            const point = await getPosition();
            const address = await formatAddress(point);
            // Keep original database string limit (110 characters).
            input.value = address.slice(0, 110);
            input.dispatchEvent(new Event('input', { bubbles: true }));
            showFieldStatus(input, `Current position selected (accuracy about ${Math.round(point.accuracy)} m).`, false);
          } catch (error) {
            showFieldStatus(input, error.message, true);
          } finally {
            btn.disabled = false;
            btn.textContent = 'Current Location';
          }
        });
        wrapper.appendChild(btn);
      }
      input.parentElement.appendChild(wrapper);
    }
  }

  function initMapPage() {
    if (!byId('uh-map-app')) return;
    const status = byId('uh-map-status');
    const setupMessage = byId('uh-map-setup');
    const pickupInput = byId('uh-pickup');
    const destinationInput = byId('uh-destination');
    const applyBtn = byId('uh-apply-to-form');
    const openLink = byId('uh-open-google');
    const findRides = byId('uh-search-rides');
    let mode = 'pickup';
    let pickup = null;
    let destination = null;
    let map = null;
    let pickupMarker = null;
    let destMarker = null;
    let autocompleteReady = false;

    const savedReturn = (() => {
      try { return JSON.parse(sessionStorage.getItem('unihop-map-return') || 'null'); } catch { return null; }
    })();
    if (savedReturn && /^\/(?!\/)/.test(savedReturn.returnPath) && /^(Origin|Destination|PickupPoint|origin|destination)$/.test(savedReturn.field)) {
      applyBtn.hidden = false;
      applyBtn.textContent = `Use location in ${savedReturn.field} field`;
      mode = /Destination|destination/.test(savedReturn.field) ? 'destination' : 'pickup';
    }

    const setStatus = (msg, isError = false) => { status.textContent = msg; status.style.color = isError ? '#b23535' : '#426587'; };
    function syncControls() {
      byId('uh-pickup-mode').setAttribute('aria-pressed', String(mode === 'pickup'));
      byId('uh-destination-mode').setAttribute('aria-pressed', String(mode === 'destination'));
      openLink.href = googleMapsUrlFromTexts(pickupInput.value, destinationInput.value, pickup, destination);
      if (pickupInput.value) {
        const query = new URLSearchParams({ origin: pickupInput.value });
        if (destinationInput.value) query.set('destination', destinationInput.value);
        findRides.href = `/Home/Explore?${query.toString()}`;
      }
    }
    // Manual entry works without an API key; automatic suggestions need Places API (New).
    // The requested predictions are country-filtered to Malaysia and have a short debounce.
    // A separate session token is kept for each input for Google's session billing rules.
    function attachAutocomplete(type, input) {
      const list = byId(type === 'pickup' ? 'uh-pickup-suggestions' : 'uh-destination-suggestions');
      let latest = 0;
      let debounce;
      let sessionToken = null;
      let api = null;
      const hide = () => { list.hidden = true; list.replaceChildren(); };
      const hint = text => {
        list.replaceChildren();
        const message = document.createElement('div');
        message.className = 'uh-map-hint';
        message.textContent = text;
        list.appendChild(message);
        list.hidden = false;
      };
      const clearOldPoint = () => {
        if (type === 'pickup') {
          pickup = null;
          if (pickupMarker) { pickupMarker.setMap(null); pickupMarker = null; }
        } else {
          destination = null;
          if (destMarker) { destMarker.setMap(null); destMarker = null; }
        }
      };
      input.addEventListener('input', () => {
        clearTimeout(debounce);
        ++latest;
        clearOldPoint();
        syncControls();
        const query = input.value.trim();
        if (!query) { hide(); return; }
        if (!autocompleteReady) { hide(); return; }
        if (query.length < 2) { hint('Type at least 2 characters for suggestions.'); return; }
        debounce = setTimeout(async () => {
          const requestId = ++latest;
          hint('Searching for places...');
          try {
            if (!api) api = await google.maps.importLibrary('places');
            if (!sessionToken) sessionToken = new api.AutocompleteSessionToken();
            const request = {
              input: query,
              sessionToken,
              includedRegionCodes: ['my'],
            };
            if (map?.getBounds()) request.locationBias = map.getBounds();
            const { suggestions } = await api.AutocompleteSuggestion.fetchAutocompleteSuggestions(request);
            if (requestId !== latest || input.value.trim() !== query) return;
            list.replaceChildren();
            const predictions = (suggestions || []).map(x => x.placePrediction).filter(Boolean);
            if (!predictions.length) { hint('No matching places. You can still type an address manually.'); return; }
            for (const prediction of predictions.slice(0, 6)) {
              const button = document.createElement('button');
              button.type = 'button';
              button.setAttribute('role', 'option');
              button.textContent = prediction.text.toString();
              button.addEventListener('click', async () => {
                ++latest;
                hide();
                setStatus('Loading selected place...');
                try {
                  const place = prediction.toPlace();
                  await place.fetchFields({ fields: ['formattedAddress', 'location', 'displayName'] });
                  const loc = place.location;
                  if (!loc) throw new Error('Google returned no coordinates for this place.');
                  const point = { lat: typeof loc.lat === 'function' ? loc.lat() : loc.lat,
                                  lng: typeof loc.lng === 'function' ? loc.lng() : loc.lng };
                  const address = String(place.formattedAddress || place.displayName || prediction.text.toString());
                  await chooseSearchedPlace(type, point, address);
                  sessionToken = null; // New autocomplete session for the next selection.
                } catch (e) {
                  setStatus(`Unable to select place: ${e.message}`, true);
                }
              });
              list.appendChild(button);
            }
            list.hidden = false;
          } catch (e) {
            if (requestId !== latest) return;
            hide();
            setStatus('Google Places suggestions are unavailable. Check Places API (New), billing and API key. You can still type a place and use Open Google Maps.', true);
          }
        }, 400);
      });
      input.addEventListener('keydown', e => {
        if (e.key === 'Escape') hide();
        if (e.key === 'Enter') {
          // No form submission: use Google Maps search when no suggestion was picked.
          e.preventDefault();
          const first = list.querySelector('button');
          if (first) first.click();
          else if (input.value.trim()) {
            window.open(googleMapsUrlFromTexts(input.value, '', null, null), '_blank', 'noopener,noreferrer');
            hide();
          }
        }
      });
      document.addEventListener('click', e => {
        if (e.target !== input && !list.contains(e.target)) hide();
      });
    }
    function selectSearchedPointMarker(type, point, address) {
      if (type === 'pickup') { pickup = point; pickupInput.value = address.slice(0, 110); }
      else { destination = point; destinationInput.value = address.slice(0, 110); }
      renderMarker(type);
      syncControls();
    }
    async function chooseSearchedPlace(type, point, address) {
      if (!validPoint(point)) throw new Error('Invalid location coordinates.');
      selectSearchedPointMarker(type, point, address);
      setStatus(`${type === 'pickup' ? 'Pickup' : 'Destination'} selected: ${address}`);
    }
    // Bind both inputs before map loading: manual typing always remains available.
    attachAutocomplete('pickup', pickupInput);
    attachAutocomplete('destination', destinationInput);

    function renderMarker(type) {
      if (!map || !window.google?.maps) return;
      const point = type === 'pickup' ? pickup : destination;
      if (!validPoint(point)) return;
      const marker = type === 'pickup' ? pickupMarker : destMarker;
      if (marker) marker.setMap(null);
      const newMarker = new google.maps.Marker({
        map, position: { lat: point.lat, lng: point.lng },
        title: type === 'pickup' ? 'Pickup' : 'Destination',
        label: type === 'pickup' ? 'P' : 'D'
      });
      if (type === 'pickup') pickupMarker = newMarker;
      else destMarker = newMarker;
      map.panTo({ lat: point.lat, lng: point.lng });
      map.setZoom(15);
    }
    async function choosePoint(type, point, fromGps = false) {
      const input = type === 'pickup' ? pickupInput : destinationInput;
      if (type === 'pickup') pickup = point;
      else destination = point;
      input.value = coordString(point);
      renderMarker(type);
      syncControls();
      const address = await formatAddress(point);
      // Coordinates are already available even if address lookup fails.
      input.value = address;
      syncControls();
      setStatus(fromGps
        ? `Current location found. Estimated accuracy: ${Math.round(point.accuracy)} m. You can select the destination on the map.`
        : `${type === 'pickup' ? 'Pickup' : 'Destination'} selected. You can change it by clicking the map.`);
    }
    byId('uh-current-location').addEventListener('click', async () => {
      const btn = byId('uh-current-location');
      btn.disabled = true;
      setStatus('Finding your location... Allow browser location access if prompted.');
      try {
        const point = await getPosition();
        mode = 'pickup';
        await choosePoint('pickup', point, true);
      } catch (error) {
        setStatus(error.message, true);
      } finally { btn.disabled = false; }
    });
    byId('uh-pickup-mode').addEventListener('click', () => { mode = 'pickup'; syncControls(); setStatus('Click a point on the map to select pickup.'); });
    byId('uh-destination-mode').addEventListener('click', () => { mode = 'destination'; syncControls(); setStatus('Click a point on the map to select destination.'); });
    applyBtn.addEventListener('click', () => {
      if (!savedReturn || !/^\/(?!\/)/.test(savedReturn.returnPath)) return;
      const selected = /Destination|destination/.test(savedReturn.field) ? destinationInput.value : pickupInput.value;
      if (!selected) { setStatus('Please select a location on the map first.', true); return; }
      sessionStorage.setItem('unihop-map-pending', JSON.stringify({
        returnPath: savedReturn.returnPath, field: savedReturn.field, value: selected
      }));
      sessionStorage.removeItem('unihop-map-return');
      window.location.assign(savedReturn.returnPath);
    });
    syncControls();

    // The location button works without a key; only embedded Google map needs it.
    loadGoogleMaps().then(() => {
      map = new google.maps.Map(byId('uh-google-map'), {
        center: { lat: 5.98, lng: 116.07 }, // Initial demo camera, NOT inferred user location.
        zoom: 12,
        mapTypeControl: false,
        streetViewControl: false,
        fullscreenControl: true
      });
      map.addListener('click', evt => {
        if (!evt.latLng) return;
        choosePoint(mode, { lat: evt.latLng.lat(), lng: evt.latLng.lng() });
      });
      if (pickup) renderMarker('pickup');
      if (destination) renderMarker('destination');
      // Place Autocomplete is optional: map remains usable if Places API is disabled.
      google.maps.importLibrary('places').then(() => {
        autocompleteReady = true;
      }).catch(() => {
        setStatus('Map is working, but suggestions need Places API (New). You can still type or click a point on the map.');
      });
      setupMessage.hidden = true;
    }).catch(err => {
      setupMessage.hidden = false;
      byId('uh-google-map').innerHTML = '<div style="display:flex;align-items:center;justify-content:center;height:100%;color:#5c7796;text-align:center;padding:25px;">Embedded Google Maps requires an API key.<br>Current Location and Open Google Maps still work.</div>';
      setStatus(err.message + ' You can still use Current Location.', false);
    });
  }

  document.addEventListener('DOMContentLoaded', () => { initForms(); initMapPage(); });
})();
