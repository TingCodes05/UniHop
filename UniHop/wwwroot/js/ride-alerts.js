(() => {
    'use strict';
    const el = id => document.getElementById(id);
    const root = el('ride-alerts'), toggle = el('ride-alert-toggle');
    if (!root || !toggle) return;
    const feed = root.dataset.feed, token = el('ra-token').querySelector('input').value;
    const inbox = el('ra-inbox'), list = el('ra-items'), status = el('ra-inbox-status');
    const badge = el('ra-count'), toasts = el('ra-toasts'), permission = el('ra-permission');
    const chat = el('ra-chat'), frame = el('ra-chat-frame');
    const key = 'unihop.alerts.' + root.dataset.user;
    let seen = new Set();
    try { seen = new Set(JSON.parse(sessionStorage.getItem(key) || '[]')); } catch { }
    const reads = new Map();
    const hub = window.signalR ? new signalR.HubConnectionBuilder()
        .withUrl(root.dataset.hub).withAutomaticReconnect().build() : null;
    let history = [], showHistory=false;
    const category=el('ra-category'), readAll=el('ra-read-all');
    const group=a=>['Message','MissedCall','LostFoundMessage'].includes(a.kind)?'Messages':
        ['PaymentPending','PaymentPaid','Withdrawal'].includes(a.kind)?'Finance':
        ['Request','Accepted','RequestRemoved','BookingAccepted','BookingRejected','Arrived','Boarded','TripCompleted','ScheduledReminder'].includes(a.kind)?'Rides':'System';
    category.onchange=()=>{listKey='';render(Number(badge.textContent)||0,items);};
    readAll.onclick=async()=>{readAll.disabled=true;try{await post('read-all');await refresh();}catch{status.textContent='Could not mark notifications as read. Please retry.';}finally{readAll.disabled=false;}};
    el('ra-history').onclick=()=>{showHistory=!showHistory;el('ra-history').textContent=showHistory?'Show unread':'Show history';listKey='';render(Number(badge.textContent)||0,items);};
    let items = [], chatId = 0, lastFocus, start, updating = false, rerun = false, signedOut = false, activePage = true;
    let lastPoll = 0, lastAttempt = 0, listKey = '';

    function connect() {
        if (!hub || signedOut) return Promise.reject(Error('Voice service is unavailable. Reopen UniHop and try again.'));
        if (hub.state === 'Connected') return Promise.resolve();
        if (start) return start;
        if (hub.state !== 'Disconnected') return Promise.reject(Error('Reconnecting. Please try again in a moment.'));
        lastAttempt = Date.now();
        start = hub.start().then(() => { if (activePage) refresh(); }).finally(() => { start = null; });
        return start;
    }
    function background(title, detail, tag, open) {
        if (!document.hidden || !('Notification' in window) || Notification.permission !== 'granted') return;
        try {
            const n = new Notification(title, {body: detail, tag: 'unihop-' + root.dataset.user + '-' + tag});
            n.onclick = () => { window.focus(); open(); n.close(); };
        } catch { /* Some mobile browsers only allow notifications sent by a service worker. */ }
    }
    const voice = window.createUniHopVoice(hub, connect, refresh, background);
    function updatePermission() {
        permission.hidden = !('Notification' in window) || Notification.permission !== 'default';
    }
    permission.onclick = async () => {
        try {
            const result = await Notification.requestPermission();
            status.textContent = result === 'granted' ? 'Background alerts enabled.' : 'Alerts will still appear inside UniHop.';
        } catch { status.textContent = 'This browser supports alerts inside UniHop.'; }
        updatePermission();
    };
    function setInbox(open) {
        inbox.hidden = !open;
        toggle.setAttribute('aria-expanded', String(open));
        if (open) { updatePermission(); refresh(); el('ra-close-inbox').focus(); }
    }
    toggle.onclick = () => setInbox(inbox.hidden);
    el('ra-close-inbox').onclick = () => {setInbox(false); toggle.focus();};

    function visibleChat() {
        if (document.hidden || !activePage) return 0;
        if (!chat.hidden) return chatId;
        return Number(el('ride-thread')?.dataset.id) || 0;
    }
    function refreshChat() {
        if (!visibleChat()) return;
        if (!chat.hidden) frame.contentWindow?.refreshRideTimeline?.();
        else window.refreshRideTimeline?.();
    }
    function openChat(id) {
        id = Number(id);
        if (!Number.isSafeInteger(id) || id <= 0) return;
        const same = visibleChat() === id;
        if (!same) {
            if (chat.hidden) lastFocus = document.activeElement;
            chatId = id; chat.hidden = false;
            frame.src = root.dataset.chat + id + '?embedded=true';
            el('ra-chat-close').focus();
        } else refreshChat();
        setInbox(false);
    }
    function closeChat() {
        chat.hidden = true; chatId = 0; frame.removeAttribute('src');
        if (lastFocus?.isConnected) lastFocus.focus();
    }
    el('ra-chat-close').onclick = closeChat;
    document.addEventListener('keydown', e => {
        if (e.key !== 'Escape') return;
        if (!inbox.hidden) {setInbox(false); toggle.focus();}
        else if (!chat.hidden) closeChat();
    });
    function chatThrough(id) {
        if (visibleChat() !== id) return 0;
        return items.reduce((max,a) => a.rideRequestId === id && (a.kind === 'Message' || a.kind === 'MissedCall') ? Math.max(max, a.id) : max, 0);
    }
    async function post(path, data = {}) {
        const body = new URLSearchParams({...data, __RequestVerificationToken: token});
        const r = await fetch(feed + '/' + path, {method:'POST', credentials:'same-origin', body, keepalive:true});
        if (!r.ok || r.redirected) throw Error('Could not update alerts.');
    }
    async function chatSeen(id, through) {
        if (!through || visibleChat() !== id || (reads.get(id) || 0) >= through) return;
        reads.set(id, through);
        try { await post('read-chat/' + id, {through}); refresh(); }
        catch { if (reads.get(id) === through) reads.delete(id); }
    }
    window.openUniHopChat = openChat;
    window.UniHopRide = {openChat, chatThrough, chatSeen, startCall: (id,name) => voice.dial(Number(id),name)};
    const opensRequest = a => a.kind === 'Request' || a.kind === 'Accepted';
    const labels = {Request:'New ride request', RequestRemoved:'Ride request deleted', Accepted:'Ride accepted', Message:'New message', MissedCall:'Missed call', BookingAccepted:'Booking accepted', BookingRejected:'Booking declined', RideCancelled:'Ride cancelled', Arrived:'Driver arrived', Boarded:'Passenger boarded', TripCompleted:'Trip completed', ScheduledReminder:'Scheduled ride reminder', PointsExpiry:'Reward points expiry', PaymentPending:'Payment submitted', PaymentPaid:'Payment confirmed', Withdrawal:'Withdrawal approved', Safety:'In-app SOS alert', LostFoundMessage:'Lost & Found message'};
    function action(a) {
        if(a.rideRequestId<=0){
            post('read/'+a.id).catch(()=>{});
            if(a.kind==='ScheduledReminder')location.assign('/live-trip/'+(-a.rideRequestId));
            else if(a.kind==='DocExpiry')location.assign('/DocumentRenewal');
            else if(a.kind==='PointsExpiry')location.assign('/campus-rewards?tab=expiry');
            else if(a.kind==='LostFoundMessage')location.assign('/lost-found-chat/'+(-a.rideRequestId));
            else if(a.kind==='PaymentPending')location.assign('/m/payments');
            else if(['TripCompleted','PaymentPaid','Withdrawal','Safety'].includes(a.kind))window.UniHopSmart?.show(a);
            else location.assign('/m/bookings/view/'+(-a.rideRequestId));
            return;
        }
        if (opensRequest(a)) {
            const url = new URL(root.dataset.requests, location.href);
            url.searchParams.set('requestId', String(a.rideRequestId));
            url.hash = 'request-' + a.rideRequestId;
            post('read/' + a.id).catch(() => {});
            location.assign(url.href);
        } else openChat(a.rideRequestId);
    }
    function button(label, click) {
        const b = document.createElement('button');
        b.type = 'button'; b.textContent = label; b.onclick = click;
        return b;
    }
    function card(a, toast) {
        const box = document.createElement('div'), title = document.createElement('strong');
        const detail = document.createElement('p'), actions = document.createElement('div');
        box.className = toast ? 'ra-toast' : 'ra-item'; box.dataset.alert = String(a.id);
        title.textContent = (a.kind==='DocExpiry'?'Document renewal':labels[a.kind] || 'Ride update') + ' · ' + a.senderName;
        detail.textContent = a.detail || 'Ride request #' + a.rideRequestId;
        actions.className = 'ra-actions';
        if(a.kind!=='RequestRemoved')actions.append(button(a.rideRequestId<=0?'View details':opensRequest(a)?'View request':'Open chat',()=>action(a)));
        else actions.append(document.createTextNode('Request no longer available.'));
        if(!toast && a.createdUtc)detail.append(document.createElement('br'),document.createTextNode(new Date(a.createdUtc.endsWith('Z')?a.createdUtc:a.createdUtc+'Z').toLocaleString('en-MY',{timeZone:'Asia/Kuching'})));
        if (toast) {
            actions.append(button('Dismiss', () => box.remove()));
        } else if(!a.readUtc) {
            const mark = button('Mark read', async () => {
                mark.disabled = true;
                try { await post('read/' + a.id); refresh(); }
                catch { mark.disabled = false; status.textContent = 'Could not mark this alert as read. Try again.'; }
            });
            actions.append(mark);
        }
        box.append(title,detail,actions); return box;
    }
    function render(count, next) {
        const shown=(showHistory?history:next).filter(a=>category.value==='All'||group(a)===category.value);
        const changed = JSON.stringify(shown);
        badge.textContent = String(count); badge.hidden = count === 0;
        toggle.setAttribute('aria-label', count ? 'Ride alerts, ' + count + ' unread' : 'Ride alerts');
        if (listKey !== changed) {
            listKey = changed;
            list.replaceChildren(...shown.map(a => card(a,false)));
            if (!shown.length) list.textContent = category.value==='All'?'You’re all caught up.':'No notifications in this category.';
        }
        const ids = new Set(next.map(a => String(a.id)));
        for (const box of [...toasts.children]) if (!ids.has(box.dataset.alert)) box.remove();
        document.dispatchEvent(new CustomEvent('unihop:eligible-requests',{detail:next.filter(a=>a.kind==='Request').map(a=>a.rideRequestId)}));
        const unseen = next.filter(a => !seen.has(a.id));
        for (const a of unseen) seen.add(a.id);
        if (unseen.length) {
            seen = new Set([...seen].slice(-400));
            try { sessionStorage.setItem(key, JSON.stringify([...seen])); } catch { }
            window.UniHopSmart?.play(unseen.some(a=>a.kind==='Safety')?'Safety':unseen[0].kind);
            for(const a of unseen.filter(a=>['TripCompleted','PaymentPaid','Withdrawal','Safety'].includes(a.kind)).reverse())window.UniHopSmart?.show(a);
            const popup = unseen.filter(a => !(root.dataset.role==='Passenger'&&a.kind==='TripCompleted') && (opensRequest(a) || visibleChat() !== a.rideRequestId)).slice(0,3);
            for (const a of popup.reverse()) {
                if(a.kind==='Request' && root.dataset.role==='Driver') document.dispatchEvent(new CustomEvent('unihop:request-popup',{detail:a.rideRequestId}));
                const box = card(a,true);
                toasts.prepend(box);
                while (toasts.children.length > 3) toasts.lastElementChild.remove();
                setTimeout(() => box.remove(),12000);
                background(a.kind==='DocExpiry'?'Document renewal':labels[a.kind] || 'Ride update', a.senderName + (a.detail ? ' · ' + a.detail : ''), 'item-' + a.id, () => action(a));
            }
        }
        if (chatThrough(visibleChat())) refreshChat();
    }
    async function refresh() {
        if (signedOut || !activePage) return;
        if (updating) { rerun = true; return; }
        updating = true;
        const before = voice.version;
        lastPoll = Date.now();
        try {
            const r = await fetch(feed, {cache:'no-store', credentials:'same-origin'});
            if (r.redirected || r.status === 401 || r.status === 403) {
                signedOut = true; items = []; render(0,[]); closeChat();
                status.textContent = 'Sign in again to receive ride alerts.';
                if (hub) hub.stop().catch(() => {});
                return;
            }
            if (!r.ok) throw Error();
            const result = await r.json();
            items = result.items; history=result.history||[]; el('ra-message-count').textContent=(result.messageCount||0)+' unread messages'; render(result.count,items); voice.snapshot(result.incoming,before);
            if (status.dataset.network) { status.textContent = ''; delete status.dataset.network; }
        } catch { status.dataset.network = 'offline'; status.textContent = 'Reconnecting to ride alerts…'; }
        finally { updating = false; if (rerun) { rerun = false; refresh(); } }
    }
    if (hub) {
        hub.on('RideAlertsChanged', refresh);
        hub.onreconnected(refresh);
        hub.onclose(() => { if (activePage) refresh(); });
    }
    function resume() {
        activePage = true; refresh();
        if (hub?.state === 'Disconnected') connect().catch(() => {});
    }
    document.addEventListener('visibilitychange', () => { if (!document.hidden) { resume(); refreshChat(); } });
    window.addEventListener('online',resume);
    window.addEventListener('pageshow',e => {if(e.persisted)resume();});
    window.addEventListener('pagehide',() => {activePage = false; if (hub) hub.stop().catch(() => {});});
    setInterval(() => {
        if (signedOut || !activePage) return;
        if (Date.now() - lastPoll > (hub?.state === 'Connected' ? 23000 : 6500)) refresh();
        if (hub?.state === 'Disconnected' && Date.now() - lastAttempt > 8000) connect().catch(() => {});
    },2500);
    updatePermission(); resume();
})();
