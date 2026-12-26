using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Mvc;

public static class CalendarPages
{
    private const int UpcomingDays = 30;
    private const int DashboardDays = 7;
    // Form encoding can use nine bytes for one character, so full notes need more than the app-wide 16 KB limit.
    private const long MaxEventRequest = 64 * 1024;
    private static readonly DateOnly Earliest = new(2000, 1, 1);
    private static readonly DateOnly Latest = new(2199, 12, 31);

    /// <summary>The form as the member typed it, so a rejected save keeps every field.</summary>
    private sealed record Draft(string Title, string Location, string Notes, bool Shared, bool AllDay, string StartDate, string StartTime, string EndDate, string EndTime, string Frequency = "none", string Interval = "1", string Until = "", int Version = 0, string Reminder = "none", string ReminderTime = "");

    public static void MapCalendarPages(this IEndpointRouteBuilder app, PageRenderer html, Func<IFormCollection, AuthSession, bool> validCsrf, TimeZoneInfo zone, Func<RecurrenceRule?, TimeZoneInfo, string> repeatFields)
    {
        app.MapGet("/calendar", async (HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
        {
            var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return KnowledgePages.SignIn(ctx);
            }

            var today = Today(zone);
            var day = Day(ctx.Request.Query["day"]);
            var month = DateOnly.TryParseExact(ctx.Request.Query["month"], "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) && parsed >= Earliest && parsed <= Latest ? parsed : FirstOfMonth(day ?? today);
            // Without a chosen day, show today, or the first day when looking at another month.
            var selected = day ?? (FirstOfMonth(today) == month ? today : month);
            var gridStart = month.AddDays(-(int)month.DayOfWeek);
            var gridEnd = month.AddMonths(1).AddDays(-1); gridEnd = gridEnd.AddDays(6 - (int)gridEnd.DayOfWeek);
            var from = selected < gridStart ? selected : gridStart; var to = selected > gridEnd ? selected : gridEnd;
            // A chosen day far from the month would load everything in between.
            if (to.DayNumber - from.DayNumber > 62) { selected = month; from = gridStart; to = gridEnd; }
            var occurrences = Occurrences(await store.EventsAsync(session, from, to, ct), from, to, zone);
            return html(ctx, "Calendar", MonthView(occurrences, month, gridStart, gridEnd, selected, today), nav: "calendar", session: session);
        });

        app.MapGet("/calendar/upcoming", async (HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
        {
            var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return KnowledgePages.SignIn(ctx);
            }

            var today = Today(zone); var from = Day(ctx.Request.Query["from"]) ?? today; var to = from.AddDays(UpcomingDays - 1);
            return html(ctx, "Calendar", ListView(Occurrences(await store.EventsAsync(session, from, to, ct), from, to, zone), from, to, today), nav: "calendar", session: session);
        });

        app.MapGet("/calendar/new", async (HttpContext ctx, AuthStore auth, CancellationToken ct) =>
        {
            var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return KnowledgePages.SignIn(ctx);
            }

            return html(ctx, "New event", Editor(ctx, session, null, new("", "", "", false, false, Iso(Day(ctx.Request.Query["date"]) ?? Today(zone)), "", "", ""), true, zone, repeatFields), nav: "calendar", session: session, parents: []);
        });

        app.MapPost("/calendar", async (HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
        {
            var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return KnowledgePages.SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session))
            {
                return Results.BadRequest("Invalid request.");
            }

            var draft = ReadDraft(form); var (details, problem) = Parse(draft, zone);
            if (details is null)
            {
                return html(ctx, "New event", Editor(ctx, session, null, draft, true, zone, repeatFields, problem), 400, "calendar", session, []);
            }

            var id = await store.CreateAsync(session, details, ct);
            return id is null ? Results.NotFound() : Results.Redirect($"/calendar/{id}");
        }).WithMetadata(new RequestSizeLimitAttribute(MaxEventRequest));

