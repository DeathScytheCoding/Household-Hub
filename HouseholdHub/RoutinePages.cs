using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Mvc;

public static class RoutinePages
{
    // Form encoding can use nine bytes for one character, so a full checklist needs more than the app-wide 16 KB limit.
    private const long MaxRoutineRequest = 512 * 1024;
    private static readonly TimeOnly DefaultResetTime = new(4, 0);
    /// <summary>The form as typed, so that a mistake can be shown again without losing anything.</summary>
    private sealed record Draft(string Name, string Items, string Reset, string Interval, string Day, string FirstDate, string Time, bool OnDashboard, bool KeepHistory, bool Remind = false, string ReminderTime = "09:00", int ReminderDays = 127);

    public static void MapRoutinePages(this IEndpointRouteBuilder app, PageRenderer html, Func<IFormCollection, AuthSession, bool> validCsrf, TimeZoneInfo zone)
    {
        app.MapGet("/routines", async (HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var routines = await store.ListAsync(session, ct);
            var body = "<div class='page-meta'><p>Your own checklists. Only you can see them.</p><a class='button-link' href='/routines/new'>New routine</a></div>";
            body += routines.Count == 0
                ? "<section class='next'><h2>No routines yet</h2><p>Make a checklist for something you repeat, such as a morning routine or a weekly reset. It can clear itself on a schedule.</p></section>"
                : "<ul class='cards'>" + string.Concat(routines.Select(r => $"<li><a href='/routines/{r.Id}'><strong>{E(r.Name)}</strong></a>{Progress(r)}<p>{E(DescribeReset(r.Reset))}</p></li>")) + "</ul>";
            return html(ctx, "Routines", body, nav: "routines", session: session);
        });

        app.MapGet("/routines/new", async (HttpContext ctx, AuthStore auth, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var draft = new Draft("", "", "daily", "2", Today(zone).DayOfWeek.ToString("d"), Date(Today(zone).AddDays(1)), Time(DefaultResetTime), true, true);
            return html(ctx, "New routine", Editor(ctx, session, null, draft, zone), nav: "routines", session: session, parents: []);
        });

        app.MapPost("/routines", async (HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session))
            {
                return Results.BadRequest("Invalid request.");
            }

            var draft = ReadDraft(form); var problem = Parse(draft, zone, out var items, out var reset, out var reminder);
            if (problem is not null)
            {
                return html(ctx, "New routine", Editor(ctx, session, null, draft, zone, problem), 400, "routines", session, []);
            }

            var id = await store.CreateAsync(session, draft.Name, draft.OnDashboard, draft.KeepHistory, reset, reminder, items, ct);
            return id is null ? Results.NotFound() : Results.Redirect($"/routines/{id}");
        }).WithMetadata(new RequestSizeLimitAttribute(MaxRoutineRequest));

        app.MapGet("/routines/{id:guid}", async (Guid id, HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            return await store.FindAsync(session, id, ct) is { } routine ? html(ctx, routine.Name, View(ctx, session, routine, zone), nav: "routines", session: session, parents: []) : Results.NotFound();
        });

        app.MapGet("/routines/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            if (await store.FindAsync(session, id, ct) is not { } routine)
            {
                return Results.NotFound();
            }

            var rule = routine.Reset;
            var draft = new Draft(routine.Name, string.Join('\n', routine.Items.Select(item => item.Title)), rule?.Frequency ?? "none",
                (rule?.Frequency.StartsWith("custom-", StringComparison.Ordinal) == true ? rule.Interval : 2).ToString(CultureInfo.InvariantCulture), (rule?.AnchorDate ?? Today(zone)).DayOfWeek.ToString("d"),
                Date(rule?.AnchorDate ?? Today(zone).AddDays(1)), Time(rule?.AnchorTime ?? DefaultResetTime), routine.OnDashboard, routine.KeepHistory,
                routine.Reminder is not null, Time(routine.Reminder?.Time ?? ReminderTiming.DefaultTime), routine.Reminder?.Days ?? 127);
            return html(ctx, "Edit routine", Editor(ctx, session, id, draft, zone), nav: "routines", session: session, parents: [new(routine.Name, $"/routines/{id}")]);
        });

        app.MapPost("/routines/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session))
            {
                return Results.BadRequest("Invalid request.");
            }

            if (await store.FindAsync(session, id, ct) is not { } routine)
            {
                return Results.NotFound();
            }

            var draft = ReadDraft(form); var problem = Parse(draft, zone, out var items, out var reset, out var reminder);
            if (problem is not null)
            {
                return html(ctx, "Edit routine", Editor(ctx, session, id, draft, zone, problem), 400, "routines", session, [new(routine.Name, $"/routines/{id}")]);
            }

            return await store.UpdateAsync(session, id, draft.Name, draft.OnDashboard, draft.KeepHistory, reset, reminder, items, ct) ? Results.Redirect($"/routines/{id}") : Results.NotFound();
        }).WithMetadata(new RequestSizeLimitAttribute(MaxRoutineRequest));

        app.MapPost("/routines/{id:guid}/items", async (Guid id, HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct); var title = form["title"].ToString().Trim();
            if (!validCsrf(form, session))
            {
                return Results.BadRequest("Invalid request.");
            }

            if (title.Length is 0 or > 200 || !RequestGuards.IsSingleLine(title))
            {
                return Results.BadRequest("Enter an item of up to 200 characters.");
            }

            return await store.AddItemAsync(session, id, title, ct) switch
            {
                true => Results.Redirect($"/routines/{id}"),
                false => Results.BadRequest($"A routine can have up to {RoutineStore.MaxItems} items."),
                null => Results.NotFound()
            };
        });

        app.MapPost("/routines/{id:guid}/items/{item:guid}", async (Guid id, Guid item, HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct); var done = form["done"].ToString();
            if (!validCsrf(form, session) || done is not ("yes" or "no"))
            {
                return Results.BadRequest("Invalid request.");
            }

            return await store.SetCheckedAsync(session, id, item, done == "yes", ct) ? Results.Redirect($"/routines/{id}") : Results.NotFound();
        });

        app.MapPost("/routines/{id:guid}/reset", async (Guid id, HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            if (!validCsrf(await ctx.Request.ReadFormAsync(ct), session))
            {
                return Results.BadRequest("Invalid request.");
            }

            return await store.ResetAsync(session, id, ct) ? Results.Redirect($"/routines/{id}") : Results.NotFound();
        });

        app.MapGet("/routines/{id:guid}/history", async (Guid id, HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            if (await store.FindAsync(session, id, ct) is not { } routine)
            {
                return Results.NotFound();
            }

            long? before = long.TryParse(ctx.Request.Query["before"], NumberStyles.None, CultureInfo.InvariantCulture, out var run) ? run : null;
            return html(ctx, "Routine history", History(routine, await store.HistoryAsync(session, id, before, ct), zone), nav: "routines", session: session, parents: [new(routine.Name, $"/routines/{id}")]);
        });

        app.MapPost("/routines/{id:guid}/delete", async (Guid id, HttpContext ctx, AuthStore auth, RoutineStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session) || form["confirm"] != "yes")
            {
                return Results.BadRequest("Invalid request.");
            }

            return await store.DeleteAsync(session, id, ct) ? Results.Redirect("/routines") : Results.NotFound();
        });
    }

    /// <summary>Progress on the routines the member shows on the dashboard, or nothing when there are none.</summary>
    public static string DashboardSection(IReadOnlyList<Routine> routines)
    {
        var shown = routines.Where(r => r.OnDashboard && r.Items.Count > 0).ToList();
        return shown.Count == 0 ? "" : "<section class='routine-section'><h2>Routines</h2><ul class='cards'>" + string.Concat(shown.Select(r =>
            $"<li><a href='/routines/{r.Id}'><strong>{E(r.Name)}</strong></a>{Progress(r)}{(r.Items.FirstOrDefault(item => item.CheckedAt is null) is { } next ? $"<p>Next: {E(next.Title)}</p>" : "")}</li>")) + "</ul></section>";
    }

    private static string Progress(Routine r) => r.Items.Count == 0 ? "<p>No items yet</p>" :
        $"<div class='routine-progress'><progress max='{r.Items.Count}' value='{r.Done}' aria-hidden='true'></progress><span>{(r.Done == r.Items.Count ? "All done" : $"{r.Done} of {r.Items.Count} done")}</span></div>";

    private static string View(HttpContext ctx, AuthSession session, Routine r, TimeZoneInfo zone)
    {
        var csrf = $"<input type='hidden' name='csrf' value='{session.Csrf}'>";
        var body = $"<div class='page-meta'>{Progress(r)}<a class='button-link secondary' href='/routines/{r.Id}/edit'>Edit routine</a></div>";
        if (r.Items.Count > 0)
        {
            body += "<ul class='routine-items'>" + string.Concat(r.Items.Select(item =>
            {
                var done = item.CheckedAt is not null;
                return $"<li><form method='post' action='/routines/{r.Id}/items/{item.Id}'>{csrf}<input type='hidden' name='done' value='{(done ? "no" : "yes")}'><button id='item-{item.Id}' role='checkbox' aria-checked='{(done ? "true" : "false")}'><span class='tick' aria-hidden='true'></span><span>{E(item.Title)}</span></button></form></li>";
            })) + "</ul>";
        }

        if (r.Done > 0)
        {
            body += $"<form class='routine-reset' method='post' action='/routines/{r.Id}/reset'>{csrf}<button>Reset checklist</button><p>{(r.KeepHistory ? "Clears every check mark. What you finished stays in the history." : "Clears every check mark. History is off for this routine.")}</p></form>";
        }

        if (r.Items.Count < RoutineStore.MaxItems)
        {
            body += $"<form class='link-picker' method='post' action='/routines/{r.Id}/items'>{csrf}<label>Add an item<input name='title' maxlength='200' required autocomplete='off'></label><button class='secondary'>Add</button></form>";
        }

        body += $"<p class='field-hint'>{E(DescribeReset(r.Reset))}{(r.NextResetAt is { } next ? $" Next reset: {E(Moment(next, zone))}." : "")}{(r.Reminder is { } reminder ? $" {E(DescribeReminder(reminder))}" : "")}</p><p><a href='/routines/{r.Id}/history'>View history</a></p>";
        body += $"<details class='list-settings'><summary>Delete this routine</summary><form method='post' action='/routines/{r.Id}/delete'>{csrf}<p>This removes the routine and its history. It cannot be undone.</p><label class='check-label'><input type='checkbox' name='confirm' value='yes' required><span>Yes, delete this routine</span></label><button class='danger'>Delete routine</button></form></details>";
        return body + $"<script nonce='{ctx.Items["CspNonce"]}'>{ChecklistScript}</script>";
    }

    private static string History(Routine routine, IReadOnlyList<RoutineRun> runs, TimeZoneInfo zone)
    {
        var body = "";
        if (!routine.KeepHistory)
        {
            body += "<p>History is off for this routine, so new resets are not recorded. Turn it on under Edit routine.</p>";
        }

        if (runs.Count == 0)
        {
            return body + (routine.KeepHistory ? "<p>Nothing here yet. Each time the checklist resets, what you finished is saved here.</p>" : "");
        }

        body += "<ol class='audit-log routine-history'>" + string.Concat(runs.Take(RoutineStore.HistoryPageSize).Select(run =>
        {
            // A run is named after the days its items were checked, because it may be reset much later.
            var times = run.Items.Where(item => item.CheckedAt is not null).Select(item => TimeZoneInfo.ConvertTime(item.CheckedAt!.Value, zone)).ToList();
            var from = Day(times.Min()); var to = Day(times.Max());
            return $"<li><details><summary><strong>{(from == to ? from : $"{from} to {to}")}</strong> <span>{(times.Count == run.Items.Count ? $"All {times.Count} done" : $"{times.Count} of {run.Items.Count} done")}</span></summary><ul>{string.Concat(run.Items.Select(item => $"<li>{(item.CheckedAt is { } at ? $"<span aria-hidden='true'>✓</span> {E(item.Title)} <span>{E(Moment(at, zone))}</span>" : $"<span aria-hidden='true'>–</span> {E(item.Title)} <span>Not done</span>")}</li>"))}</ul><p>{(run.Scheduled ? "Reset on schedule" : "Reset by you")} {E(Moment(run.ResetAt, zone))}</p></details></li>";
        })) + "</ol>";
        return runs.Count > RoutineStore.HistoryPageSize ? body + $"<p><a class='button-link secondary' href='/routines/{routine.Id}/history?before={runs[RoutineStore.HistoryPageSize - 1].Id}'>Older history</a></p>" : body;
    }

    private static string Editor(HttpContext ctx, AuthSession session, Guid? id, Draft draft, TimeZoneInfo zone, string? problem = null)
    {
        static string Option(string value, string label, string selected) => $"<option value='{value}'{(value == selected ? " selected" : "")}>{label}</option>";
        var body = problem is null ? "" : $"<p class='form-problem' role='alert'>{E(problem)}</p>";
        body += $"<form class='routine-editor' method='post' action='{(id is null ? "/routines" : $"/routines/{id}/edit")}'><input type='hidden' name='csrf' value='{session.Csrf}'><label>Name<input name='name' value='{E(draft.Name)}' maxlength='100' required></label>";
        // The HTML parser drops one newline straight after the opening tag, so write one to keep a leading blank line.
        body += $"<label>Items, one per line<textarea name='items' rows='8'>\n{E(draft.Items)}</textarea></label>";
        if (id is not null)
        {
            body += "<p class='field-hint'>Move, add, or remove lines to change the checklist. Rewording a line clears its check mark.</p>";
        }

        body += $"<fieldset class='recurrence'><legend>Automatic reset</legend><label>Reset the checklist<select name='reset'>{Option("none", "Only when I reset it", draft.Reset)}{Option("daily", "Every day", draft.Reset)}{Option("weekly", "Every week", draft.Reset)}{Option("custom-days", "Every few days", draft.Reset)}{Option("custom-weeks", "Every few weeks", draft.Reset)}{Option("custom-months", "Every few months", draft.Reset)}</select></label>";
        body += $"<label data-for='custom'>Number of days, weeks, or months between resets<input name='interval' type='number' min='1' max='999' value='{E(draft.Interval)}'></label><label data-for='custom'>First reset<input name='firstDate' type='date' min='2000-01-01' max='2199-12-31' value='{E(draft.FirstDate)}'></label>";
        body += $"<label data-for='weekly'>Reset day<select name='day'>{string.Concat(Enum.GetValues<DayOfWeek>().Select(day => Option(day.ToString("d"), day.ToString(), draft.Day)))}</select></label>";
        body += $"<label data-for='daily weekly custom'>Reset time<input name='time' type='time' value='{E(draft.Time)}'></label><p>Uses {E(zone.Id)} time. An early morning time keeps a night routine together when it runs past midnight.</p></fieldset>";
        body += $"<fieldset class='recurrence'><legend>Reminder</legend><label class='check-label'><input type='checkbox' name='notifications' value='yes'{(draft.Remind ? " checked" : "")}><span>Remind me if this is not finished</span></label><div data-reminder-fields{(draft.Remind ? "" : " hidden")}><label>Reminder time<input name='reminderTime' type='time' value='{E(draft.ReminderTime)}'></label><div class='day-choices' role='group' aria-label='Reminder days'>{string.Concat(Enum.GetValues<DayOfWeek>().Select(day => $"<label class='check-label'><input type='checkbox' name='remind{day:d}' value='yes'{((draft.ReminderDays & (1 << (int)day)) != 0 ? " checked" : "")}><span>{day.ToString()[..3]}</span></label>"))}</div></div></fieldset>";
        body += $"<label class='check-label'><input type='checkbox' name='dashboard' value='yes'{(draft.OnDashboard ? " checked" : "")}><span>Show progress on the dashboard</span></label><label class='check-label'><input type='checkbox' name='history' value='yes'{(draft.KeepHistory ? " checked" : "")}><span>Keep a history of what I finished before each reset</span></label>";
        body += $"<div class='form-actions'><button>Save routine</button><a class='button-link secondary' href='{(id is null ? "/routines" : $"/routines/{id}")}'>Cancel</a></div></form>";
        return body + $"<script nonce='{ctx.Items["CspNonce"]}'>{EditorScript}</script>";
    }

    // Each tap reloads the page, so put the reader and keyboard focus back where they were.
    private const string ChecklistScript = """
        (function(){
          const key='routine '+location.pathname;
          document.querySelector('main').addEventListener('submit',function(e){
            const button=e.target.querySelector('button[role=checkbox]');
            if(button)sessionStorage.setItem(key,JSON.stringify([scrollY,button.id]));
          });
          const saved=sessionStorage.getItem(key);if(!saved)return;
          sessionStorage.removeItem(key);
          const place=JSON.parse(saved),button=document.getElementById(place[1]);
          if(button)button.focus({preventScroll:true});
          scrollTo(0,place[0]);
        })();
        """;

    private const string EditorScript = """
        (function(){
          const reset=document.querySelector('select[name=reset]');
          function show(){
            const kind=reset.value.split('-')[0];
            document.querySelectorAll('[data-for]').forEach(function(field){field.hidden=!field.dataset.for.split(' ').includes(kind);});
          }
          reset.addEventListener('change',show);window.addEventListener('pageshow',show);show();
        })();
        """;

    private static Draft ReadDraft(IFormCollection form) => new(form["name"].ToString().Trim(), form["items"].ToString().Replace("\r\n", "\n"), form["reset"].ToString(), form["interval"].ToString(),
        form["day"].ToString(), form["firstDate"].ToString(), form["time"].ToString(), form["dashboard"] == "yes", form["history"] == "yes",
        form["notifications"] == "yes", form["reminderTime"].ToString(), Enumerable.Range(0, 7).Where(day => form[$"remind{day}"] == "yes").Sum(day => 1 << day));

    private static string? Parse(Draft draft, TimeZoneInfo zone, out List<string> items, out RecurrenceRule? reset, out RoutineReminder? reminder)
    {
        reset = null; reminder = null;
        items = draft.Items.Split('\n').Select(line => line.Replace('\t', ' ').Trim()).Where(line => line.Length > 0).ToList();
        if (draft.Name.Length is 0 or > 100 || !RequestGuards.IsSingleLine(draft.Name))
        {
            return "Enter a name of up to 100 characters.";
        }

        if (items.Count > RoutineStore.MaxItems)
        {
            return $"Use up to {RoutineStore.MaxItems} items.";
        }

        if (items.Any(item => item.Length > 200))
        {
            return "Shorten each item to 200 characters or fewer.";
        }

        if (!items.All(RequestGuards.IsSingleLine))
        {
            return "Remove unsupported characters from the items.";
        }

        if (draft.Remind)
        {
            if (!ReminderTiming.TryTime(draft.ReminderTime, out var remindAt) || remindAt is null)
            {
                return "Enter a reminder time.";
            }

            if (draft.ReminderDays == 0)
            {
                return "Choose at least one day for the reminder.";
            }

            reminder = new(remindAt.Value, draft.ReminderDays);
        }
        if (draft.Reset == "none")
        {
            return null;
        }

        if (draft.Reset is not ("daily" or "weekly" or "custom-days" or "custom-weeks" or "custom-months"))
        {
            return "Choose when the checklist resets.";
        }

        if (!TimeOnly.TryParseExact(draft.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return "Enter a reset time.";
        }

        var interval = 1; var anchor = Today(zone);
        if (draft.Reset == "weekly")
        {
            if (!int.TryParse(draft.Day, NumberStyles.None, CultureInfo.InvariantCulture, out var day) || day > 6)
            {
                return "Choose a reset day.";
            }

            anchor = anchor.AddDays((day - (int)anchor.DayOfWeek + 7) % 7);
        }
        else if (draft.Reset != "daily")
        {
            if (!int.TryParse(draft.Interval, NumberStyles.None, CultureInfo.InvariantCulture, out interval) || interval is < 1 or > 999)
            {
                return "Enter a number from 1 to 999 for the time between resets.";
            }

            if (!DateOnly.TryParseExact(draft.FirstDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out anchor) || anchor.Year is < 2000 or > 2199)
            {
                return "Choose a date for the first reset.";
            }
        }
        reset = new(draft.Reset, interval, anchor, time, zone.Id, null);
        return null;
    }

    public static string DescribeReset(RecurrenceRule? rule)
    {
        if (rule is null)
        {
            return "Resets only when you reset it.";
        }

        string Every(string unit) => rule.Interval == 1 ? $"every {unit}" : $"every {rule.Interval} {unit}s";
        var when = rule.Frequency switch
        {
            "daily" => "every day",
            "weekly" => $"every {rule.AnchorDate.DayOfWeek}",
            "custom-days" => Every("day"),
            "custom-weeks" => $"{Every("week")} on {rule.AnchorDate.DayOfWeek}",
            _ => $"{Every("month")} on day {rule.AnchorDate.Day}"
        };
        return $"Resets {when} at {(rule.AnchorTime ?? TimeOnly.MinValue).ToString("h:mm tt", CultureInfo.InvariantCulture)}.";
    }

    private static string DescribeReminder(RoutineReminder r) => $"Reminds you {(r.Days == 127 ? "every day" : "on " + string.Join(", ", Enum.GetValues<DayOfWeek>().Where(day => (r.Days & (1 << (int)day)) != 0).Select(day => day.ToString()[..3])))} at {r.Time.ToString("h:mm tt", CultureInfo.InvariantCulture)} if it is not finished.";

    private static async Task<AuthSession?> SessionAsync(HttpContext ctx, AuthStore auth, CancellationToken ct) => await auth.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    private static IResult SignIn(HttpContext ctx) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    private static DateOnly Today(TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Time(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
    private static string Day(DateTimeOffset local) => local.ToString("ddd, MMM d, yyyy", CultureInfo.InvariantCulture);
    private static string Moment(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).ToString("ddd, MMM d, h:mm tt", CultureInfo.InvariantCulture);
    private static string E(string value) => WebUtility.HtmlEncode(value);
}
