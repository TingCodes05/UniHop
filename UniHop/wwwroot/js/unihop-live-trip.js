(() => {
 const root=document.getElementById('liveTrip');if(!root)return;
 const status=document.getElementById('liveRefreshStatus');let busy=false,submitting=false;
 const check=async()=>{if(busy||submitting||document.hidden)return;busy=true;try{
 const r=await fetch('/SmartRide/Summary/'+root.dataset.booking,{credentials:'same-origin',cache:'no-store'});if(!r.ok||r.redirected)throw Error();const d=await r.json();
 if(d.trip.status!==root.dataset.status||String(d.arrived)!==root.dataset.arrived||d.paymentStatus!==root.dataset.payment){
 if(document.querySelector('dialog[open],#ra-chat:not([hidden])')){status.textContent='Trip updated. Close the dialog to refresh.';return;}location.reload();return;}
 const rating=document.getElementById('livePeerRating');if(rating&&root.querySelector('a[href*="TripShare/Manage"]'))rating.textContent=d.rating==null?'Not rated yet':d.rating.toFixed(1)+' / 5 · '+d.ratingCount+' review(s)';
 status.textContent='Trip status up to date.';
 }catch{status.textContent='Unable to refresh. Retrying shortly.';}finally{busy=false;}};
 document.getElementById('liveRefresh').onclick=()=>location.reload();
 document.querySelectorAll('[data-live-action]').forEach(form=>form.addEventListener('submit',e=>{if(submitting){e.preventDefault();return;}submitting=true;form.querySelector('button').disabled=true;}));
 document.addEventListener('visibilitychange',check);window.addEventListener('pageshow',()=>{submitting=false;document.querySelectorAll('[data-live-action] button').forEach(b=>b.disabled=false);check();});setInterval(check,8000);check();
 const el=document.getElementById('tripMap');const point=s=>{if(!s)return null;const a=s.split(',').map(Number);return a.length===2&&a.every(Number.isFinite)&&Math.abs(a[0])<=90&&Math.abs(a[1])<=180?a:null;};const a=point(el.dataset.origin),b=point(el.dataset.destination);if(!a||!b)return;
 const show=()=>{if(!window.L)return;el.hidden=false;document.getElementById('tripMapNote').hidden=false;const map=L.map(el);L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png',{maxZoom:19,attribution:'&copy; OpenStreetMap contributors'}).addTo(map);L.marker(a).addTo(map).bindPopup('Pickup');L.marker(b).addTo(map).bindPopup('Destination');map.fitBounds([a,b],{padding:[25,25],maxZoom:15});};
 if(window.L){show();return;}const css=document.createElement('link');css.rel='stylesheet';css.href='/lib/leaflet/leaflet.css';document.head.append(css);const js=document.createElement('script');js.src='/lib/leaflet/leaflet.js';js.onload=show;document.head.append(js);
})();
