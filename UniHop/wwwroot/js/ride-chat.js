(() => {
    const thread = document.getElementById('ride-thread');
    if (!thread) return;
    const ride = Number(thread.dataset.id), url = thread.dataset.base + ride;
    const lines = document.getElementById('chat-lines'), compose = document.getElementById('chat-compose');
    const status = document.getElementById('chat-status');
    const host = () => window.parent === window ? window.UniHopRide : window.parent.UniHopRide;
    let busy = false, again = false, previous;
    async function refresh() {
        if (busy) { again = true; return; }
        busy = true;
        const through = host()?.chatThrough(ride) || 0;
        try {
            const responses = await Promise.all(['messages','calls'].map(s => fetch(url + '/' + s, {cache:'no-store',credentials:'same-origin'})));
            if (!responses.every(r => r.ok && !r.redirected)) throw Error('Could not load this conversation.');
            const [messages,calls] = await Promise.all(responses.map(r => r.json()));
            const events = messages.map(m => ({text:m.content, css:m.mine?'mine':'', at:m.at}));
            for (const c of calls) events.push({text:c.status === 'Ended' ? 'Voice call · ' + Math.floor(c.duration/60) + 'm ' + c.duration%60 + 's' : c.status + ' voice call', at:c.ended || c.started, css:'event'});
            events.sort((a,b) => a.at.localeCompare(b.at));
            const key = JSON.stringify(events);
            if (key !== previous) {
                const scroll = previous == null || lines.scrollHeight-lines.scrollTop-lines.clientHeight < 90;
                previous = key;
                lines.replaceChildren(...events.map(e => {
                    const item=document.createElement('div'), stamp=document.createElement('small');
                    item.className='bubble '+e.css; item.textContent=e.text;
                    const time=new Date(e.at);
                    stamp.textContent=isNaN(time)?e.at:time.toLocaleString('en-MY',{timeZone:'Asia/Kuching'});
                    item.append(stamp); return item;
                }));
                if (!events.length) lines.textContent='Your conversation starts here.';
                if (scroll) lines.scrollTop=lines.scrollHeight;
            }
            status.textContent='';
            if (through) host()?.chatSeen(ride, through);
        } catch { status.textContent='Could not refresh this chat. Retrying…'; }
        finally { busy=false; if (again) { again=false; refresh(); } }
    }
    window.refreshRideTimeline=refresh;
    document.getElementById('chat-call').onclick=() => {
        if (host()) host().startCall(ride, thread.dataset.peer);
        else status.textContent='The call service is still connecting. Try again.';
    };
    compose.onsubmit=async e=>{
        e.preventDefault();const input=compose.elements.message, button=compose.querySelector('button');
        if (!input.value.trim() || button.disabled) return;
        button.disabled=true;
        try {
            const response=await fetch(url+'/send',{method:'POST',credentials:'same-origin',body:new FormData(compose)});
            if (!response.ok || response.redirected) throw Error();
            input.value=''; await refresh();
        } catch { status.textContent='Message could not be sent. Please try again.'; }
        finally { button.disabled=false; }
    };
    refresh();
    setInterval(()=>{if(!document.hidden)refresh();},4000);
})();
