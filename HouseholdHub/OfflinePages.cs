/// <summary>
/// The server's part of reading without a connection: which pages a member's saved copy holds, and the switch on
/// the account page that turns the copy on. The copy itself is kept and erased by <c>wwwroot/sw.js</c>.
/// </summary>
public static class OfflinePages
{
    // A household stays well under this. It stops one refresh from using up the request limit.
    private const int MaxPages = 400;
    private const int DaysBack = 31;
    private const int DaysAhead = 62;

    /// <summary>Asks the service worker to bring an existing copy up to date. Runs on every signed-in page.</summary>
    public const string RefreshScript = """
        (function(){
          if(!('serviceWorker' in navigator)||!window.caches)return;
          caches.has('hh-offline-v1').then(function(kept){
            if(!kept||!navigator.onLine)return;
            navigator.serviceWorker.ready.then(function(registration){registration.active.postMessage({type:'SYNC'});});
          });
        })();
        """;

    /// <summary>
    /// Where <c>sw.js</c> writes when a saved page was last updated. Both sides must spell it the same way.
    /// </summary>
    private const string SavedAt = "<p id='offline-when' class='offline-note' role='status' hidden></p>";

    // Shows the offline banner and the notice, and holds back changes until the server answers again. The only thing
    // it stores is that the notice has been shown, so that it does not return on every page, and when it last reloaded.
    private const string BannerScript = """
        (function(){
          const banner=document.getElementById('offline-banner'),notice=document.getElementById('offline-notice');
          const savedCopy=document.body.hasAttribute('data-offline'),TOLD='hh-offline-told';
          const RELOADED='hh-offline-reloaded',RELOAD_EVERY=120000;
          let offline=false,timer=null,typed=false;
          function tell(){
            if(sessionStorage.getItem(TOLD))return;
            sessionStorage.setItem(TOLD,'yes');
            const kept=window.caches?caches.has('hh-offline-v1'):Promise.resolve(false);
            kept.then(function(value){
              if(!offline)return;
              document.getElementById('offline-reading').textContent=value
                ?'You can still read what is saved on this device.'
                :'No copy is saved on this device, so other pages cannot be opened. You can turn one on under Account.';
              notice.showModal();
            });
          }
          function lost(){
            offline=true;
            banner.hidden=false;
            tell();
            if(!timer)timer=setInterval(check,15000);
          }
          function back(){
            // A saved page is replaced by the current one, unless that would throw away something typed. A server
            // that answers but still cannot give this page must not reload it over and over.
            if(savedCopy&&!typed){
              if(Date.now()-Number(sessionStorage.getItem(RELOADED))>RELOAD_EVERY){
                sessionStorage.setItem(RELOADED,String(Date.now()));
                location.reload();
              }
              return;
            }
            sessionStorage.removeItem(TOLD);
            offline=false;
            banner.hidden=true;
            banner.textContent='Offline';
            if(notice.open)notice.close();
            clearInterval(timer);
            timer=null;
          }
          function check(){
            const abort=new AbortController(),limit=setTimeout(function(){abort.abort();},5000);
            fetch('/health/ready',{cache:'no-store',signal:abort.signal}).then(function(answer){
              clearTimeout(limit);
              // Only "the app or its database is down" counts. A proxy that hides the health address still answers.
              if([502,503,504].includes(answer.status))lost();
              else if(offline)back();
              else sessionStorage.removeItem(TOLD);
            }).catch(function(){clearTimeout(limit);lost();});
          }
          document.addEventListener('input',function(){typed=true;});
          // Signing out is let through: it erases the saved copy even without a connection.
          document.addEventListener('submit',function(event){
            if(!offline||event.target.getAttribute('action')==='/logout')return;
            event.preventDefault();
            event.stopImmediatePropagation();
            banner.textContent='Offline. Nothing was saved.';
          },true);
          notice.querySelector('button').addEventListener('click',function(){notice.close();});
          window.addEventListener('offline',lost);
          window.addEventListener('online',check);
          document.addEventListener('visibilitychange',function(){if(!document.hidden)check();});
          if(savedCopy||!navigator.onLine)lost();else check();
        })();
        """;

