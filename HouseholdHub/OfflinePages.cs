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
