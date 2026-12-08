'use strict';
window.createUniHopVoice = function (hub, connect, refresh, background) {
    const el=id=>document.getElementById(id), panel=el('ra-call'), audio=el('ra-audio');
    const finished=new Set();
    let active=null, peer=null, stream=null, queued=[], timer, version=0, sound, ringtoneBuffer, ringSource, testTimer;
    const testButton=el('ra-test-ringtone'), enableButton=el('ra-enable-ringtone'), ringStatus=el('ra-ringtone-status');
    const soundKey='unihop.sound.'+(el('ride-alerts')?.dataset.user||'guest');
    const soundEnabled=()=>{try{return localStorage.getItem(soundKey)!=='off';}catch{return true;}};
    const ringtone=el('ra-ringtone-audio'), speaker=el('ra-speaker'), output=el('ra-output'), device=el('ra-output-device'), picker=el('ra-output-picker'), outputStatus=el('ra-output-status');
    let mediaAttempt=null, ringEpoch=0, ringRetry=null, resumeAttempt=null, mediaPlaying=false;
    const wanted=()=>soundEnabled()&&(active?.state==='ringing'||!!testTimer);
    function showPanel(){panel.hidden=false;if(!panel.open)panel.showModal();}
    function hidePanel(){if(panel.open)panel.close();panel.hidden=true;}
    panel.addEventListener('cancel',e=>{e.preventDefault();if(!active)hidePanel();});
    function view(title, message, buttons) {
        const incoming=active?.state==='ringing';
        el('ra-call-title').textContent=incoming?'Incoming Voice Call':active?.outbound&&active.state==='outgoing'?'Outgoing Voice Call':active?'Voice Call':title;
        el('ra-call-name').textContent=active?.name||'';
        const portrait=el('ra-call-photo'), symbol=el('ra-call-symbol');
        if(portrait&&symbol){const url=active?.rideId?'/SmartRide/PeerPhoto/'+encodeURIComponent(active.rideId):null;
            if(url){if(portrait.getAttribute('src')!==url){portrait.hidden=true;symbol.hidden=false;portrait.onload=()=>{portrait.hidden=false;symbol.hidden=true;};portrait.onerror=()=>{portrait.hidden=true;symbol.hidden=false;};portrait.src=url;}}
            else{portrait.removeAttribute('src');portrait.hidden=true;symbol.hidden=false;}}
        el('ra-call-status').textContent=incoming?'UniHop Voice Call · Ringing…':message;
        for (const name of ['answer','decline','mute','end','audio-play','close-call','speaker']) el('ra-'+name).hidden=!buttons.includes(name);
        if(!buttons.includes('speaker')){output.hidden=true;speaker.setAttribute('aria-expanded','false');}
        showPanel();
    }
    function stopSynth(){if(ringSource){try{ringSource.stop();}catch{}ringSource.disconnect();ringSource=null;}}
    function stopAudio(){clearInterval(ringRetry);ringRetry=null;ringEpoch++;mediaAttempt=null;mediaPlaying=false;ringtone.pause();try{ringtone.currentTime=0;}catch{}stopSynth();}
    function updateRingtoneButton(){
        const root=el('ride-alerts');
        const state=wanted()?'yes':'no';
        if(root && root.dataset.ringing!==state){root.dataset.ringing=state;document.dispatchEvent(new Event('unihop:ringstate'));}
        const playing=(mediaPlaying&&!ringtone.paused)||(!!ringSource&&sound?.state==='running');
        enableButton.hidden=active?.state!=='ringing'||(soundEnabled()&&playing);
        if(ringStatus&&wanted())ringStatus.textContent=playing?'Ringtone playing.': 'Waiting for sound. Click Test ringtone or Enable ringtone if silent.';
        enableButton.textContent=soundEnabled()?'Enable ringtone / sound':'Unmute ringtone';
    }
    function stopTest(){clearTimeout(testTimer);testTimer=null;if(ringStatus)ringStatus.textContent='';testButton.textContent='Test ringtone';if(active?.state!=='ringing')stopAudio();updateRingtoneButton();}
    function stopRing(){clearTimeout(timer);stopTest();stopAudio();enableButton.hidden=true;const root=el('ride-alerts');if(root&&root.dataset.ringing!=='no'){root.dataset.ringing='no';document.dispatchEvent(new Event('unihop:ringstate'));}}
    function buildRingtone(){
        const rate=sound.sampleRate,length=Math.round(rate*2.4),buffer=sound.createBuffer(1,length,rate),data=buffer.getChannelData(0);
        for(const start of [0,.64]){const offset=Math.round(start*rate),n=Math.round(.46*rate);for(let i=0;i<n&&offset+i<length;i++){const t=i/rate,envelope=Math.min(1,t/.025,Math.max(0,(.46-t)/.06));data[offset+i]=.48*envelope*(.78+.22*Math.cos(2*Math.PI*15*t))*(.6*Math.sin(2*Math.PI*880*t)+.4*Math.sin(2*Math.PI*1174.66*t));}}
        return buffer;
    }
    function fallback(){
        if(!wanted()||(mediaPlaying&&!ringtone.paused)||sound?.state!=='running'){updateRingtoneButton();return;}
        if(!ringSource){try{ringtoneBuffer ||= buildRingtone();const source=sound.createBufferSource();source.buffer=ringtoneBuffer;source.loop=true;source.connect(sound.destination);source.start();ringSource=source;}catch{stopSynth();}}
        updateRingtoneButton();
    }
    function syncRing(){
        if(!wanted()){stopAudio();updateRingtoneButton();return;}
        if(!ringRetry)ringRetry=setInterval(()=>{if(wanted())unlockSound();else stopAudio();},1500);
        if(mediaPlaying&&!ringtone.paused){stopSynth();updateRingtoneButton();return;}
        if(mediaAttempt){updateRingtoneButton();return;}
        const epoch=ringEpoch;
        try{
            ringtone.volume=1;ringtone.muted=false;
            const attempt=Promise.resolve(ringtone.play());mediaAttempt=attempt;
            const timeout=setTimeout(()=>{if(mediaAttempt===attempt){mediaAttempt=null;ringEpoch++;mediaPlaying=false;ringtone.pause();fallback();}},1800);
            attempt.then(()=>{if(epoch!==ringEpoch){if(!wanted())ringtone.pause();return;}if(!wanted()){stopAudio();return;}mediaPlaying=true;stopSynth();}).catch(()=>{if(epoch===ringEpoch)fallback();}).finally(()=>{clearTimeout(timeout);if(mediaAttempt===attempt)mediaAttempt=null;updateRingtoneButton();});
        }catch{fallback();}
        updateRingtoneButton();
    }
    function unlockSound(){
        if(!soundEnabled()){syncRing();return;}
        const Device=window.AudioContext||window.webkitAudioContext;
        try{if(Device){if(!sound){sound=new Device();sound.addEventListener('statechange',()=>{if(wanted())fallback();});}if(sound.state!=='running'&&!resumeAttempt){const p=sound.resume();resumeAttempt=p;p.then(()=>{if(wanted())fallback();}).catch(()=>{}).finally(()=>{if(resumeAttempt===p)resumeAttempt=null;});}}}catch{}
        if(wanted())syncRing();
    }
    function enableSound(){try{localStorage.setItem(soundKey,'on');}catch{}document.querySelectorAll('[data-smart-sound-toggle]').forEach(x=>x.checked=true);unlockSound();syncRing();}
    for(const event of ['pointerdown','pointerup','click','touchend','keydown'])document.addEventListener(event,unlockSound,true);
    const frame=el('ra-chat-frame');
    frame?.addEventListener('load',()=>{try{for(const event of ['pointerdown','click','touchend','keydown'])frame.contentDocument?.addEventListener(event,unlockSound,true);}catch{}});
    document.addEventListener('change',e=>{if(e.target.matches?.('[data-smart-sound-toggle]')){if(!soundEnabled())stopTest();syncRing();}});
    window.addEventListener('storage',e=>{if(e.key===soundKey||e.key===null){if(!soundEnabled())stopTest();syncRing();}});
    document.addEventListener('visibilitychange',()=>{if(!document.hidden&&wanted())unlockSound();});
    window.addEventListener('focus',()=>{if(wanted())unlockSound();});
    window.addEventListener('pageshow',()=>{if(wanted())unlockSound();});
    ringtone.addEventListener('playing',()=>{if(!wanted())stopAudio();else{mediaPlaying=true;stopSynth();updateRingtoneButton();}});
    for(const e of ['pause','waiting','error'])ringtone.addEventListener(e,()=>{mediaPlaying=false;if(wanted()){fallback();updateRingtoneButton();}});
    enableButton.onclick=enableSound;
    testButton.onclick=()=>{if(active?.state==='ringing'){enableSound();return;}if(testTimer){stopTest();return;}if(active)return;testTimer=setTimeout(stopTest,4800);testButton.textContent='Stop ringtone';enableSound();};
    // Use the real browser audio sink API; never imply a speaker switch succeeded if unavailable.
    const supportsOutput=()=>typeof audio.setSinkId==='function';
    const osHint='Select Speakers or Headphones in your device sound settings. This browser may not allow website-controlled speaker switching.';
    async function listOutputs(){
        const c=active;if(!c)return;
        picker.hidden=!(supportsOutput()&&typeof navigator.mediaDevices?.selectAudioOutput==='function');
        device.disabled=!supportsOutput();
        if(!supportsOutput()){outputStatus.textContent=osHint;return;}
        try{
            const all=await navigator.mediaDevices.enumerateDevices();if(c!==active)return;
            const selected=audio.sinkId||'';device.replaceChildren(new Option('System default',''));
            let count=0;for(const d of all.filter(d=>d.kind==='audiooutput'&&d.deviceId&&d.deviceId!=='default')){device.add(new Option(d.label||'Audio output '+(++count),d.deviceId));}
            if(selected&&![...device.options].some(o=>o.value===selected))device.add(new Option('Selected audio output',selected));
            device.value=selected;outputStatus.textContent=device.options.length>1?'Choose Speakers for loudspeaker or Headphones for private listening.':osHint;
        }catch{outputStatus.textContent=osHint;}
    }
    async function selectOutput(id){const c=active;if(!c||!supportsOutput())return;try{await audio.setSinkId(id);if(c!==active)return;await listOutputs();if(c===active){outputStatus.textContent='Audio output: '+(device.selectedOptions[0]?.textContent||'System default');}}catch{if(c===active){device.value=audio.sinkId||'';outputStatus.textContent='Unable to switch audio output. '+osHint;}}}
    speaker.onclick=()=>{output.hidden=!output.hidden;speaker.setAttribute('aria-expanded',String(!output.hidden));if(!output.hidden)listOutputs();};
    device.onchange=()=>selectOutput(device.value);
    picker.onclick=async()=>{const c=active;try{const d=await navigator.mediaDevices.selectAudioOutput();if(c===active)await selectOutput(d.deviceId);}catch{if(c===active)outputStatus.textContent='Audio output not changed. '+osHint;}};
    navigator.mediaDevices?.addEventListener?.('devicechange',()=>{if(active&&!output.hidden)listOutputs();});
    function reset(text='') {
        version++;
        if (active) { finished.add(active.callId); if (finished.size>80) finished.delete(finished.values().next().value); }
        active=null;stopRing();
        if(peer){peer.onicecandidate=peer.ontrack=peer.onconnectionstatechange=null;peer.close();peer=null;}
        if(stream){stream.getTracks().forEach(t=>t.stop());stream=null;}
        audio.pause();audio.srcObject=null;queued=[];el('ra-mute').textContent='Mute';el('ra-mute').setAttribute('aria-pressed','false');output.hidden=true;speaker.setAttribute('aria-expanded','false');
        if (text) view('Voice call',text,['close-call']); else hidePanel();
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
        pc.ontrack=e=>{if(c!==active)return;audio.srcObject=e.streams[0]||new MediaStream([e.track]);audio.muted=false;audio.volume=1;audio.play().catch(()=>{if(c===active)el('ra-audio-play').hidden=false;});};
        pc.onconnectionstatechange=()=>{
            if(c!==active)return;
            if(pc.connectionState==='connected'){
                c.state='connected';invoke('Connected',c).catch(()=>{});
                view('Voice call with '+c.name,'Connected',audio.paused?['mute','speaker','end','audio-play']:['mute','speaker','end']);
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
        if(active){showPanel();return;}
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
    el('ra-mute').onclick=()=>{if(stream){const muted=stream.getAudioTracks().some(t=>t.enabled);stream.getAudioTracks().forEach(t=>t.enabled=!muted);el('ra-mute').textContent=muted?'Unmute':'Mute';el('ra-mute').setAttribute('aria-pressed',String(muted));}};
    el('ra-audio-play').onclick=()=>audio.play().then(()=>{el('ra-audio-play').hidden=true;}).catch(()=>{});
    el('ra-close-call').onclick=()=>{if(!active)hidePanel();};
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
    window.addEventListener('pagehide',()=>{ if(active)reset();else{stopRing();hidePanel();} });
    return {dial, get version(){return version;}, snapshot(dto,oldVersion){
        if(version!==oldVersion)return;
        if(dto)ring(dto);else if(active?.state==='ringing') reset();
    }};
};
