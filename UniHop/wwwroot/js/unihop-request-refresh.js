(() => {
 const root=document.querySelector('[data-live-requests="true"]');if(!root)return;
 let version=null,busy=false,submitting=false;
 const msg=document.createElement('div');msg.className='phase-request-update';msg.hidden=true;msg.setAttribute('role','status');
 const label=document.createElement('span'),refresh=document.createElement('button');refresh.className='btn subtle small';refresh.type='button';refresh.textContent='Refresh requests';refresh.onclick=()=>location.reload();msg.append(label,refresh);root.prepend(msg);
 const check=async()=>{if(busy||submitting||document.hidden)return;busy=true;try{const r=await fetch('/ride-requests/open-version',{cache:'no-store',credentials:'same-origin'});if(!r.ok||r.redirected)return;const d=await r.json();if(version!==null&&version!==d.version){msg.hidden=false;label.textContent='Ride requests updated · '+d.count+' open. ';if(!document.querySelector('dialog[open],#ra-chat:not([hidden])')&&!document.activeElement?.closest('form,button,a,select'))location.reload();}version=d.version;}catch{}finally{busy=false;}};
 root.querySelectorAll('form[action*="/ride-requests/accept/"]').forEach(f=>f.addEventListener('submit',e=>{if(submitting){e.preventDefault();return;}submitting=true;const b=f.querySelector('button[type="submit"]');if(b)b.disabled=true;}));
 window.addEventListener('pageshow',()=>{submitting=false;root.querySelectorAll('form[action*="/ride-requests/accept/"] button[type="submit"]').forEach(b=>b.disabled=false);check();});document.addEventListener('visibilitychange',check);setInterval(check,10000);check();
})();
