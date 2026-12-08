(() => {
 'use strict';
 const root=document.getElementById('ride-alerts');
 const key='unihop.sound.'+(root?.dataset.user||'guest');
 let audio;
 const enabled=()=>{try{return localStorage.getItem(key)!=='off'}catch{return true}};
 function unlock(){try{const C=window.AudioContext||window.webkitAudioContext;if(C){audio ||= new C();audio.resume().catch(()=>{});}}catch{}}
 function play(kind){if(!enabled()||!audio||audio.state!=='running')return;
  const tones=({Request:[480,720,960],Message:[700,880],LostFoundMessage:[700,880],MissedCall:[450,450],Safety:[880,440,880,440],TripCompleted:[523,659,784,1047],PaymentPaid:[659,880,1047],Withdrawal:[659,784,1047],PaymentPending:[550,750],Arrived:[523,784]})[kind]||[520,760];
  tones.forEach((f,i)=>{const o=audio.createOscillator(),g=audio.createGain(),t=audio.currentTime+i*.14;o.frequency.value=f;g.gain.setValueAtTime(.0001,t);g.gain.exponentialRampToValueAtTime(.045,t+.025);g.gain.exponentialRampToValueAtTime(.0001,t+.18);o.connect(g);g.connect(audio.destination);o.start(t);o.stop(t+.2)});
 }
 function set(on){try{localStorage.setItem(key,on?'on':'off')}catch{};document.querySelectorAll('[data-smart-sound-toggle]').forEach(x=>x.checked=on)}
 document.addEventListener('pointerdown',unlock);document.addEventListener('keydown',unlock);
 document.querySelectorAll('[data-smart-sound-toggle]').forEach(x=>{x.checked=enabled();x.onchange=()=>{set(x.checked);if(x.checked){unlock();setTimeout(()=>play('Message'),150)}}});
 document.querySelectorAll('[data-smart-test-sound],#ra-sound').forEach(x=>x.onclick=()=>{set(true);unlock();setTimeout(()=>play('Message'),150)});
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
 function openNext(){if(modal?.open||document.getElementById('ra-call')?.open||!queue.length)return;const a=queue.shift();modal=document.createElement('dialog');modal.className='smart-modal';modal.setAttribute('aria-label','UniHop notification');const title=({TripCompleted:'Trip completed!',PaymentPaid:'Payment confirmed!',Withdrawal:'Withdrawal approved',Safety:'In-app safety alert'})[a.kind]||'Ride update';modal.append(node('div',a.kind==='Safety'?'!':'✓','smart-check'),node('h2',title),node('p',a.detail));const body=node('div'),buttons=node('div',null,'smart-buttons');modal.append(body,buttons);const close=node('button','Close');close.type='button';close.onclick=()=>modal.close();buttons.append(close);modal.addEventListener('close',()=>{modal.remove();modal=null;openNext()});document.body.append(modal);modal.showModal();
  function link(label,href){const x=node('a',label);x.href=href;buttons.prepend(x)}
  if(a.kind==='Withdrawal'){link('View wallet','/DriverPayout');return}
  if(a.kind==='Safety'){link('Safety & reports','/Features/Safety');return}
  const id=-a.rideRequestId;if(id<=0)return;const current=modal;
  summary(id).then(d=>{if(current!==modal||!current.open)return;const t=d.trip;const dl=node('dl');const row=(label,value)=>dl.append(node('dt',label),node('dd',value));row('Booking','B-'+t.id);row('Pickup',t.pickup);row('Destination',t.destination);row('Fare',money(t.totalFare));row('Payment',d.paymentStatus);if(d.paymentMethod)row('Method',d.paymentMethod);if(d.net!=null){row('Commission (10%)',money(d.commission));row('Net earnings',money(d.net));row('Wallet',d.walletCredited?'Credited internally':'Not a wallet deposit')}body.append(dl);const role=root?.dataset.role;
   if(role==='Driver'){link('Driver wallet','/DriverPayout');if(d.paymentStatus==='Pending')link('Confirm payment','/m/payments');}
   else if(d.paymentStatus==='Paid'&&d.paymentId)link('View receipt','/PaymentCenter/Receipt/'+d.paymentId);else if(d.paymentStatus==='Unpaid'&&(t.status==='Completed'||t.status==='Boarded'))link('Pay now','/TripPayment/Checkout/'+id);else if(d.paymentStatus==='Pending')link('Payment history','/m/payments');
   if(t.status==='Completed')link('Reviews & ratings','/m/reviews');
  }).catch(()=>{if(current===modal)body.append(node('p','Trip details could not be loaded. Open My Bookings to view the current record.'))});
 }
 document.getElementById('ra-call')?.addEventListener('close',openNext);
 window.UniHopSmart={enabled,play,show:a=>{queue.push(a);openNext()}};
})();