    private const string SettingScript = """
        (function(){
          const box=document.getElementById('keep-offline'),state=document.getElementById('offline-state');
          if(!('serviceWorker' in navigator)||!window.caches){
            state.textContent='This needs a secure (HTTPS) address.';return;
          }
          caches.has('hh-offline-v1').then(function(kept){box.checked=kept;box.disabled=false;});
          box.addEventListener('change',function(){
            const keep=box.checked;
            box.disabled=true;
            state.textContent=keep?'Saving a copy…':'Removing the copy…';
            navigator.serviceWorker.ready.then(function(registration){
              const channel=new MessageChannel();
              channel.port1.onmessage=function(event){
                box.disabled=false;
                box.checked=event.data.kept;
                state.textContent=event.data.message;
              };
              registration.active.postMessage({type:keep?'KEEP':'FORGET'},[channel.port2]);
            });
          });
        })();
        """;

    /// <summary>The banner and the notice that every signed-in page carries, hidden until the connection is lost.</summary>
    public static string Banner(object? nonce) =>
        "<p id='offline-banner' class='offline-banner' role='alert' hidden>Offline</p>" + SavedAt
        + "<dialog id='offline-notice' aria-labelledby='offline-title'><div><h2 id='offline-title'>You are offline</h2>"
        + "<p id='offline-reading'></p><p>Nothing can be added or changed until the connection returns.</p>"
        + "<button type='button'>Continue</button></div></dialog>"
        + $"<script nonce='{nonce}'>{BannerScript}</script>";

    /// <summary>The section of the account page that turns the copy on or off for this device.</summary>
    public static string Setting(object? nonce) =>
        "<section class='offline-setting'><h2>Read without a connection</h2>"
        + "<p>Keeps a copy of your dashboard, lists, calendar, pages and routines on this device, including your "
        + "personal ones. Turn it on only for a device with a screen lock.</p>"
        + "<label class='check-label'><input type='checkbox' id='keep-offline' disabled>"
        + "<span>Keep a copy on this device</span></label><p id='offline-state' role='status'></p></section>"
        + $"<script nonce='{nonce}'>{SettingScript}</script>";

    /// <summary>Adds the list of pages that a saved copy holds.</summary>
    public static void MapOfflinePages(this IEndpointRouteBuilder app, TimeZoneInfo zone)
    {
        app.MapGet("/offline/pages", async (HttpContext ctx, AuthStore auth, KnowledgeStore knowledge,
            CalendarStore calendar, RoutineStore routines, CancellationToken ct) =>
        {
            var session = await auth.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
            if (session is null)
            {
                return Results.Redirect("/login");
            }

            var pages = new List<string> { "/dashboard", "/lists", "/calendar", "/calendar/upcoming", "/pages", "/routines" };
            var lists = await auth.ListsAsync(session, ct);
            pages.AddRange(lists.Select(list => $"/lists/{list.Id}"));
            pages.AddRange((await knowledge.SearchAsync(session, "", "", ct)).Select(page => $"/pages/{page.Id}"));
            pages.AddRange((await routines.ListAsync(session, ct)).Select(routine => $"/routines/{routine.Id}"));
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
            var events = await calendar.EventsAsync(session, today.AddDays(-DaysBack), today.AddDays(DaysAhead), ct);
            pages.AddRange(events.Select(item => $"/calendar/{item.Id}"));
            foreach (var list in lists.Where(list => !list.IsSimple))
            {
                if (pages.Count >= MaxPages)
                {
                    break;
                }

                var tasks = await auth.ListTasksAsync(session, list.Id, zone, ct);
                pages.AddRange(tasks.Select(task => $"/lists/{list.Id}/tasks/{task.Id}"));
            }

            return Results.Json(new { pages = pages.Take(MaxPages) });
        });
    }
}
