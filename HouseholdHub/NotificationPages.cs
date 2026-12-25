using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

public static class NotificationPages
{
    private const int RecentCount = 30;

    public static void MapNotificationPages(this IEndpointRouteBuilder app, PageRenderer html, Func<IFormCollection, AuthSession, bool> validCsrf, TimeZoneInfo zone)
    {
        app.MapGet("/notifications", async (HttpContext ctx, AuthStore auth, ReminderStore store, WebPushSender sender, CancellationToken ct) =>
        {
            var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return KnowledgePages.SignIn(ctx);
            }

            var notice = ctx.Request.Query["test"].ToString() switch
            {
                "sent" => "<p class='form-notice' role='status'>Test sent. It should appear on that device within a minute.</p>",
                "failed" => "<p class='form-problem' role='alert'>The test could not be sent. The device list below shows why.</p>",
                _ => ""
            };
            var body = notice + Recent(session, await store.RecentAsync(session.UserId, RecentCount, ct), zone) + Devices(session, await store.DevicesAsync(session.UserId, ct), sender.PublicKey, zone) + Settings(session, await store.SettingsAsync(session.UserId, ct), zone, SettingsForms.WasSaved(ctx, "settings"));
            return html(ctx, "Notifications", body + $"<script nonce='{ctx.Items["CspNonce"]}'>{DeviceScript}</script>", nav: "notifications", session: session);
        });

