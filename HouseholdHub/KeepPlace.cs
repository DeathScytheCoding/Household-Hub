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
}
