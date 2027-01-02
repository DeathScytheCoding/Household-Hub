// Keeps the screen where it was when a task button reloads it.

/// <summary>
/// A button on a task row posts a form and the same screen loads again, which would start at the top. A form with
/// the <c>data-keep-place</c> attribute remembers how far down the screen was, so the next task is still under
/// the finger. Without JavaScript the screen simply starts at the top.
/// </summary>
public static class KeepPlace
{
    /// <summary>Added to every signed-in page.</summary>
    public const string Script = """
        (function(){
          const key='hh-keep-place';
          const saved=sessionStorage.getItem(key);
          if(saved){
            sessionStorage.removeItem(key);
            const place=JSON.parse(saved);
            // A different screen, such as the sign-in page after a session ends, starts at the top.
            if(place.path===location.pathname)window.scrollTo(0,place.top);
          }
          document.querySelectorAll('form[data-keep-place]').forEach(function(form){
            form.addEventListener('submit',function(){
              sessionStorage.setItem(key,JSON.stringify({path:location.pathname,top:window.scrollY}));
            });
          });
        })();
        """;

    /// <summary>
    /// Refreshes a screen that was left behind on this device when it comes back into view. It waits until the
    /// server answers, and does nothing while something is typed or a dialog is open, so nothing unsaved is lost.
    /// Only pages opened with GET are refreshed, so a reload never sends a form again.
    /// </summary>
    public const string ReturnScript = """
        (function(){
          const main=document.getElementById('main');
          if(!main||main.dataset.reload!=='yes')return;
          const AWAY_MS=10000,key='hh-keep-place';
          let hiddenAt=0,checking=false;
          function typed(){
            return Array.from(main.querySelectorAll('input,textarea,select')).some(function(field){
              if(field.type==='hidden'||field.type==='submit'||field.type==='button')return false;
              if(field.type==='file')return field.files.length>0;
              // A select with no option marked as selected shows its first option, so that one is the starting choice.
              if(field.tagName==='SELECT'){
                const first=Array.from(field.options).findIndex(function(o){return o.defaultSelected;});
                return field.selectedIndex!==(first<0?0:first);
              }
              if(field.type==='checkbox'||field.type==='radio')return field.checked!==field.defaultChecked;
              return field.value!==field.defaultValue;
            });
          }
          function back(){
            if(checking||!navigator.onLine||document.querySelector('dialog[open]')||typed())return;
            checking=true;
            fetch('/health/ready',{cache:'no-store'}).then(function(answer){
              checking=false;
              // The member may have started typing while the server was answering, so check again before reloading.
              if(!answer.ok||document.querySelector('dialog[open]')||typed())return;
              sessionStorage.setItem(key,JSON.stringify({path:location.pathname,top:window.scrollY}));
              location.reload();
            }).catch(function(){checking=false;});
          }
          document.addEventListener('visibilitychange',function(){
            if(document.hidden){hiddenAt=Date.now();return;}
            if(hiddenAt&&Date.now()-hiddenAt>=AWAY_MS)back();
            hiddenAt=0;
          });
          window.addEventListener('pageshow',function(event){if(event.persisted)back();});
        })();
        """;
}
