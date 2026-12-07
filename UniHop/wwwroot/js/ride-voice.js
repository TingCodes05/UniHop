'use strict';
window.createUniHopVoice = function (hub, connect, refresh, background) {
    const el=id=>document.getElementById(id), panel=el('ra-call'), audio=el('ra-audio');
    const finished=new Set();
    let active=null, peer=null, stream=null, queued=[], timer, version=0, ringTimer, sound;
    function view(title, message, buttons) {
        panel.hidden=false;el('ra-call-title').textContent=title;el('ra-call-status').textContent=message;
        for (const name of ['answer','decline','mute','end','audio-play','close-call']) el('ra-'+name).hidden=!buttons.includes(name);
    }
    function stopRing(){ clearInterval(ringTimer);clearTimeout(timer); }
    function unlockSound(){
        const Device=window.AudioContext || window.webkitAudioContext;
        if (!Device) return;
        try { sound ||= new Device(); sound.resume().catch(()=>{}); } catch { }
    }
    document.addEventListener('pointerdown',unlockSound,{once:true});
    function chime(){
        if (window.UniHopSmart?.enabled()===false || !sound || sound.state!=='running') return;
        const tone=sound.createOscillator(), volume=sound.createGain();
        tone.frequency.value=635;volume.gain.setValueAtTime(.035,sound.currentTime);
        volume.gain.exponentialRampToValueAtTime(.001,sound.currentTime+.28);
        tone.connect(volume);volume.connect(sound.destination);tone.start();tone.stop(sound.currentTime+.3);
    }
    function reset(text='') {
        version++;stopRing();
        if (active) { finished.add(active.callId); if (finished.size>80) finished.delete(finished.values().next().value); }
        active=null;
        if(peer){peer.onicecandidate=peer.ontrack=peer.onconnectionstatechange=null;peer.close();peer=null;}
        if(stream){stream.getTracks().forEach(t=>t.stop());stream=null;}
        audio.srcObject=null;queued=[];el('ra-mute').textContent='Mute';
        if (text) view('Voice call',text,['close-call']); else panel.hidden=true;
    }
    const valid=(c,r,k)=>c && c===active && c.rideId===r && c.callId===k;
    const invoke=(op,c,...rest)=>hub.invoke(op,c.rideId,c.callId,...rest);
    async function microphone(c){
        if (typeof window.RTCPeerConnection !== 'function') throw Error('This browser does not support voice calls. Open UniHop in a browser with WebRTC support.');
        if (!navigator.mediaDevices?.getUserMedia) throw Error('Use HTTPS or localhost and allow microphone access.');
        const mic=await navigator.mediaDevices.getUserMedia({audio:true,video:false});
        if (c!==active){mic.getTracks().forEach(t=>t.stop());throw Error('Call ended.');}stream=mic;
    }
    async function fail(c,text){
        if(c!==active)return;
        const pendingAnswer=c.state==='answering' && !c.claimRequested;
        const action=pendingAnswer?'Decline':'End';reset(text);
        if(hub?.state==='Connected') {try{await invoke(action,c);}catch{}}
        refresh();
    }
    function makePeer(c){
        const pc=new RTCPeerConnection({iceServers:[{urls:'stun:stun.l.google.com:19302'}]});peer=pc;
        stream.getTracks().forEach(t=>pc.addTrack(t,stream));
        pc.onicecandidate=e=>{if(e.candidate && c===active)invoke('Ice',c,JSON.stringify(e.candidate)).catch(()=>{});};
        pc.ontrack=e=>{if(c!==active)return;audio.srcObject=e.streams[0];audio.play().catch(()=>{if(c===active)el('ra-audio-play').hidden=false;});};
        pc.onconnectionstatechange=()=>{
            if(c!==active)return;
            if(pc.connectionState==='connected'){
                c.state='connected';invoke('Connected',c).catch(()=>{});
                view('Voice call with '+c.name,'Connected',audio.paused?['mute','end','audio-play']:['mute','end']);
            }else if(pc.connectionState==='failed'){fail(c,'Voice connection failed. Please call again.');}
        };
    }
    async function flush(c) {
        while (c===active && peer?.remoteDescription && queued.length) await peer.addIceCandidate(queued.shift());
    }
    function ring(dto) {
        if (!dto || finished.has(dto.callId) || active) return;
        const wait=new Date(dto.expiresUtc).getTime()-Date.now();if(!Number.isFinite(wait)||wait<=0)return;
        active={rideId:dto.rideId,callId:dto.callId,name:dto.senderName,state:'ringing'};version++;
        view('Incoming voice call',dto.senderName+' · Ride request #'+dto.rideId,['answer','decline']);
        background('Incoming UniHop call',dto.senderName,'call-'+dto.callId,()=>{window.focus();panel.scrollIntoView({block:'nearest'});});
        chime();ringTimer=setInterval(chime,2300);
        timer=setTimeout(()=>{if(active?.callId===dto.callId && !active.claimRequested && ['ringing','answering'].includes(active.state)){reset('Missed call.');refresh();}},Math.min(wait+250,31000));
    }
    async function dial(ride,name) {
        if(active){panel.hidden=false;return;}
        const bytes=crypto.getRandomValues(new Uint8Array(16));
        const key=Array.from(bytes,b=>b.toString(16).padStart(2,'0')).join('');
        const c=active={rideId:ride,callId:key,name,state:'preparing',outbound:true};version++;
        view('Calling '+name,'Connecting your microphone…',['end']);
        try {
            await connect();if(c!==active)return;
            await microphone(c);if(c!==active)return;
            c.state='outgoing';view('Calling '+name,'Ringing…',['end']);
            await invoke('Invite',c);
        } catch(e) {if(c===active)reset(e.message || 'Call could not start.');}
    }
    el('ra-answer').onclick=async()=>{
        const c=active;if(c?.state!=='ringing')return;
        clearInterval(ringTimer);c.state='answering';view('Voice call with '+c.name,'Connecting your microphone…',['end']);
        try{
            await connect();if(c!==active)return;await microphone(c);if(c!==active)return;
            makePeer(c);c.claimRequested=true;await invoke('Ready',c);if(c!==active)return;
            clearTimeout(timer);if(c.state==='answering')c.state='connecting';
        }catch(e){await fail(c,e.message||'Could not answer.');}
    };
    async function hang(decline) {
        const c=active;if(!c)return;
        const op=decline || (c.state==='answering'&&!c.claimRequested)?'Decline':'End';
        const notify=c.state!=='preparing';reset();
        try{if(notify){await connect();await invoke(op,c);}}catch{} refresh();
    }
    el('ra-decline').onclick=()=>hang(true);el('ra-end').onclick=()=>hang(false);
    el('ra-mute').onclick=()=>{if(stream){const muted=stream.getAudioTracks().some(t=>t.enabled);stream.getAudioTracks().forEach(t=>t.enabled=!muted);el('ra-mute').textContent=muted?'Unmute':'Mute';}};
    el('ra-audio-play').onclick=()=>audio.play().then(()=>{el('ra-audio-play').hidden=true;}).catch(()=>{});
    el('ra-close-call').onclick=()=>{if(!active)panel.hidden=true;};
    if(hub){
        hub.on('VoiceInvite',ring);
        hub.on('VoiceAnswered',(key,connection)=>{
            if(active?.callId===key && !active.outbound && hub.connectionId!==connection)reset('Call answered on another tab or device.');
        });
        hub.on('VoiceReady',async(r,k)=>{
            const c=active;if(!valid(c,r,k)||c.state!=='outgoing')return;
            c.state='connecting';view('Voice call with '+c.name,'Connecting…',['end']);
            try{makePeer(c);const offer=await peer.createOffer();if(c!==active)return;await peer.setLocalDescription(offer);if(c===active)await invoke('Offer',c,offer.sdp);}
            catch(e){await fail(c,e.message);}
        });
        hub.on('VoiceOffer',async(r,k,sdp)=>{
            const c=active;if(!valid(c,r,k)||c.outbound||!peer)return;
            try{await peer.setRemoteDescription({type:'offer',sdp});await flush(c);if(c!==active)return;const answer=await peer.createAnswer();await peer.setLocalDescription(answer);if(c===active)await invoke('Answer',c,answer.sdp);}
            catch(e){await fail(c,e.message);}
        });
        hub.on('VoiceAnswer',async(r,k,sdp)=>{
            const c=active;if(!valid(c,r,k)||!peer||!c.outbound)return;
            try{await peer.setRemoteDescription({type:'answer',sdp});await flush(c);}catch(e){await fail(c,e.message);}
        });
        hub.on('VoiceIce',async(r,k,json)=>{
            const c=active;if(!valid(c,r,k))return;
            try{const candidate=JSON.parse(json);if(peer?.remoteDescription)await peer.addIceCandidate(candidate);else if(queued.length<150)queued.push(candidate);}catch{}
        });
        hub.on('VoiceFinished',(k,reason)=>{
            if(active?.callId===k)reset(({Missed:'No answer.',Declined:'Call declined.',Cancelled:'Call cancelled.',Ended:'Call ended.',Failed:'Call disconnected.'})[reason]||'Call ended.');
            else {finished.add(k);if(finished.size>80)finished.delete(finished.values().next().value);}
            refresh();
        });
        const disconnected=()=>{if(active && active.state!=='ringing')reset('Call disconnected.');};
        hub.onreconnecting(disconnected);
        hub.onclose(disconnected);
    }
    window.addEventListener('pagehide',()=>{ if(active)reset(); });
    return {dial, get version(){return version;}, snapshot(dto,oldVersion){
        if(version!==oldVersion)return;
        if(dto)ring(dto);else if(active?.state==='ringing') reset();
    }};
};