        app.MapGet("/calendar/{id:guid}", async (Guid id, HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
        {
            var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return KnowledgePages.SignIn(ctx);
            }

            if (await store.EventAsync(session, id, ct) is not { } item)
            {
                return Results.NotFound();
            }

            var today = Today(zone);
            var occurrence = Day(ctx.Request.Query["date"]) is { } date ? CalendarSchedule.On(item, date, zone) : null;
            var upcoming = occurrence is null ? CalendarSchedule.From(item, today, zone).FirstOrDefault() : null;
            var body = Detail(item, occurrence ?? upcoming, session, zone) + TaskLinks(item, session, await store.TasksForEventAsync(session, id, ct), await store.PickerTasksAsync(session, id, ct));
            // The content security policy blocks inline confirm() handlers, so deletion uses a required checkbox, as on pages.
            body += $"<details class='list-settings'><summary>Delete this event</summary><form method='post' action='/calendar/{id}/delete'>{Csrf(session)}<p>{(item.Repeats ? "This removes every date of the event, past and future" : "This removes the event")}{(item.IsShared ? ", for everyone in the household." : ".")} It cannot be undone.</p><label class='check-label'><input type='checkbox' name='confirm' value='yes' required><span>Yes, delete this event</span></label><button class='danger'>Delete event</button></form></details>";
            return html(ctx, item.Title, body, nav: "calendar", session: session, parents: []);
        });

