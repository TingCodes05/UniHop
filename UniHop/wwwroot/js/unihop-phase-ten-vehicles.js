(() => {
  'use strict';
  document.querySelectorAll('[data-p10-confirm]').forEach(form => form.addEventListener('submit', event => { if (!window.confirm(form.dataset.p10Confirm)) event.preventDefault(); }));
  document.querySelectorAll('[data-p10-review]').forEach(form => {
    const check=form.querySelector('[data-p10-verified]'), approve=form.querySelector('[data-p10-approve]');
    if(check&&approve){const sync=()=>approve.disabled=!check.checked;check.addEventListener('change',sync);sync();}
  });
  document.querySelectorAll('[data-p10-photo]').forEach(input=>{
    const img=input.closest('section')?.querySelector('[data-p10-photo-preview]'); if(!img)return;
    let url;input.addEventListener('change',()=>{if(url)URL.revokeObjectURL(url);const f=input.files?.[0];img.hidden=!f;if(f){url=URL.createObjectURL(f);img.src=url;}else img.removeAttribute('src');});
  });
  document.querySelectorAll('[data-p10-wizard="true"]').forEach(form=>{
    const sections=[...form.querySelectorAll('[data-p10-step]')], back=form.querySelector('[data-p10-back]'), next=form.querySelector('[data-p10-next]'), submit=form.querySelector('[data-p10-submit]');
    if(sections.length!==3||!back||!next||!submit)return;
    let step=0;
    const show=()=>{sections.forEach((s,i)=>s.hidden=i!==step);back.hidden=step===0;next.hidden=step===2;submit.hidden=step!==2;form.querySelectorAll('[data-p10-indicator]').forEach((el,i)=>{el.classList.toggle('active',i===step);if(i===step)el.setAttribute('aria-current','step');else el.removeAttribute('aria-current');});};
    const valid=s=>[...s.querySelectorAll('input,select,textarea')].every(el=>el.reportValidity());
    const summary=()=>{const out=form.querySelector('[data-p10-summary]');out.replaceChildren();for(const [name,label] of [['PlateNumber','Registration plate'],['Make','Brand'],['Model','Model'],['Colour','Colour'],['PassengerCapacity','Passenger seats'],['InsuranceExpiry','Insurance expiry'],['RoadTaxExpiry','Road tax expiry'],['photo','Vehicle photo'],['voc','VOC'],['insurance','Insurance proof'],['roadTax','Road tax proof']]){const field=form.elements.namedItem(name), box=document.createElement('div'), caption=document.createElement('small'), value=document.createElement('strong');caption.textContent=label;value.textContent=field?.type==='file'?(field.files?.[0]?.name||'Not selected'):(field?.value||'—');box.append(caption,value);out.append(box);}};
    next.addEventListener('click',()=>{if(!valid(sections[step]))return;step++;if(step===2)summary();show();});back.addEventListener('click',()=>{step=Math.max(0,step-1);show();});
    // Reveal invalid fields even if a hidden step fails native form validation.
    form.addEventListener('invalid',event=>{const s=event.target.closest('[data-p10-step]');const i=sections.indexOf(s);if(i>=0&&i!==step){step=i;show();}},true);
    form.addEventListener('submit',event=>{if(step!==2){event.preventDefault();next.click();return;}submit.disabled=true;});show();
  });
  document.querySelectorAll('[data-p10-trip-photo]').forEach(img=>{img.addEventListener('error',()=>img.hidden=true);img.addEventListener('load',()=>img.hidden=false);if(img.complete)img.hidden=!img.naturalWidth;});
})();
