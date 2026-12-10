(() => {
 'use strict';
 const root=document.getElementById('ride-alerts');
 const key='unihop.sound.'+(root?.dataset.user||'guest');
 let audio, resumeAttempt, pending, attempt, serial=0;
 const fallbackAudio=document.getElementById('ra-notification-audio');
 const soundStatus=document.getElementById('ra-sound-status');
 const soundButton=document.getElementById('ra-sound');
 const voices=new Set();
 const enabled=()=>{try{return localStorage.getItem(key)!=='off'}catch{return true}};
 function status(message){if(soundStatus)soundStatus.textContent=message;if(soundButton)soundButton.title=message;}
 function discard(){pending=null;serial++;attempt=null;if(fallbackAudio){fallbackAudio.pause();try{fallbackAudio.currentTime=0}catch{}}for(const o of voices){try{o.stop()}catch{}}voices.clear();}
 function unlock(){
  if(!enabled())return;
  try{const C=window.AudioContext||window.webkitAudioContext;if(C){if(!audio){audio=new C();audio.addEventListener('statechange',()=>{if(audio.state==='running'){flush();}else if(enabled()){status('Sound paused by browser. Click Enable / test sound if needed.');}});}if(audio.state!=='running'&&!resumeAttempt){const p=audio.resume();resumeAttempt=p;p.then(()=>flush()).catch(()=>{}).finally(()=>{if(resumeAttempt===p)resumeAttempt=null;});}}}catch{}
  flush();
 }
 function synth(kind){
  const tones=({Request:[480,720,960],Message:[700,880],LostFoundMessage:[700,880],MissedCall:[450,450],Safety:[880,440,880,440],TripCompleted:[523,659,784,1047],PaymentPaid:[659,880,1047],Withdrawal:[659,784,1047],PaymentPending:[550,750],Arrived:[523,784]})[kind]||[520,760];
  for(const [i,f] of tones.entries()){const o=audio.createOscillator(),g=audio.createGain(),t=audio.currentTime+i*.19;o.frequency.value=f;g.gain.setValueAtTime(.0001,t);g.gain.exponentialRampToValueAtTime(.16,t+.025);g.gain.exponentialRampToValueAtTime(.0001,t+.23);o.connect(g);g.connect(audio.destination);voices.add(o);o.onended=()=>{voices.delete(o);o.disconnect();g.disconnect();if(!voices.size)flush();};o.start(t);o.stop(t+.25);}
 }
 function flush(){
  if(!enabled()){discard();status('Notification sound is off.');return;}
  if(!pending||attempt||root?.dataset.ringing==='yes'||voices.size|| (fallbackAudio&&!fallbackAudio.paused&&!fallbackAudio.ended))return;
  if(Date.now()-pending.at>45000){pending=null;return;}
  const item=pending;
  if(audio?.state==='running'){try{synth(item.kind);pending=null;status('Notification sound enabled.');return;}catch{}}
  if(!fallbackAudio){status('Click Test sound to enable audio playback.');return;}
  // HTML media is a fallback when Web Audio is suspended, not a second simultaneous sound.
  const id=++serial;attempt=id;
  try{fallbackAudio.volume=1;fallbackAudio.muted=false;fallbackAudio.currentTime=0;
   const timer=setTimeout(()=>{if(attempt===id){attempt=null;serial++;fallbackAudio.pause();status('Sound unavailable. Click Enable / test sound.');if(audio?.state==='running'||pending!==item)flush();}},1800);
   Promise.resolve(fallbackAudio.play()).then(()=>{if(attempt!==id)return;if(pending===item)pending=null;status('Notification sound enabled.');}).catch(()=>{if(attempt===id)status('Sound blocked by browser. Click Enable / test sound.');}).finally(()=>{clearTimeout(timer);if(attempt===id){attempt=null;if(audio?.state==='running'||(pending&&pending!==item))flush();}});
  }catch{attempt=null;status('Sound unavailable. Click Enable / test sound.');}
 }
 function play(kind){if(!enabled())return;pending={kind,at:Date.now()};unlock();}
 function set(on){try{localStorage.setItem(key,on?'on':'off')}catch{};document.querySelectorAll('[data-smart-sound-toggle]').forEach(x=>x.checked=on);if(!on){discard();status('Notification sound is off.');}}
 function gesture(){if(enabled()){unlock();}}
 for(const event of ['pointerdown','pointerup','click','touchend','keydown'])document.addEventListener(event,gesture,true);
 const soundFrame=document.getElementById('ra-chat-frame');
 soundFrame?.addEventListener('load',()=>{try{for(const event of ['pointerdown','pointerup','click','touchend','keydown'])soundFrame.contentDocument?.addEventListener(event,gesture,true);}catch{}});
 document.addEventListener('visibilitychange',()=>{if(!document.hidden)gesture();});
 window.addEventListener('pageshow',gesture);window.addEventListener('focus',gesture);
 window.addEventListener('storage',e=>{if(e.key===key||e.key===null){document.querySelectorAll('[data-smart-sound-toggle]').forEach(x=>x.checked=enabled());if(enabled())gesture();else{discard();status('Notification sound is off.');}}});
 window.addEventListener('pagehide',discard);
 fallbackAudio?.addEventListener('ended',flush);
 document.addEventListener('unihop:ringstate',()=>{
  if(root?.dataset.ringing==='yes'){
   // Do not let a message tone mask an incoming call. Retain the latest waiting alert.
   serial++;attempt=null;if(fallbackAudio)fallbackAudio.pause();for(const o of voices){try{o.stop()}catch{}}voices.clear();
  }else if(pending)unlock();
 });
 // Retry only a recent queued sound, and only on a visible page. Autoplay policy still applies.
 setInterval(()=>{if(pending&&!document.hidden&&root?.dataset.ringing!=='yes')unlock();},1800);
 document.querySelectorAll('[data-smart-sound-toggle]').forEach(x=>{x.checked=enabled();x.onchange=()=>{set(x.checked);if(x.checked)play('Message')}});
 document.querySelectorAll('[data-smart-test-sound],#ra-sound').forEach(x=>x.onclick=()=>{set(true);play('Message')});
 if(soundStatus)status(enabled()?'Click Enable / test sound if you cannot hear notifications.':'Notification sound is off.');
 const photo=document.getElementById('profilePicture'),preview=document.getElementById('smart-profile-preview');let objectUrl;
 if(photo&&preview){const saved=preview.getAttribute('src');photo.addEventListener('change',()=>{if(objectUrl){URL.revokeObjectURL(objectUrl);objectUrl=null;}const f=photo.files?.[0];const valid=!!f&&f.size>0&&f.size<=5*1024*1024&&/\.(jpe?g|png|webp)$/i.test(f.name)&&(!f.type||['image/jpeg','image/png','image/webp'].includes(f.type));photo.setCustomValidity(f&&!valid?'Choose a JPG, PNG or WebP photo up to 5 MB.':'');if(valid){objectUrl=URL.createObjectURL(f);preview.src=objectUrl;preview.hidden=false;}else if(saved){preview.src=saved;preview.hidden=false;}else{preview.removeAttribute('src');preview.hidden=true;}});}
 function node(tag,text,cls){const e=document.createElement(tag);if(text!=null)e.textContent=text;if(cls)e.className=cls;return e}
 function money(v){return 'RM '+Number(v).toFixed(2)}
 async function summary(id){const r=await fetch('/SmartRide/Summary/'+id,{cache:'no-store',credentials:'same-origin'});if(!r.ok||r.redirected)throw Error('Trip details unavailable');return r.json()}
 function renderTrip(container,data){const t=data.trip,card=node('div',null,'smart-driver'),image=node('img',null,'smart-avatar');const isDriver=root?.dataset.role==='Driver';image.src='/SmartRide/Photo/'+(isDriver?t.passengerId:t.driverId);image.alt=isDriver?'Passenger profile picture':'Driver profile picture';const text=node('div');if(isDriver){text.append(node('strong',t.passenger),node('small','Passenger · '+(data.passengerOnline?'Online now':'Not recently active')),node('small',t.car+' · '+t.plate+' · '+t.colour));}else{text.append(node('strong',t.driver),node('small',t.car+' · '+t.plate+' · '+t.colour),node('small',(data.rating==null?'Not rated yet':data.rating.toFixed(1)+' / 5 · '+data.ratingCount+' review(s)')+' · '+(data.online?'Online now':'Not recently active')));}card.append(image,text);
  const steps=node('ol',null,'smart-timeline'),state=t.status;
  const completed=state==='Completed',boarded=state==='Boarded'||completed,confirmed=state==='Confirmed'||boarded;
  if(state==='Cancelled'){steps.append(node('li','Cancelled'));}else{[['Requested',true],['Accepted',confirmed],['Arrived',data.arrived||boarded],['Boarded',boarded],['Completed',completed],['Paid',data.paymentStatus==='Paid']].forEach(([name,done])=>steps.append(node('li',(done?'✓ ':'')+name,done?'done':'')))}
  container.replaceChildren(card,steps);
 }
 async function updateCards(){for(const el of document.querySelectorAll('[data-smart-booking]')){try{renderTrip(el,await summary(el.dataset.smartBooking))}catch{if(!el.children.length)el.textContent='Trip progress is temporarily unavailable.'}}}
 const review=document.getElementById('smart-review-trip'),bookingSelect=document.querySelector('[name="BookingId"]');
 if(review&&bookingSelect){const change=async()=>{const id=Number(bookingSelect.value);review.hidden=true;if(id>0){try{const d=await summary(id);if(Number(bookingSelect.value)===id){renderTrip(review,d);review.hidden=false}}catch{}}};bookingSelect.addEventListener('change',change);change()}
 updateCards();if(document.querySelector('[data-smart-booking]'))setInterval(()=>{if(!document.hidden)updateCards()},30000);
 const queue=[];let modal;
 function openNext(){if(modal?.open||document.getElementById('ra-call')?.open||!queue.length)return;const a=queue.shift();modal=document.createElement('dialog');modal.className='smart-modal';modal.setAttribute('aria-label','UniHop notification');const title=({TripCompleted:'Trip completed!',PaymentPaid:root?.dataset.role==='Driver'?'Payment received!':'Payment successful!',Withdrawal:'Withdrawal approved',Safety:'In-app safety alert'})[a.kind]||'Ride update';modal.append(node('div',a.kind==='Safety'?'!':'✓','smart-check'),node('h2',title),node('p',a.detail));const body=node('div'),buttons=node('div',null,'smart-buttons');modal.append(body,buttons);const close=node('button','Close');close.type='button';close.onclick=()=>modal.close();buttons.append(close);modal.addEventListener('close',()=>{modal.remove();modal=null;openNext()});document.body.append(modal);modal.showModal();
  function link(label,href){const x=node('a',label);x.href=href;buttons.prepend(x)}
  if(a.kind==='Withdrawal'){link('View wallet','/DriverPayout?tab=withdrawals');return}
  if(a.kind==='Safety'){link('Safety & reports','/Features/Safety');return}
  const id=-a.rideRequestId;if(id<=0)return;const current=modal;
  summary(id).then(d=>{if(current!==modal||!current.open)return;const t=d.trip;const dl=node('dl');const row=(label,value)=>dl.append(node('dt',label),node('dd',value));row('Booking','B-'+t.id);row('Pickup',t.pickup);row('Destination',t.destination);if(d.route?.distanceMetres!=null)row('Trip distance',(d.route.distanceMetres/1000).toFixed(2)+' km (estimated)');if(d.actualMinutes!=null)row('Actual duration',d.actualMinutes+' min');row('Fare',money(t.totalFare));row('Payment',d.paymentStatus);if(root?.dataset.role==='Passenger'&&d.paymentStatus==='Paid'&&d.rewardPoints>0)row('Reward points earned','+'+d.rewardPoints+' points');if(d.paymentMethod)row('Method',d.paymentMethod);if(d.net!=null){row('Commission (10%)',money(d.commission));row('Net earnings',money(d.net));row('Wallet',d.walletCredited?'Credited internally':'Not a wallet deposit')}body.append(dl);const role=root?.dataset.role;
   if(role==='Driver'){link('Driver wallet','/DriverPayout');if(d.paymentStatus==='Pending')link('Confirm payment','/m/payments');}
   else if(d.paymentStatus==='Paid'&&d.paymentId)link('View receipt','/PaymentCenter/Receipt/'+d.paymentId);else if(d.paymentStatus==='Unpaid'&&(t.status==='Completed'||t.status==='Boarded'))link('Pay now','/TripPayment/Checkout/'+id);else if(d.paymentStatus==='Pending')link('Payment history','/m/payments');
   if(t.status==='Completed'&&d.paymentStatus==='Paid'&&role==='Passenger')link('Rate Your Driver','/ride-ratings/rate/'+id);
   if(role==='Driver'&&t.status==='Completed'&&d.paymentStatus!=='Paid'){body.append(node('p','Outstanding payment: collect and verify the fare. Trip completion does not settle it.'));link('Outstanding Payments','/outstanding-payments');}
  }).catch(()=>{if(current===modal)body.append(node('p','Trip details could not be loaded. Open My Bookings to view the current record.'))});
 }
 document.getElementById('ra-call')?.addEventListener('close',openNext);
 window.UniHopSmart={enabled,play,show:a=>{
  if(root?.dataset.role==='Passenger'&&a.kind==='TripCompleted'){
   // Never show the old dismissible unpaid completion popup. The outstanding-fare UI owns it.
   window.UniHopPayment?.refresh(true);
   const id=-a.rideRequestId;if(id>0)summary(id).then(d=>{if(d.paymentStatus==='Paid'){queue.push(a);openNext();}}).catch(()=>{});return;
  }
  if(root?.dataset.role==='Passenger'&&a.kind==='PaymentPaid')window.UniHopPayment?.refresh();
  queue.push(a);openNext();
 }};
})();