        app.MapGet("/calendar/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
        {
            var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return KnowledgePages.SignIn(ctx);
            }

            if (await store.EventAsync(session, id, ct) is not { } item)
            {
                return Results.NotFound();
            }

            var draft = new Draft(item.Title, item.Location, item.Notes, item.IsShared, item.AllDay, Iso(item.StartDate), Clock(item.StartTime), item.EndDate == item.StartDate ? "" : Iso(item.EndDate), Clock(item.EndTime),
                item.Frequency, item.Interval.ToString(CultureInfo.InvariantCulture), item.UntilDate is { } until ? Iso(until) : "", item.Version,
                item.ReminderOffset?.ToString(CultureInfo.InvariantCulture) ?? "none", Clock(item.ReminderTime));
            return html(ctx, "Edit event", Editor(ctx, session, id, draft, item.OwnerId == session.UserId, TimeZoneInfo.FindSystemTimeZoneById(item.TimeZoneId), repeatFields), nav: "calendar", session: session, parents: [new(item.Title, $"/calendar/{id}")]);
        });

        app.MapPost("/calendar/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
        {
            var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return KnowledgePages.SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session) || !int.TryParse(form["version"], NumberStyles.None, CultureInfo.InvariantCulture, out var version))
            {
                return Results.BadRequest("Invalid request.");
            }

            if (await store.EventAsync(session, id, ct) is not { } item)
            {
                return Results.NotFound();
            }
            // An event keeps the time zone it was entered in, even if the household's setting changes later.
            var eventZone = TimeZoneInfo.FindSystemTimeZoneById(item.TimeZoneId);
            var draft = ReadDraft(form) with { Version = version }; var (details, problem) = Parse(draft, eventZone); var status = 400;
            if (details is not null)
            {
                var result = await store.UpdateAsync(session, id, version, details, ct);
                if (result == EventSaveResult.Saved)
                {
                    return Results.Redirect($"/calendar/{id}");
                }

                if (result == EventSaveResult.NotFound || await store.EventAsync(session, id, ct) is not { } latest)
                {
                    return Results.NotFound();
                }

                problem = "This event changed while you were editing, so your version below is not saved yet. Open the event in another tab to compare. Saving again replaces the newer version.";
                draft = draft with { Version = latest.Version }; status = 409;
            }
            return html(ctx, "Edit event", Editor(ctx, session, id, draft, item.OwnerId == session.UserId, eventZone, repeatFields, problem), status, "calendar", session, [new(item.Title, $"/calendar/{id}")]);
        }).WithMetadata(new RequestSizeLimitAttribute(MaxEventRequest));

        app.MapPost("/calendar/{id:guid}/delete", (Guid id, HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, "/calendar", async (session, form) => form["confirm"] == "yes" ? await store.DeleteAsync(session, id, ct) : null, ct));
        app.MapPost("/calendar/{id:guid}/skip", (Guid id, HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, $"/calendar/{id}", async (session, form) =>
            {
                if (Day(form["date"]) is not { } date)
                {
                    return null;
                }

                return await store.EventAsync(session, id, ct) is { } item && CalendarSchedule.IsScheduled(item, date) && await store.SkipAsync(session, id, date, ct);
            }, ct));
        app.MapPost("/calendar/{id:guid}/unskip", (Guid id, HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, $"/calendar/{id}", async (session, form) => Day(form["date"]) is { } date ? await store.UnskipAsync(session, id, date, ct) : null, ct));
        app.MapPost("/calendar/{id:guid}/tasks", (Guid id, HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, $"/calendar/{id}#tasks", async (session, form) => Guid.TryParse(form["task"], out var task) ? await store.LinkTaskAsync(session, id, task, ct) : null, ct));
        app.MapPost("/calendar/{id:guid}/tasks/remove", (Guid id, HttpContext ctx, AuthStore auth, CalendarStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, $"/calendar/{id}#tasks", async (session, form) => Guid.TryParse(form["task"], out var task) ? await store.UnlinkTaskAsync(session, id, task, ct) : null, ct));
    }

    /// <summary>Runs a small form. A null result means the form was not valid; false means the event or item is not there.</summary>
    private static async Task<IResult> ChangeAsync(HttpContext ctx, AuthStore auth, Func<IFormCollection, AuthSession, bool> validCsrf, string returnTo, Func<AuthSession, IFormCollection, Task<bool?>> change, CancellationToken ct)
    {
        var session = await KnowledgePages.SessionAsync(ctx, auth, ct);
        if (session is null)
        {
            return KnowledgePages.SignIn(ctx);
        }

        var form = await ctx.Request.ReadFormAsync(ct);
        if (!validCsrf(form, session))
        {
            return Results.BadRequest("Invalid request.");
        }

        return await change(session, form) switch { true => Results.Redirect(returnTo), false => Results.NotFound(), _ => Results.BadRequest("Invalid request.") };
    }

    /// <summary>Today's events and the next few days, or nothing when both are empty.</summary>
    public static async Task<string> DashboardSectionAsync(CalendarStore store, AuthSession session, TimeZoneInfo zone, DateOnly today, CancellationToken ct)
    {
        var to = today.AddDays(DashboardDays);
        var all = Occurrences(await store.EventsAsync(session, today, to, ct), today, to, zone);
        var current = all.Where(o => o.FirstDay <= today).ToList();
        // A daily event would otherwise fill the list, so each event appears once.
        var next = all.Where(o => o.FirstDay > today && current.All(c => c.Event.Id != o.Event.Id)).DistinctBy(o => o.Event.Id).Take(5).ToList();
        if (current.Count + next.Count == 0)
        {
            return "";
        }

        var body = "<section class='agenda'><div class='agenda-head'><h2>Calendar</h2><a href='/calendar'>Open calendar</a></div>";
        if (current.Count > 0)
        {
            body += $"<h3>Today</h3><ul class='event-list'>{string.Concat(current.Select(o => EventRow(o, DayTime(o, today))))}</ul>";
        }

        if (next.Count > 0)
        {
            body += $"<h3>Coming up</h3><ul class='event-list'>{string.Concat(next.Select(o => EventRow(o, $"{Text(o.FirstDay, "ddd, MMM d")} · {DayTime(o, o.FirstDay)}")))}</ul>";
        }

        return body + "</section>";
    }

    /// <summary>Events linked to a task, shown on the task's page.</summary>
    public static async Task<string> TaskSectionAsync(CalendarStore store, AuthSession session, Guid task, TimeZoneInfo zone, CancellationToken ct)
    {
        var events = await store.EventsForTaskAsync(session, task, ct); var today = Today(zone);
        return events.Count == 0 ? "" : "<section class='page-links'><h2>On the calendar</h2><ul>" + string.Concat(events.Select(e => $"<li><a href='/calendar/{e.Id}'>{E(e.Title)}</a> <span>{E(When(CalendarSchedule.From(e, today, zone).FirstOrDefault() ?? CalendarSchedule.First(e, zone)))}</span></li>")) + "</ul></section>";
    }

    private static List<EventOccurrence> Occurrences(IEnumerable<CalendarEvent> events, DateOnly from, DateOnly to, TimeZoneInfo zone) =>
        // All-day events come first in each day, then by start time.
        events.SelectMany(e => CalendarSchedule.Between(e, from, to, zone)).OrderBy(o => o.FirstDay).ThenBy(o => o.Start ?? DateTime.MinValue).ThenBy(o => o.Event.Title, StringComparer.OrdinalIgnoreCase).ToList();

    private static List<EventOccurrence> OnDay(IEnumerable<EventOccurrence> occurrences, DateOnly day) =>
        occurrences.Where(o => o.FirstDay <= day && o.LastDay >= day).OrderBy(o => o.Start is not null && o.FirstDay == day).ToList();

    private static string Header(bool month, DateOnly date) =>
        $"<div class='calendar-head'><nav class='view-switch' aria-label='Calendar view'><a href='/calendar'{(month ? " aria-current='page'" : "")}>Month</a><a href='/calendar/upcoming'{(month ? "" : " aria-current='page'")}>List</a></nav><a class='button-link' href='/calendar/new?date={Iso(date)}'>New event</a></div>";

    private static string MonthView(List<EventOccurrence> occurrences, DateOnly month, DateOnly gridStart, DateOnly gridEnd, DateOnly selected, DateOnly today)
    {
        string MonthLink(DateOnly target, string label, string text) => target < Earliest || target > Latest ? "" : $"<a class='secondary-button' href='/calendar?month={Text(target, "yyyy-MM")}' aria-label='{label}'>{text}</a>";
        var body = Header(true, selected) + $"<div class='calendar-nav'><h2>{Text(month, "MMMM yyyy")}</h2><div>{MonthLink(month.AddMonths(-1), "Previous month", "&larr;")}<a class='secondary-button' href='/calendar'>Today</a>{MonthLink(month.AddMonths(1), "Next month", "&rarr;")}</div></div>";
        body += "<table class='month'><thead><tr>" + string.Concat(Enumerable.Range(0, 7).Select(i => $"<th scope='col'><abbr title='{(DayOfWeek)i}'>{((DayOfWeek)i).ToString()[..3]}</abbr></th>")) + "</tr></thead><tbody>";
        for (var day = gridStart; day <= gridEnd; day = day.AddDays(1))
        {
            var events = OnDay(occurrences, day);
            if (day.DayOfWeek == DayOfWeek.Sunday)
            {
                body += "<tr>";
            }

            var classes = (day.Month == month.Month ? "" : " other") + (day == today ? " today" : "") + (day == selected ? " selected" : "");
            body += $"<td class='day{classes}'><a class='day-number' href='/calendar?month={Text(month, "yyyy-MM")}&amp;day={Iso(day)}#day' aria-label='{Text(day, "dddd, MMMM d")}{(day == today ? ", today" : "")}, {Count(events.Count)}'{(day == selected ? " aria-current='date'" : "")}>{day.Day}</a>";
            if (events.Count > 0)
            {
                // Phones show the marks and open the day below. Wider screens show the titles.
                body += $"<span class='day-marks' aria-hidden='true'>{string.Concat(events.Take(3).Select(o => $"<i class='{Kind(o.Event)}'></i>"))}</span><ul class='day-events'>";
                body += string.Concat(events.Take(events.Count > 3 ? 2 : 3).Select(o => $"<li><a class='chip {Kind(o.Event)}' href='{Url(o)}'>{(o.Start is { } start && o.FirstDay == day ? $"<span>{ShortTime(start)}</span> " : "")}{E(o.Event.Title)}</a></li>"));
                if (events.Count > 3)
                {
                    body += $"<li class='more' aria-hidden='true'>{events.Count - 2} more</li>";
                }

                body += "</ul>";
            }
            body += "</td>" + (day.DayOfWeek == DayOfWeek.Saturday ? "</tr>" : "");
        }
        body += "</tbody></table><p class='calendar-key'><i class='shared'></i> Shared with household <i class='personal'></i> Personal</p>";
        var chosen = OnDay(occurrences, selected);
        body += $"<section class='agenda' id='day'><div class='agenda-head'><h2>{Text(selected, "dddd, MMMM d")}</h2><a href='/calendar/new?date={Iso(selected)}'>Add event</a></div>";
        return body + (chosen.Count == 0 ? "<p>No events on this day.</p>" : $"<ul class='event-list'>{string.Concat(chosen.Select(o => EventRow(o, DayTime(o, selected))))}</ul>") + "</section>";
    }

    private static string ListView(List<EventOccurrence> occurrences, DateOnly from, DateOnly to, DateOnly today)
    {
        string RangeLink(DateOnly target, string text) => target < Earliest || target > Latest ? "" : $"<a class='secondary-button' href='/calendar/upcoming?from={Iso(target)}'>{text}</a>";
        var body = Header(false, from) + $"<div class='calendar-nav'><h2>{Text(from, from.Year == to.Year ? "MMM d" : "MMM d, yyyy")} to {Text(to, "MMM d, yyyy")}</h2><div>{RangeLink(from.AddDays(-UpcomingDays), "Earlier")}<a class='secondary-button' href='/calendar/upcoming'>Today</a>{RangeLink(from.AddDays(UpcomingDays), "Later")}</div></div>";
        if (occurrences.Count == 0)
        {
            return body + "<section class='next'><h2>No events in these 30 days</h2><p>Add appointments, trips, birthdays, or anything else your household should remember.</p></section>";
        }
        // An event already under way is listed on the first day shown.
        foreach (var day in occurrences.GroupBy(o => o.FirstDay < from ? from : o.FirstDay))
        {
            body += $"<section class='agenda'><h2>{Text(day.Key, "dddd, MMMM d")}{(day.Key == today ? " <span class='today-label'>Today</span>" : "")}</h2><ul class='event-list'>{string.Concat(day.OrderBy(o => o.Start is not null && o.FirstDay == day.Key).Select(o => EventRow(o, DayTime(o, day.Key) + (o.LastDay > day.Key && o.LastDay.DayNumber - o.FirstDay.DayNumber > 1 ? $" · Until {Text(o.LastDay, "ddd, MMM d")}" : ""))))}</ul></section>";
        }

        return body;
    }

    private static string EventRow(EventOccurrence o, string time) =>
        $"<li class='{Kind(o.Event)}'><span class='event-time'>{time}</span><div><a href='{Url(o)}'>{E(o.Event.Title)}</a><p>{(o.Event.IsShared ? "Shared with household" : "Personal")}{(o.Event.Repeats ? $" · {E(Recurrence.Describe(o.Event.Rule))}" : "")}{(o.Event.Location.Length == 0 ? "" : $" · {E(o.Event.Location)}")}</p></div></li>";

    private static string Detail(CalendarEvent item, EventOccurrence? occurrence, AuthSession session, TimeZoneInfo zone)
    {
        var shown = occurrence ?? CalendarSchedule.First(item, zone);
        var body = $"<div class='page-meta'><p>{(item.IsShared ? "Shared with household" : "Personal event")} · Updated {Text(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(item.UpdatedAt, zone).DateTime), "MMM d, yyyy")}{(item.UpdatedBy is null ? "" : $" by {E(item.UpdatedBy)}")}</p><a class='button-link' href='/calendar/{item.Id}/edit'>Edit event</a></div>";
        body += $"<section class='next event-detail'><h2>{E(When(shown))}</h2>";
        if (item.Repeats)
        {
            body += $"<p>{E(Recurrence.Describe(item.Rule))} from {Text(item.StartDate, "MMM d, yyyy")}{(item.UntilDate is { } until ? $" until {Text(until, "MMM d, yyyy")}" : "")}</p>";
        }

        if (item.TimeZoneId != zone.Id && !item.AllDay)
        {
            body += $"<p>Entered in {E(item.TimeZoneId)} time and shown in {E(zone.Id)} time.</p>";
        }

        if (item.ReminderOffset is { } offset)
        {
            body += $"<p>Reminder: {E(ReminderTiming.Describe(offset, !item.AllDay, item.ReminderTime))}</p>";
        }

        if (item.Location.Length > 0)
        {
            body += $"<h3>Location</h3><p>{E(item.Location)}</p>";
        }

        if (item.Notes.Length > 0)
        {
            body += $"<h3>Notes</h3><p class='event-notes'>{E(item.Notes)}</p>";
        }

        body += $"<p><a href='/calendar?day={Iso(shown.FirstDay)}#day'>See this day on the calendar</a></p></section>";
        if (item.Repeats && occurrence is not null)
        {
            body += $"<details class='list-settings'><summary>Remove only {Text(occurrence.Date, "MMM d")}</summary><form method='post' action='/calendar/{item.Id}/skip'>{Csrf(session)}<input type='hidden' name='date' value='{Iso(occurrence.Date)}'><p>The event stays on all its other dates. You can put this date back later.</p><button class='danger'>Remove {Text(occurrence.Date, "ddd, MMM d, yyyy")}</button></form></details>";
        }

        if (item.SkippedDates.Count > 0)
        {
            body += "<section class='page-links'><h2>Removed dates</h2><ul>" + string.Concat(item.SkippedDates.Select(d => $"<li>{Text(d, "ddd, MMM d, yyyy")}<form method='post' action='/calendar/{item.Id}/unskip'>{Csrf(session)}<input type='hidden' name='date' value='{Iso(d)}'><button class='secondary' aria-label='Put back {Text(d, "MMM d, yyyy")}'>Put back</button></form></li>")) + "</ul></section>";
        }

        return body;
    }

    private static string TaskLinks(CalendarEvent item, AuthSession session, IReadOnlyList<EventTask> linked, IReadOnlyList<EventTask> choices)
    {
        var body = "<section class='page-links' id='tasks'><h2>Linked tasks</h2>";
        if (linked.Count > 0)
        {
            body += "<ul>" + string.Concat(linked.Select(t => $"<li><a href='/lists/{t.ListId}/tasks/{t.Id}'>{E(t.Title)}</a> <span>{E(t.ListName)}</span>{(item.IsShared && !t.IsShared ? " <span class='private-note'>Personal task. Other members cannot see this link.</span>" : "")}<form method='post' action='/calendar/{item.Id}/tasks/remove'>{Csrf(session)}<input type='hidden' name='task' value='{t.Id}'><button class='secondary' aria-label='Remove link to {E(t.Title)}'>Remove</button></form></li>")) + "</ul>";
        }

        if (choices.Count > 0)
        {
            body += $"<form class='link-picker' method='post' action='/calendar/{item.Id}/tasks'>{Csrf(session)}<label>Link a task<select name='task' required><option value=''>Choose a task</option>{string.Concat(choices.GroupBy(t => t.ListId).Select(g => $"<optgroup label='{E(g.First().ListName)}{(g.First().IsShared ? "" : " (personal)")}'>{string.Concat(g.Select(t => $"<option value='{t.Id}'>{E(t.Title)}</option>"))}</optgroup>"))}</select></label><button class='secondary'>Link task</button></form>";
        }
        else if (linked.Count == 0)
        {
            body += "<p>No unfinished tasks to link. <a href='/lists'>Open your lists</a></p>";
        }

        return body + "</section>";
    }

    private static string Editor(HttpContext ctx, AuthSession session, Guid? id, Draft draft, bool isOwner, TimeZoneInfo zone, Func<RecurrenceRule?, TimeZoneInfo, string> repeatFields, string? problem = null)
    {
        var action = id is null ? "/calendar" : $"/calendar/{id}/edit"; var cancel = id is null ? "/calendar" : $"/calendar/{id}";
        var rule = draft.Frequency == "none" ? null : new RecurrenceRule(draft.Frequency, int.TryParse(draft.Interval, NumberStyles.None, CultureInfo.InvariantCulture, out var interval) ? interval : 1, default, null, zone.Id, Day(draft.Until));
        var body = problem is null ? "" : $"<p class='form-problem' role='alert'>{E(problem)}</p>";
        if (id is not null && draft.Frequency != "none")
        {
            body += "<p class='field-hint'>Changes apply to every date of this event, including past ones. A new start date or repeat schedule also brings back any dates you removed.</p>";
        }

        body += $"<form class='event-editor' method='post' action='{action}'>{Csrf(session)}<input type='hidden' name='version' value='{draft.Version}'><label>Title<input name='title' value='{E(draft.Title)}' maxlength='200' required></label>";
        body += $"<label class='check-label'><input type='checkbox' name='allDay' value='yes'{(draft.AllDay ? " checked" : "")}><span>All day</span></label>";
        body += $"<div class='field-pair'><label>Starts<input type='date' name='startDate' value='{E(draft.StartDate)}' min='2000-01-01' max='2199-12-31' required></label><label data-time>Start time<input type='time' name='startTime' value='{E(draft.StartTime)}'></label></div>";
        body += $"<div class='field-pair'><label>Ends (if on another day)<input type='date' name='endDate' value='{E(draft.EndDate)}' min='2000-01-01' max='2199-12-31'></label><label data-time>End time (optional)<input type='time' name='endTime' value='{E(draft.EndTime)}'></label></div>";
        body += repeatFields(rule, zone);
        var reminder = ReminderTiming.TryOffset(draft.Reminder, out var offset); ReminderTiming.TryTime(draft.ReminderTime, out var reminderTime);
        body += $"<fieldset class='recurrence'><legend>Reminder</legend>{NotificationPages.TimingFields(offset, reminderTime, week: true, "No reminder", reminder)}<p>A shared event reminds everyone in the household. Each member can turn calendar reminders off for themselves.</p></fieldset>";
        body += $"<label>Location (optional)<input name='location' value='{E(draft.Location)}' maxlength='200'></label>";
        // The HTML parser drops one newline straight after the opening tag, so write one to keep the member's own.
        body += $"<label>Notes (optional)<textarea name='notes' maxlength='4000'>\n{E(draft.Notes)}</textarea></label>";
        body += isOwner ? $"<label class='check-label'><input type='checkbox' name='shared' value='yes'{(draft.Shared ? " checked" : "")}><span>Share with household (everyone can see and edit)</span></label>" : "<p>Shared with household. Only the member who created this event can make it personal.</p>";
        body += $"<div class='form-actions'><button>Save event</button><a class='button-link secondary' href='{cancel}'>Cancel</a></div></form>";
        return body + $"<script nonce='{ctx.Items["CspNonce"]}'>{EditorScript}</script>";
    }

    private const string EditorScript = """
        (function(){
          const form=document.querySelector('.event-editor'),allDay=form.elements.allDay,start=form.elements.startTime;
          function update(){
            form.querySelectorAll('[data-time]').forEach(function(label){label.hidden=allDay.checked;});
            start.required=!allDay.checked;
          }
          allDay.addEventListener('change',update);window.addEventListener('pageshow',update);update();
        })();
        """;

    private static Draft ReadDraft(IFormCollection form) => new(form["title"].ToString().Trim(), form["location"].ToString().Trim(), form["notes"].ToString().ReplaceLineEndings("\n").Trim(), form["shared"] == "yes", form["allDay"] == "yes",
        form["startDate"].ToString(), form["startTime"].ToString(), form["endDate"].ToString(), form["endTime"].ToString(), form["recurrence"].ToString() is { Length: > 0 } frequency ? frequency : "none", form["interval"].ToString(), form["untilDate"].ToString(), Reminder: form["reminderOffset"].ToString() is { Length: > 0 } reminder ? reminder : "none", ReminderTime: form["reminderTime"].ToString());

    private static (CalendarEventDetails? Details, string? Problem) Parse(Draft draft, TimeZoneInfo zone)
    {
        if (draft.Title.Length is 0 or > 200)
        {
            return (null, "Enter a title of up to 200 characters.");
        }

        if (draft.Location.Length > 200)
        {
            return (null, "Use a location of up to 200 characters.");
        }

        if (draft.Notes.Length > 4000)
        {
            return (null, "Shorten the notes to 4,000 characters or fewer.");
        }

        if (!RequestGuards.IsSingleLine(draft.Title + draft.Location))
        {
            return (null, "Remove unsupported characters from the title and location.");
        }

        if (Day(draft.StartDate) is not { } start)
        {
            return (null, "Choose a start date from 2000 to 2199.");
        }

        var end = start;
        if (draft.EndDate.Length > 0) { if (Day(draft.EndDate) is not { } chosen) { return (null, "Choose an end date from 2000 to 2199."); } end = chosen; }
        TimeOnly? startTime = null, endTime = null;
        if (!draft.AllDay)
        {
            if (Time(draft.StartTime) is not { } from)
            {
                return (null, "Enter a start time, or choose All day.");
            }

            startTime = from;
            if (draft.EndTime.Length > 0) { if (Time(draft.EndTime) is not { } to) { return (null, "Enter a valid end time."); } endTime = to; }
        }
        RecurrenceRule? rule = null;
        if (draft.Frequency != "none")
        {
            // Only the "every N" schedules use the interval field.
            var interval = 1;
            if (draft.Frequency.StartsWith("custom-", StringComparison.Ordinal) && !int.TryParse(draft.Interval, NumberStyles.None, CultureInfo.InvariantCulture, out interval))
            {
                return (null, "Enter a valid repeat interval.");
            }

            DateOnly? until = null;
            if (draft.Until.Length > 0) { if (Day(draft.Until) is not { } last) { return (null, "Choose a repeat end date from 2000 to 2199."); } until = last; }
            rule = new(draft.Frequency, interval, start, startTime, zone.Id, until);
        }
        int? reminder = null;
        if (draft.Reminder != "none") { if (!ReminderTiming.TryOffset(draft.Reminder, out var offset)) { return (null, "Choose when to be reminded."); } reminder = offset; }
        if (!ReminderTiming.TryTime(draft.ReminderTime, out var reminderTime))
        {
            return (null, "Enter a valid reminder time.");
        }

        var problem = CalendarSchedule.Validate(start, startTime, end, endTime, rule, zone);
        return problem.Length > 0 ? (null, problem) : (new(draft.Title, draft.Location, draft.Notes, draft.Shared, start, startTime, end, endTime, zone.Id, rule, reminder, reminderTime), null);
    }

    /// <summary>The full date and time of one occurrence, as plain text.</summary>
    private static string When(EventOccurrence o)
    {
        const string date = "ddd, MMM d, yyyy";
        if (o.Start is not { } start)
        {
            return (o.LastDay == o.FirstDay ? Text(o.FirstDay, date) : $"{Text(o.FirstDay, o.FirstDay.Year == o.LastDay.Year ? "ddd, MMM d" : date)} to {Text(o.LastDay, date)}") + " · All day";
        }

        var from = $"{Text(o.FirstDay, date)} · {FullTime(start)}";
        if (o.End is not { } end)
        {
            return from;
        }

        return DateOnly.FromDateTime(end) == o.FirstDay || o.LastDay == o.FirstDay ? $"{from} to {FullTime(end)}" : $"{from} to {Text(DateOnly.FromDateTime(end), date)} · {FullTime(end)}";
    }

    /// <summary>The time of an occurrence as seen from one of its days.</summary>
    private static string DayTime(EventOccurrence o, DateOnly day)
    {
        if (o.Start is not { } start)
        {
            return "All day";
        }

        if (o.FirstDay == o.LastDay)
        {
            return o.End is { } sameDay ? $"{FullTime(start)} to {FullTime(sameDay)}" : FullTime(start);
        }

        return day == o.FirstDay ? $"From {FullTime(start)}" : day == o.LastDay ? $"Until {FullTime(o.End!.Value)}" : "All day";
    }

    private static DateOnly? Day(string? value) => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day >= Earliest && day <= Latest ? day : null;
    // Some browsers include seconds.
    private static TimeOnly? Time(string value) => TimeOnly.TryParseExact(value, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? new TimeOnly(time.Hour, time.Minute) : null;
    private static DateOnly Today(TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
    private static DateOnly FirstOfMonth(DateOnly day) => new(day.Year, day.Month, 1);
    private static string Iso(DateOnly day) => Text(day, "yyyy-MM-dd");
    private static string Clock(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
    private static string Text(DateOnly day, string format) => day.ToString(format, CultureInfo.InvariantCulture);
    private static string FullTime(DateTime time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);
    private static string ShortTime(DateTime time) => time.ToString(time.Minute == 0 ? "h tt" : "h:mm tt", CultureInfo.InvariantCulture);
    private static string Count(int events) => events == 0 ? "no events" : events == 1 ? "1 event" : $"{events} events";
    private static string Kind(CalendarEvent item) => item.IsShared ? "shared" : "personal";
    private static string Url(EventOccurrence o) => $"/calendar/{o.Event.Id}{(o.Event.Repeats ? $"?date={Iso(o.Date)}" : "")}";
    private static string Csrf(AuthSession session) => $"<input type='hidden' name='csrf' value='{session.Csrf}'>";
    private static string E(string value) => WebUtility.HtmlEncode(value);
}
