(function(){
  var root=document.documentElement;
  function update(){
    var dark=root.getAttribute('data-theme')==='dark';
    document.querySelectorAll('[data-theme-toggle]').forEach(function(button){
      button.setAttribute('aria-label',dark?'Switch to light mode':'Switch to dark mode');
      button.setAttribute('aria-pressed',dark?'true':'false');
      button.title=dark?'Switch to light mode':'Switch to dark mode';
      var icon=button.querySelector('[data-theme-icon]'); if(icon) icon.textContent=dark?'☀':'☾';
      var label=button.querySelector('[data-theme-label]'); if(label) label.textContent=dark?'Light mode':'Dark mode';
    });
  }
  document.addEventListener('DOMContentLoaded',function(){
    update();
    document.querySelectorAll('[data-theme-toggle]').forEach(function(button){
      button.addEventListener('click',function(){
        var next=root.getAttribute('data-theme')==='dark'?'light':'dark';
        root.setAttribute('data-theme',next);
        try{localStorage.setItem('unihop.theme',next)}catch(e){}
        update();
      });
    });
  });
})();