        // Notifications link here. A phone is often signed out by the time one is tapped, so signing in continues to the item.
        app.MapGet("/notifications/{id:guid}/open", async (Guid id, HttpContext ctx, AuthStore auth, ReminderStore store, CancellationToken ct) =>
        {
            var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
            if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect($"/login?reminder={id}"); }
            return Results.Redirect((await store.MarkReadAsync(session.UserId, id, ct))?.Url ?? "/dashboard");
        });

        app.MapPost("/notifications/{id:guid}/dismiss", (Guid id, HttpContext ctx, AuthStore auth, ReminderStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, async (session, form) => await store.MarkReadAsync(session.UserId, id, ct) is null ? Results.NotFound() : Results.Redirect(form["returnTo"] == "/dashboard" ? "/dashboard" : "/notifications"), ct));

        app.MapPost("/notifications/settings", (HttpContext ctx, AuthStore auth, ReminderStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, async (session, form) =>
            {
                if (!ReminderTiming.TryTime(form["quietStart"].ToString(), out var start) || !ReminderTiming.TryTime(form["quietEnd"].ToString(), out var end))
                {
                    return Results.BadRequest("Enter valid quiet hours.");
                }

                if (start.HasValue != end.HasValue)
                {
                    return Results.BadRequest("Enter both quiet hours, or clear both to turn them off.");
                }

                if (start is not null && start == end)
                {
                    return Results.BadRequest("Quiet hours must start and end at different times.");
                }

                await store.SaveSettingsAsync(session.UserId, new(form["tasks"] == "yes", form["calendar"] == "yes", form["routines"] == "yes", start, end), ct);
                return Results.Redirect(SettingsForms.SavedAddress("/notifications", "settings"));
            }, ct));

        app.MapPost("/notifications/devices", (HttpContext ctx, AuthStore auth, ReminderStore store, WebPushSender sender, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, async (session, form) =>
            {
                if (sender.PublicKey is null)
                {
                    return Results.BadRequest("Push notifications are not set up on this server.");
                }

                var target = new PushTarget(form["endpoint"].ToString(), form["p256dh"].ToString(), form["auth"].ToString());
                if (!WebPushSender.IsPushService(target.Endpoint))
                {
                    return Results.BadRequest("This browser's push service is not supported.");
                }

                if (!WebPushSender.ValidKeys(target.PublicKey, target.AuthSecret))
                {
                    return Results.BadRequest("This browser sent push keys that are not valid.");
                }

                return await store.SaveDeviceAsync(session.UserId, DeviceName(ctx.Request.Headers.UserAgent.ToString()), target, ct)
                    ? Results.Redirect("/notifications") : Results.BadRequest($"You can turn on up to {ReminderStore.MaxDevices} devices. Remove one you no longer use first.");
            }, ct));

        app.MapPost("/notifications/devices/{id:guid}/remove", (Guid id, HttpContext ctx, AuthStore auth, ReminderStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, async (session, _) => await store.RemoveDeviceAsync(session.UserId, id, ct) ? Results.Redirect("/notifications") : Results.NotFound(), ct));

        app.MapPost("/notifications/devices/{id:guid}/test", (Guid id, HttpContext ctx, AuthStore auth, ReminderStore store, WebPushSender sender, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, async (session, _) =>
            {
                if ((await store.DevicesAsync(session.UserId, ct)).All(d => d.Id != id))
                {
                    return Results.NotFound();
                }

                return Results.Redirect(await store.SendTestAsync(sender, session.UserId, id, DateTimeOffset.UtcNow, ct) is { Outcome: PushOutcome.Accepted } ? "/notifications?test=sent" : "/notifications?test=failed");
            }, ct));
    }

    private static async Task<IResult> ChangeAsync(HttpContext ctx, AuthStore auth, Func<IFormCollection, AuthSession, bool> validCsrf, Func<AuthSession, IFormCollection, Task<IResult>> change, CancellationToken ct)
    {
        var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
        if (session is null)
        {
            return KnowledgePages.SignIn(ctx);
        }

        var form = await ctx.Request.ReadFormAsync(ct);
        return validCsrf(form, session) ? await change(session, form) : Results.BadRequest("Invalid request.");
    }

    /// <summary>Reminders that need attention and those due in the next day, or nothing when both are empty.</summary>
    public static async Task<string> DashboardSectionAsync(ReminderStore store, AuthSession session, TimeZoneInfo zone, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var due = await store.UnreadAsync(session.UserId, now, ct);
        var upcoming = (await store.UpcomingAsync(session.UserId, now, now.AddDays(1), ct)).Take(5).ToList();
        if (due.Count + upcoming.Count == 0)
        {
            return "";
        }

        var body = "<section class='agenda reminders'><div class='agenda-head'><h2>Reminders</h2><a href='/notifications'>All reminders</a></div>";
        if (due.Count > 0)
        {
            body += "<ul class='event-list'>" + string.Concat(due.Select(r => $"<li><div><a href='/notifications/{r.Id}/open'>{E(r.Title)}</a><p>{E(Describe(r, zone))}</p></div><form method='post' action='/notifications/{r.Id}/dismiss'>{Csrf(session)}<input type='hidden' name='returnTo' value='/dashboard'><button class='secondary' aria-label='Dismiss reminder for {E(r.Title)}'>Dismiss</button></form></li>")) + "</ul>";
        }

        if (upcoming.Count > 0)
        {
            body += "<h3>In the next 24 hours</h3><ul class='event-list'>" + string.Concat(upcoming.Select(r => $"<li><span class='event-time'>{E(Moment(r.RemindAt, zone, now))}</span><div><a href='{E(r.Url)}'>{E(r.Title)}</a><p>{E(Describe(r, zone))}</p></div></li>")) + "</ul>";
        }

        return body + "</section>";
    }

    private static string Recent(AuthSession session, IReadOnlyList<Reminder> reminders, TimeZoneInfo zone)
    {
        var body = "<section class='agenda reminders'><h2>Recent reminders</h2>";
        if (reminders.Count == 0)
        {
            return body + "<p>No reminders yet. Turn one on when you add or edit a task, a calendar event, or a routine.</p></section>";
        }

        return body + "<ul class='event-list'>" + string.Concat(reminders.Select(r => $"<li{(r.Read ? " class='read'" : "")}><span class='event-time'>{E(Moment(r.RemindAt, zone, DateTimeOffset.UtcNow))}</span><div><a href='/notifications/{r.Id}/open'>{E(r.Title)}</a><p>{E(Describe(r, zone))}</p></div>{(r.Read ? "" : $"<form method='post' action='/notifications/{r.Id}/dismiss'>{Csrf(session)}<button class='secondary' aria-label='Dismiss reminder for {E(r.Title)}'>Dismiss</button></form>")}</li>")) + $"</ul><p class='field-hint'>Reminders are kept for {ReminderStore.Kept.Days} days.</p></section>";
    }

    private static string Devices(AuthSession session, IReadOnlyList<NotificationDevice> devices, string? publicKey, TimeZoneInfo zone)
    {
        var body = "<section class='agenda' id='devices'><h2>Notifications on your devices</h2>";
        body += publicKey is null
            ? "<p>Push notifications are not set up on this server, so reminders appear only in the app. The README explains how to turn them on.</p>"
            : $"<p id='push-state' role='status'>Checking this device…</p><form id='push-enable' method='post' action='/notifications/devices' data-key='{E(publicKey)}' hidden>{Csrf(session)}<input type='hidden' name='endpoint'><input type='hidden' name='p256dh'><input type='hidden' name='auth'><button>Turn on for this device</button></form><noscript><p>Turning on notifications needs JavaScript.</p></noscript>";
        if (devices.Count > 0)
        {
            body += "<ul class='event-list'>" + string.Concat(devices.Select(d => $"<li data-device='{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(d.Endpoint)))}'><div><strong>{E(d.Name)}</strong> <span class='today-label' data-current hidden>This device</span><p>{E(DeviceStatus(d, zone))}</p></div>{(publicKey is null || d.Status == "expired" ? "" : $"<form method='post' action='/notifications/devices/{d.Id}/test'>{Csrf(session)}<button class='secondary' aria-label='Send a test to {E(d.Name)}'>Send a test</button></form>")}<form method='post' action='/notifications/devices/{d.Id}/remove' data-remove>{Csrf(session)}<button class='secondary' aria-label='Remove {E(d.Name)}'>Remove</button></form></li>")) + "</ul>";
        }

        return body + "<p class='field-hint'>Notifications say only what kind of reminder is due, because anyone can read a lock screen.</p></section>";
    }

    private static string DeviceStatus(NotificationDevice d, TimeZoneInfo zone)
    {
        var last = d.LastSentAt is { } at ? $"Last notification sent {Moment(at, zone, DateTimeOffset.UtcNow)}." : "Nothing sent yet.";
        return d.Status switch
        {
            "expired" => $"{d.LastError} Open Household Hub on it and turn notifications on again.",
            "retrying" => $"{d.LastError} {(d.RetryAt is { } retry ? $"Trying again after {Moment(retry, zone, DateTimeOffset.UtcNow)}. " : "")}{last}",
            _ => last
        };
    }

    private static string Settings(AuthSession session, ReminderSettings s, TimeZoneInfo zone, bool saved)
    {
        static string Check(string name, string label, bool on) => $"<label class='check-label'><input type='checkbox' name='{name}' value='yes'{(on ? " checked" : "")}><span>{label}</span></label>";
        return $"<section class='agenda' id='settings'><h2>What to remind you about</h2><form data-settings method='post' action='/notifications/settings'>{Csrf(session)}{Check("tasks", "Tasks", s.Tasks)}{Check("calendar", "Calendar events, including shared ones", s.Calendar)}{Check("routines", "Routines", s.Routines)}"
            + $"<h3>Quiet hours</h3><p>Your devices stay silent between these times. Anything still waiting arrives as one notification afterward. Uses {E(zone.Id)} time. Clear both to turn quiet hours off.</p><div class='field-pair'><label>From<input type='time' name='quietStart' value='{Clock(s.QuietStart)}'></label><label>To<input type='time' name='quietEnd' value='{Clock(s.QuietEnd)}'></label></div>{SettingsForms.SaveRow("Save settings", saved)}</form></section>";
    }

    /// <summary>The reminder choices for tasks and events. The time applies only to items without a time of their own.</summary>
    public static string TimingFields(int offset, TimeOnly? localTime, bool week, string? noReminder = null, bool on = true)
    {
        string Option(int minutes, string label) => $"<option value='{minutes}'{(on && offset == minutes ? " selected" : "")}>{label}</option>";
        return $"<label>Remind {(noReminder is null ? "me" : "")}<select name='reminderOffset'>{(noReminder is null ? "" : $"<option value='none'{(on ? "" : " selected")}>{noReminder}</option>")}{Option(0, "At the time, or on the day")}{Option(15, "15 minutes before")}{Option(60, "1 hour before")}{Option(1440, "1 day before")}{(week ? Option(10080, "1 week before") : "")}</select></label><label>Reminder time if no time is set above<input type='time' name='reminderTime' value='{Clock(localTime ?? ReminderTiming.DefaultTime)}'></label>";
    }

    private static string Describe(Reminder r, TimeZoneInfo zone)
    {
        if (r.Kind == "routine")
        {
            return "Routine";
        }

        var kind = r.Kind == "task" ? "Task due" : "Event on";
        return $"{kind} {(r.ItemAt is { } at ? TimeZoneInfo.ConvertTime(at, zone).ToString("ddd, MMM d, h:mm tt", CultureInfo.InvariantCulture) : r.ItemDate.ToString("ddd, MMM d", CultureInfo.InvariantCulture))}";
    }

    private static string Moment(DateTimeOffset at, TimeZoneInfo zone, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone); var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var day = local.Date == today ? "Today" : local.Date == today.AddDays(1) ? "Tomorrow" : local.Date == today.AddDays(-1) ? "Yesterday" : local.ToString("ddd, MMM d", CultureInfo.InvariantCulture);
        return $"{day} {local.ToString("h:mm tt", CultureInfo.InvariantCulture)}";
    }

    /// <summary>A name the member can recognize. It is only a label, so a rough guess is enough.</summary>
    public static string DeviceName(string agent)
    {
        bool Has(string text) => agent.Contains(text, StringComparison.OrdinalIgnoreCase);
        var device = Has("iPhone") ? "iPhone" : Has("iPad") ? "iPad" : Has("Android") ? "Android" : Has("Windows") ? "Windows" : Has("Mac OS") ? "Mac" : Has("Linux") ? "Linux" : "Unknown device";
        var browser = Has("Edg") ? "Edge" : Has("Firefox") || Has("FxiOS") ? "Firefox" : Has("SamsungBrowser") ? "Samsung Internet" : Has("Chrome") || Has("CriOS") ? "Chrome" : Has("Safari") ? "Safari" : "";
        return browser.Length == 0 || device is "iPhone" or "iPad" ? device : $"{device}, {browser}";
    }

    private const string DeviceScript = """
        (function(){
          const state=document.getElementById('push-state'),form=document.getElementById('push-enable');
          if(!state)return;
          const say=function(text,offer){state.textContent=text;form.hidden=!offer;};
          const supported=window.isSecureContext&&'serviceWorker' in navigator&&'PushManager' in window&&'Notification' in window;
          let subscription=null,row=null;
          const bytes=function(text){return Uint8Array.from(atob(text.replace(/-/g,'+').replace(/_/g,'/')),function(c){return c.charCodeAt(0);});};
          const sameKey=function(sub){
            const used=sub.options&&sub.options.applicationServerKey,key=bytes(form.dataset.key);
            if(!used)return true;
            const view=new Uint8Array(used);
            return view.length===key.length&&view.every(function(b,i){return b===key[i];});
          };
          async function check(){
            if(!supported){
              const apple=/iPhone|iPad/.test(navigator.userAgent)||(navigator.platform==='MacIntel'&&navigator.maxTouchPoints>1);
              say(!window.isSecureContext?'Notifications need a secure (HTTPS) address.':apple?'On an iPhone or iPad, add Household Hub to the Home Screen from the Share menu, then open it from there to turn on notifications.':'This browser cannot show notifications.',false);
              return;
            }
            if(Notification.permission==='denied'){say('Notifications are blocked for Household Hub. Allow them in this device\'s settings, then reload this page.',false);return;}
            const registration=await navigator.serviceWorker.getRegistration('/');
            subscription=registration&&await registration.pushManager.getSubscription();
            if(subscription&&sameKey(subscription)){
              const hash=new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(subscription.endpoint)));
              const id=Array.from(hash,function(b){return b.toString(16).padStart(2,'0');}).join('');
              row=document.querySelector('[data-device="'+id+'"]');
            }
            if(row)row.querySelector('[data-current]').hidden=false;
            // An expired device has no test button and needs to be turned on again.
            if(row&&row.querySelector('form[action$="/test"]'))say('Notifications are on for this device.',false);
            else say('Notifications are off for this device.',true);
          }
          form.addEventListener('submit',async function(e){
            e.preventDefault();
            const button=form.querySelector('button');button.disabled=true;
            try{
              if(await Notification.requestPermission()!=='granted'){say('Notifications were not allowed, so nothing was turned on.',true);return;}
              await navigator.serviceWorker.register('/sw.js',{updateViaCache:'none'});
              const registration=await navigator.serviceWorker.ready;
              // A listed but expired address, or one made for another key, has to be replaced.
              const old=await registration.pushManager.getSubscription();
              if(old&&(row||!sameKey(old)))await old.unsubscribe();
              const sub=(await registration.pushManager.getSubscription())||await registration.pushManager.subscribe({userVisibleOnly:true,applicationServerKey:bytes(form.dataset.key)});
              const keys=sub.toJSON().keys;
              form.elements.endpoint.value=sub.endpoint;form.elements.p256dh.value=keys.p256dh;form.elements.auth.value=keys.auth;
              form.submit();
            }catch(error){say('Notifications could not be turned on: '+error.message,true);}
            finally{button.disabled=false;}
          });
          document.querySelectorAll('[data-remove]').forEach(function(remove){
            remove.addEventListener('submit',async function(e){
              if(!subscription||remove.closest('[data-device]')!==row)return;
              e.preventDefault();
              try{await subscription.unsubscribe();}finally{remove.submit();}
            });
          });
          check().catch(function(){say('This device could not be checked. Reload the page to try again.',false);});
        })();
        """;

    private static string Csrf(AuthSession session) => $"<input type='hidden' name='csrf' value='{session.Csrf}'>";
    private static string Clock(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
    private static string E(string value) => WebUtility.HtmlEncode(value);
}
