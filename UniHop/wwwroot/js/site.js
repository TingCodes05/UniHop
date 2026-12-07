(()=>{
  const toggle = document.getElementById('menuToggle');
  const sidebar = document.getElementById('sidebar');
  if(toggle && sidebar) toggle.addEventListener('click',()=>sidebar.classList.toggle('open'));
  document.querySelectorAll('[data-toggle-password]').forEach(button=>{
    button.addEventListener('click',()=>{
      const input=document.getElementById(button.dataset.togglePassword);
      if(!input)return;
      const show=input.type==='password';input.type=show?'text':'password';
      button.textContent=show?'Hide':'Show';
      button.setAttribute('aria-label',show?'Hide password':'Show password');
    });
  });
})();

// Keep the application approval explanation in sync with the selected registration role.
document.querySelectorAll('input[name="role"]').forEach(function(option){
  option.addEventListener('change',function(){
    const hint=document.getElementById('roleApprovalMessage');
    if(!hint)return;
    hint.textContent=option.value==='Driver'
      ? 'Driver applications require administrator approval before you can sign in and offer rides.'
      : 'Passenger accounts are activated immediately. No administrator approval is required.';
  });
});


// Helpful client-side feedback; server validates independently for security.
(()=>{
  const form=document.getElementById('registrationForm');
  if(!form)return;
  const driverArea=document.getElementById('driverDetails');
  const roleButtons=form.querySelectorAll('input[name="role"]');
  const driverFields=[...form.querySelectorAll('[data-driver-required]')];
  const driverUploads=[...form.querySelectorAll('[data-driver-upload]')];
  const setDriverFields=()=>{
    const isDriver=form.querySelector('input[name="role"]:checked')?.value==='Driver';
    if(driverArea)driverArea.hidden=!isDriver;
    driverFields.forEach(field=>{field.required=isDriver;field.disabled=!isDriver;if(!isDriver)field.setCustomValidity('');});
  };
  roleButtons.forEach(x=>x.addEventListener('change',setDriverFields));
  setDriverFields();
  driverUploads.forEach(field=>field.addEventListener('change',()=>{
    const f=field.files?.[0];
    field.setCustomValidity(f && (f.size>5*1024*1024 || !/\.(jpe?g|png|webp|pdf)$/i.test(f.name) || (['vehiclePhoto','profilePicture'].includes(field.id)&&/\.pdf$/i.test(f.name)))
       ? 'Upload a valid image or PDF (where allowed), 5 MB maximum.' : '');
  }));
  ['licenceExpiry','insuranceExpiry','roadTaxExpiry'].forEach(id=>{
    const f=form.querySelector('#'+id);if(!f)return;
    f.addEventListener('input',()=>{
      if(!f.required){f.setCustomValidity('');return;}
      const today=new Date();today.setHours(0,0,0,0);
      const selected=f.value?new Date(f.value+'T00:00:00'):null;
      f.setCustomValidity(!selected||selected<=today?'Expiry date must be in the future.':'');
    });
  });
  const phone=form.querySelector('#regPhone');
  const student=form.querySelector('#regStudentId');
  const password=form.querySelector('#regPassword');
  const confirm=form.querySelector('#regConfirm');
  const photo=form.querySelector('#regStudentCard');
  const preview=document.getElementById('studentIdPreview');
  let imageUrl=null;
  const normalPhone=(value)=>value.replace(/[\s()\-]/g,'').replace(/^\+60/,'0').replace(/^60/,'0');
  const phoneCheck=()=>{
    phone.setCustomValidity(/^01[0-9]{8,9}$/.test(normalPhone(phone.value))?'':'Enter a Malaysian mobile number, e.g. 012-3456789 or +60123456789.');
  };
  const studentCheck=()=>{
    student.value=student.value.toUpperCase();
    student.setCustomValidity(/^(?:[0-9]{2}[A-Z]{3}[0-9]{5}|[0-9]{7,10})$/.test(student.value.trim())?'':'Use e.g. 25SMD04648 or a 7–10 digit student ID.');
  };
  const passwordCheck=()=>{
    const valid=password.value.length>=8&&password.value.length<=64&&/[A-Z]/.test(password.value)&&/[a-z]/.test(password.value)&&/[0-9]/.test(password.value)&&/[^A-Za-z0-9\s]/.test(password.value);
    password.setCustomValidity(valid?'':'Use 8–64 characters with uppercase, lowercase, number and symbol.');
    confirm.setCustomValidity(password.value===confirm.value?'':'Passwords do not match.');
  };
  const fileCheck=()=>{
    if(imageUrl){URL.revokeObjectURL(imageUrl);imageUrl=null;}
    preview.hidden=true;preview.removeAttribute('src');
    const file=photo.files?.[0];if(!file)return;
    if(file.size>5*1024*1024 || !/\.(jpe?g|png|webp)$/i.test(file.name) || !['image/jpeg','image/png','image/webp'].includes(file.type)){
      photo.setCustomValidity('Choose a JPG, PNG or WebP picture up to 5MB.');return;
    }
    photo.setCustomValidity('');
    imageUrl=URL.createObjectURL(file);preview.src=imageUrl;preview.hidden=false;
  };
  phone.addEventListener('input',phoneCheck);
  student.addEventListener('input',studentCheck);
  password.addEventListener('input',passwordCheck);
  confirm.addEventListener('input',passwordCheck);
  photo.addEventListener('change',fileCheck);
  form.addEventListener('submit',()=>{phoneCheck();studentCheck();passwordCheck();fileCheck();});
})();
