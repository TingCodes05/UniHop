(()=>{
 const wallet=document.getElementById('p3-wallet');
 if(wallet){
   const tabs=[...wallet.querySelectorAll('[data-p3-tab]')], panels=[...wallet.querySelectorAll('[data-p3-panel]')];
   const url=new URL(location.href), initial=url.searchParams.get('tab') || (url.searchParams.has('method')?'transactions':null) || ({'#earnings-ledger':'transactions','#p3-bank':'withdrawals'}[location.hash]) || location.hash.slice(1) || 'overview';
   function show(key,write=false){if(!panels.some(p=>p.dataset.p3Panel===key))key='overview';panels.forEach(p=>p.hidden=p.dataset.p3Panel!==key);tabs.forEach(t=>{const active=t.dataset.p3Tab===key;t.classList.toggle('primary',active);t.classList.toggle('subtle',!active);if(active)t.setAttribute('aria-current','page');else t.removeAttribute('aria-current')});if(write){const u=new URL(location.href);u.searchParams.set('tab',key);u.hash='';history.replaceState(null,'',u)}}
   show(initial);tabs.forEach(t=>t.addEventListener('click',e=>{e.preventDefault();show(t.dataset.p3Tab,true)}));
   wallet.querySelectorAll('[data-p3-open]').forEach(a=>a.addEventListener('click',e=>{e.preventDefault();show(a.dataset.p3Open,true);document.getElementById(a.hasAttribute('data-p3-bank')?'p3-bank':a.dataset.p3Open)?.scrollIntoView({block:'start',behavior:'smooth'})}));
   const amount=document.getElementById('withdrawAmount'),remain=document.getElementById('p3-remaining'),all=document.getElementById('p3-withdraw-all');
   if(amount&&remain){const cents=v=>Math.round(Number(v)*100);function update(){const valid=amount.value!==''&&amount.validity.valid;remain.textContent=valid?'RM '+((cents(amount.dataset.balance)-cents(amount.value))/100).toFixed(2):'RM '+Number(amount.dataset.balance).toFixed(2);if(amount.value!==''&&!valid)remain.textContent='Enter a valid amount within your balance.'}amount.addEventListener('input',update);all?.addEventListener('click',()=>{amount.value=amount.max;update();amount.focus()});update();}
 }
 for(const search of document.querySelectorAll('[data-p3-search]')){const table=document.getElementById(search.dataset.p3Search);if(!table)continue;search.addEventListener('input',()=>{const q=search.value.trim().toLowerCase();table.querySelectorAll('[data-p3-row]').forEach(row=>row.hidden=!row.textContent.toLowerCase().includes(q))})}
 for(const form of document.querySelectorAll('[data-p3-withdraw], [data-p3-payment]')){
   form.addEventListener('submit',e=>{if(e.defaultPrevented)return;if(form.dataset.submitting==='yes'){e.preventDefault();return}if(form.hasAttribute('data-p3-withdraw')){const a=form.querySelector('[name="amount"]');const bank=document.getElementById('p3-bank-label')?.textContent.trim();if(!confirm('Record withdrawal of RM '+Number(a.value).toFixed(2)+' to '+bank+'? This reduces your internal wallet balance; no actual bank transfer takes place.')){e.preventDefault();return}}
     form.dataset.submitting='yes';form.querySelectorAll('button[type="submit"]:not(:disabled)').forEach(b=>{b.dataset.p3Disabled='yes';b.disabled=true});
   });
   window.addEventListener('pageshow',e=>{if(e.persisted){delete form.dataset.submitting;form.querySelectorAll('[data-p3-disabled]').forEach(b=>{b.disabled=false;delete b.dataset.p3Disabled})}});
 }
})();
