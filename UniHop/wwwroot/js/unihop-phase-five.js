(() => {
 'use strict';
 // Target only explicit mutation forms; do not disable fields or named submitters.
 const selector='form[data-p5-once],form[data-live-action],form[action^="/ride-requests/cancel/"],form[action^="/ride-requests/accept/"],form[action^="/SmartRide/Arrived/"],form[action^="/m/bookings/board/"],form[action^="/m/bookings/dropoff/"],form[action^="/m/payments/delete/"],form[action^="/Account/SaveDriverReview"]';
 const locked=new WeakSet();
 document.addEventListener('submit',e=>{
   const form=e.target;if(!form.matches?.(selector)||e.defaultPrevented)return;
   if(locked.has(form)){e.preventDefault();return;}
   locked.add(form);form.setAttribute('aria-busy','true');
   // Defer disabling until form values, including submitter name/value, have been collected.
   setTimeout(()=>{if(!e.defaultPrevented){for(const b of form.querySelectorAll('button[type="submit"]:not(:disabled),input[type="submit"]:not(:disabled)')){b.dataset.p5Locked='1';b.disabled=true;}}else{locked.delete(form);form.removeAttribute('aria-busy');}},0);
 });
 window.addEventListener('pageshow',()=>{document.querySelectorAll(selector).forEach(f=>{locked.delete(f);f.removeAttribute('aria-busy');f.querySelectorAll('[data-p5-locked]').forEach(b=>{b.disabled=false;delete b.dataset.p5Locked;});});});
})();
