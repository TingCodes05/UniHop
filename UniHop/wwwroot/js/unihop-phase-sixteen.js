(() => {
 'use strict';
 const banner=document.getElementById('p16-outstanding');
 if(!banner)return;
 const title=banner.querySelector('strong'),detail=banner.querySelector('small'),action=banner.querySelector('a');
 const path=location.pathname.toLowerCase();
 const home=path==='/'||path==='/home'||path==='/home/index';
 // Payment, support and active trip pages must remain usable; a popup must never obstruct SOS.
 const canPopup=home||path==='/ride-requests'||path==='/m/bookings';
 let dialog, busy=false, requested=home, last=null;
 const money=v=>'RM '+Number(v).toFixed(2);
 function el(tag,text,cls){const x=document.createElement(tag);if(text!=null)x.textContent=text;if(cls)x.className=cls;return x;}
 function buttonLabel(s){return s==='Unpaid'?'Pay Now':s==='Pending'?'View Payment Status':s==='Rejected'?'Correct Payment Proof':'View Payment Details';}
 function renderModal(data){
   if(!requested||!canPopup||!data.first||document.querySelector('dialog[open]:not(.p16-dialog)')||document.getElementById('ra-chat')?.hidden===false)return;
   const r=data.first,key=[r.bookingId,r.status,r.paymentId,data.count,data.total].join('|');
   if(dialog?.open&&dialog.dataset.key===key)return;
   if(!dialog){dialog=el('dialog',null,'smart-modal p16-dialog');dialog.setAttribute('aria-labelledby','p16-dialog-title');dialog.addEventListener('cancel',e=>e.preventDefault());document.body.append(dialog);}
   dialog.dataset.key=key;
   const heading=el('h2',r.status==='Unpaid'?'Trip completed!':r.status==='Pending'?'Awaiting Payment Confirmation':'Payment Needs Attention');heading.id='p16-dialog-title';
   const dl=el('dl');for(const [k,v] of [['Booking','B-'+r.bookingId],['Pickup',r.pickup],['Destination',r.destination],['Estimated distance',r.distanceMetres!=null?(r.distanceMetres/1000).toFixed(2)+' km':'Not recorded'],['Actual duration',r.actualMinutes!=null?r.actualMinutes+' min':'Not recorded'],['Payment status',r.status]])dl.append(el('dt',k),el('dd',v));
   const amount=el('div',null,'p16-amount');amount.append(el('small',data.count>1?'Total outstanding · '+data.count+' rides':'Amount payable'),el('strong',money(data.total)));
   const link=el('a',buttonLabel(r.status),'p16-primary');link.href=data.count>1?'/outstanding-payments':r.actionUrl;
   const safety=el('a','Safety & Support','p16-safety');safety.href='/Features/Safety';
   const msg=r.status==='Unpaid'?'Payment is required immediately.':r.status==='Pending'?'Waiting for the driver to verify your payment. Do not pay again.':'Review your existing payment proof or dispute. Do not repeat a transfer already made.';
   dialog.replaceChildren(el('div',r.status==='Unpaid'?'✓':'!', 'smart-check'),heading,el('p',msg),dl,amount,link,el('p','Complete your outstanding payment before booking another ride.'),safety);
   if(!dialog.open)dialog.showModal();
 }
 function clearModal(){if(dialog){if(dialog.open)dialog.close();dialog.remove();dialog=null;}}
 async function refresh(force=false){
   if(force)requested=true;
   if(busy)return;busy=true;
   try{
     const response=await fetch('/outstanding-payments/status',{credentials:'same-origin',cache:'no-store'});
     if(!response.ok||response.redirected)throw Error('Payment status unavailable');
     const data=await response.json();
     const previous=last;last=data;
     const checkout=document.querySelector('[data-p16-checkout]');
     if(checkout && ['Pending','Rejected','Disputed'].includes(checkout.dataset.p16Status) && previous?.first?.bookingId===Number(checkout.dataset.p16Checkout) && (data.first?.bookingId!==previous.first.bookingId || data.first?.status!==previous.first.status)){location.reload();return;}
     if(previous&&path==='/outstanding-payments'&&(previous.count!==data.count||previous.total!==data.total||previous.first?.status!==data.first?.status||previous.first?.paymentId!==data.first?.paymentId)){location.reload();return;}
     if(data.count===0){banner.hidden=true;clearModal();requested=home;return;}
     banner.hidden=false;title.textContent='Outstanding payment · '+money(data.total);detail.textContent=data.count+' completed ride(s) require settlement before another booking.';
     action.textContent=data.count>1?'View Outstanding Payments':buttonLabel(data.first.status);action.href=data.count>1?'/outstanding-payments':data.first.actionUrl;
     renderModal(data);
   }catch{if(last?.count){detail.textContent='Payment status could not be refreshed. Open payment details to retry.';} }
   finally{busy=false;}
 }
 window.UniHopPayment={refresh};
 refresh();setInterval(()=>{if(!document.hidden)refresh();},5000);
 window.addEventListener('pageshow',()=>refresh());window.addEventListener('focus',()=>refresh());
 document.addEventListener('visibilitychange',()=>{if(!document.hidden)refresh();});
 // A call or other important notification can take priority. The persistent banner and backend lock remain.
 document.getElementById('ra-call')?.addEventListener('close',()=>{if(last)renderModal(last);});
})();
