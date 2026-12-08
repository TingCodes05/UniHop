'use strict';
window.createUniHopVoice = function (hub, connect, refresh, background) {
    const el=id=>document.getElementById(id), panel=el('ra-call'), audio=el('ra-audio');
    const finished=new Set();
    let active=null, peer=null, stream=null, queued=[], timer, version=0, sound, ringtoneBuffer, ringSource, testTimer;
    const testButton=el('ra-test-ringtone'), enableButton=el('ra-enable-ringtone');
    const soundKey='unihop.sound.'+(el('ride-alerts')?.dataset.user||'guest');
    const soundEnabled=()=>{try{return localStorage.getItem(soundKey)!=='off';}catch{return true;}};
    function view(title, message, buttons) {
        panel.hidden=false;el('ra-call-title').textContent=title;el('ra-call-status').textContent=message;
        for (const name of ['answer','decline','mute','end','audio-play','close-call']) el('ra-'+name).hidden=!buttons.includes(name);
    }
    // A repeating, original double-ring cadence. No downloaded audio or microphone needed.
    function stopAudio(){
        if(ringSource){try{ringSource.stop();}catch{} ringSource.disconnect();ringSource=null;}
    }
    function stopTest(){
        clearTimeout(testTimer);testTimer=null;
        if(testButton)testButton.textContent='Test ringtone';
        if(active?.state!=='ringing')stopAudio();
    }
    function updateRingtoneButton(){
        if(enableButton)enableButton.hidden=active?.state!=='ringing'||(soundEnabled()&&sound?.state==='running'&&!!ringSource);
    }
    function stopRing(){clearTimeout(timer);stopTest();stopAudio();if(enableButton)enableButton.hidden=true;}
    function buildRingtone(){
        const rate=sound.sampleRate, length=Math.round(rate*2.4), buffer=sound.createBuffer(1,length,rate), data=buffer.getChannelData(0);
        // Two bright, gently pulsing 0.46 s rings, followed by a quiet interval.
        for(const start of [0,0.64]){
            const offset=Math.round(start*rate), n=Math.round(.46*rate);
            for(let i=0;i<n&&offset+i<length;i++){
                const t=i/rate, envelope=Math.min(1,t/.025,Math.max(0,(.46-t)/.06));
                const pulse=.74+.26*Math.cos(2*Math.PI*15*t);
                data[offset+i]=.19*envelope*pulse*(.58*Math.sin(2*Math.PI*880*t)+.32*Math.sin(2*Math.PI*1174.66*t)+.10*Math.sin(2*Math.PI*1760*t));
            }
        }
        return buffer;
    }
    function syncRing(){
        const wanted=active?.state==='ringing'||!!testTimer;
        if(!wanted||!soundEnabled()||sound?.state!=='running'){stopAudio();updateRingtoneButton();return;}
        if(!ringSource){
            try{ringtoneBuffer ||= buildRingtone();const source=sound.createBufferSource();source.buffer=ringtoneBuffer;source.loop=true;source.connect(sound.destination);source.start();ringSource=source;}catch{stopAudio();}
        }
        updateRingtoneButton();
    }
    function unlockSound(){
        if(!soundEnabled()){syncRing();return;}
        const Device=window.AudioContext||window.webkitAudioContext;
        if(!Device){updateRingtoneButton();return;}
        try{
            if(!sound){sound=new Device();sound.addEventListener('statechange',syncRing);}
            if(sound.state==='running')syncRing();else sound.resume().then(syncRing).catch(updateRingtoneButton);
        }catch{updateRingtoneButton();}
    }
    function enableSound(){
        try{localStorage.setItem(soundKey,'on');}catch{}
        document.querySelectorAll('[data-smart-sound-toggle]').forEach(x=>x.checked=true);
        unlockSound();
    }
    // Retry on each user gesture, not only the first (autoplay restrictions vary).
    document.addEventListener('pointerdown',unlockSound);
    document.addEventListener('keydown',unlockSound);
    const frame=el('ra-chat-frame');
    frame?.addEventListener('load',()=>{try{frame.contentDocument?.addEventListener('pointerdown',unlockSound);frame.contentDocument?.addEventListener('keydown',unlockSound);}catch{}});
    document.addEventListener('change',e=>{if(e.target.matches?.('[data-smart-sound-toggle]')){if(!soundEnabled())stopTest();syncRing();}});
    window.addEventListener('storage',e=>{if(e.key===soundKey||e.key===null){if(!soundEnabled())stopTest();syncRing();}});
    if(enableButton)enableButton.onclick=enableSound;
    if(testButton)testButton.onclick=()=>{
        if(active?.state==='ringing'){enableSound();return;}
        if(testTimer){stopTest();return;}
        if(active)return;
        testTimer=setTimeout(stopTest,4800);testButton.textContent='Stop ringtone';enableSound();syncRing();
    };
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
        stopTest();unlockSound();syncRing();
        timer=setTimeout(()=>{if(active?.callId===dto.callId && !active.claimRequested && ['ringing','answering'].includes(active.state)){reset('Missed call.');refresh();}},Math.min(wait+250,31000));
    }
    async function dial(ride,name) {
        if(active){panel.hidden=false;return;}
        stopTest();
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
        c.state='answering';stopAudio();updateRingtoneButton();view('Voice call with '+c.name,'Connecting your microphone…',['end']);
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
    window.addEventListener('pagehide',()=>{ if(active)reset();else stopRing(); });
    return {dial, get version(){return version;}, snapshot(dto,oldVersion){
        if(version!==oldVersion)return;
        if(dto)ring(dto);else if(active?.state==='ringing') reset();
    }};
};
