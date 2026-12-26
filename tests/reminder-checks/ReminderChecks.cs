// Checks reminder scheduling and delivery against a real database with a chosen clock and a pretend push service.
// Run it through tests/Reminders.Integration.py, which starts a disposable database and upgrades it first.
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

var owner = Environment.GetEnvironmentVariable("REMINDER_CHECKS_OWNER_DB") ?? throw new InvalidOperationException("Run tests/Reminders.Integration.py instead.");
var runtime = Environment.GetEnvironmentVariable("REMINDER_CHECKS_APP_DB")!;
var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Indiana/Indianapolis");
await using var db = NpgsqlDataSource.Create(owner);
var auth = new AuthStore(runtime); var store = new ReminderStore(runtime, zone); var calendar = new CalendarStore(runtime); var routines = new RoutineStore(runtime, zone);
using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var service = new PushService();
var sender = new WebPushSender(PushKey.Create("mailto:owner@example.test", Convert.ToBase64String(signing.ExportPkcs8PrivateKey())), new HttpClient(service) { Timeout = TimeSpan.FromMilliseconds(300) });
var ntfyService = new NtfyService();
var ntfy = new NtfySender(new HttpClient(ntfyService) { Timeout = TimeSpan.FromMilliseconds(300) });
var ntfyServer = new NtfyServer("http://ntfy.example.test:8080", "tk_secret", "https://hub.example.test");
var ct = CancellationToken.None; var passed = 0; var name = "";
// June 2026 is UTC-4 in Indianapolis. This is Tuesday, 9:00 AM.
DateTimeOffset At(int day, int hour, int minute = 0) => new(2026, 6, day, hour, minute, 0, TimeSpan.FromHours(-4));

async Task<object?> Sql(string sql, params object[] values)
{
    await using var q = db.CreateCommand(sql);
    foreach (var value in values)
    {
        q.Parameters.Add(new() { Value = value });
    }

    return await q.ExecuteScalarAsync();
}
async Task<long> Count(string sql, params object[] values) => Convert.ToInt64(await Sql(sql, values));
void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) { throw new Exception($"{name}: expected {expected}, got {actual}"); } }
async Task<AuthSession> Member(string email)
{
    var id = (Guid)(await Sql("INSERT INTO householdhub.users(id,email,email_normalized,password_hash,role,reminders_from) VALUES(gen_random_uuid(),$1,upper($1),'x','standard','2026-01-01') RETURNING id", email))!;
    return new("", "", "", email, "standard", id, false);
}
async Task<Guid> List(AuthSession s, bool shared) => (Guid)(await Sql("INSERT INTO householdhub.task_lists(id,owner_id,name,is_shared) VALUES(gen_random_uuid(),$1,'List',$2) RETURNING id", s.UserId, shared))!;
async Task<Guid> Task_(AuthSession s, Guid list, DateTimeOffset due, bool timed = true, int offset = 0, Guid? assignee = null, TimeOnly? time = null)
{
    // A due time of midnight means the task has only a date.
    if (!timed)
    {
        due = new DateTimeOffset(due.Date, due.Offset);
    }

    var id = (await auth.CreateTaskAsync(s, list, "Secret title", "", due.ToUniversalTime(), 2, assignee, true, offset, time, ct))!.Value;
    await auth.SeedOneTimeOccurrenceAsync(s, list, id, due.ToUniversalTime(), zone, ct);
    await Sql("UPDATE householdhub.tasks SET reminders_from='2026-01-01' WHERE id=$1", id);
    return id;
}
Task<bool> Edit(AuthSession s, Guid list, Guid task, DateTimeOffset due, string title = "Secret title", int offset = 0, bool on = true, Guid? assignee = null) =>
    auth.UpdateTaskAsync(s, list, task, title, "", due.ToUniversalTime(), 2, on, offset, null, assignee, false, zone, ct);
CalendarEventDetails Event(bool shared, DateOnly start, TimeOnly? time, TimeOnly? end = null, RecurrenceRule? rule = null, int? offset = 0, string title = "Secret event") => new(title, "", "", shared, start, time, start, end, zone.Id, rule, offset, null);
async Task<Guid> SaveEvent(AuthSession s, CalendarEventDetails details)
{
    var id = (await calendar.CreateAsync(s, details, ct))!.Value;
    await Sql("UPDATE householdhub.calendar_events SET reminders_from='2026-01-01' WHERE id=$1", id);
    return id;
}
async Task<Guid> Device(AuthSession s, string address, DateTimeOffset enabled)
{
    var keys = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256); var secret = RandomNumberGenerator.GetBytes(16);
    var target = new PushTarget($"https://web.push.apple.com/{address}", WebPushSender.Base64Url(WebPushSender.RawPoint(keys.ExportParameters(false).Q)), WebPushSender.Base64Url(secret));
    service.Devices[target.Endpoint] = (keys, secret);
    Equal(true, await store.SaveDeviceAsync(s.UserId, "Phone", target, ct));
    return (Guid)(await Sql("UPDATE householdhub.notification_devices SET enabled_at=$2 WHERE endpoint=$1 RETURNING id", target.Endpoint, enabled.UtcDateTime))!;
}
async Task Pass(DateTimeOffset now) { await store.RecordDueAsync(now.ToUniversalTime(), ct); await store.SendDueAsync(sender, ntfy, now.ToUniversalTime(), ct); }
async Task<int> Unread(AuthSession s, DateTimeOffset now) => (await store.UnreadAsync(s.UserId, now.ToUniversalTime(), ct)).Count;
Task<long> Recorded(AuthSession s) => Count("SELECT count(*) FROM householdhub.reminders WHERE recipient_id=$1", s.UserId);
async Task Check(string title, Func<Task> body)
{
    name = title; service.Reset(); ntfyService.Reset(); await store.SaveNtfyServerAsync(null, ct);
    await Sql("TRUNCATE householdhub.users,householdhub.task_lists,householdhub.calendar_events CASCADE");
    await body();
    passed++; Console.WriteLine($"PASS: {title}");
}

if (args.Contains("--upgraded"))
{
    // The runner put an old overdue task in the database before migration 012 was applied.
    name = "upgrade";
    Equal(1L, await Count("SELECT count(*) FROM householdhub.tasks WHERE notifications_enabled"));
    Equal(true, await auth.SchemaReadyAsync(ct));
    Equal(0, await store.RecordDueAsync(DateTimeOffset.UtcNow, ct));
    var legacy = (Guid)(await Sql("SELECT id FROM householdhub.users"))!;
    // A daily task's next date is still reminded about, using the list's owner because old tasks do not record who added them.
    Equal(1, (await store.UpcomingAsync(legacy, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(2), ct)).Count);
    passed++; Console.WriteLine("PASS: an upgraded database releases no old reminders and keeps upcoming ones");
}

await Check("a task is reminded about once, at its time, however often a pass runs", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); var task = await Task_(a, list, At(2, 17), offset: 60); await Device(a, "a", At(1, 0));
    await Pass(At(2, 15, 59)); Equal(0, service.Sent.Count); Equal(0L, await Recorded(a));
    Equal(1, (await store.UpcomingAsync(a.UserId, At(2, 9).ToUniversalTime(), At(3, 9).ToUniversalTime(), ct)).Count);
    await Task.WhenAll(Pass(At(2, 16)), Pass(At(2, 16)), Pass(At(2, 16)));
    await Pass(At(2, 16, 1)); await Pass(At(2, 18));
    Equal(1, service.Sent.Count); Equal(1L, await Recorded(a)); Equal(1, await Unread(a, At(2, 18)));
    var reminder = (await store.UnreadAsync(a.UserId, At(2, 18).ToUniversalTime(), ct)).Single();
    Equal($"/lists/{list}/tasks/{task}", (await store.MarkReadAsync(a.UserId, reminder.Id, ct))!.Url);
    Equal(0, await Unread(a, At(2, 18)));
});

await Check("a task without a time is reminded about at the chosen time", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Task_(a, list, At(2, 0), timed: false); await Task_(a, list, At(3, 0), timed: false, offset: 1440, time: new(18, 30));
    await Pass(At(2, 8, 59)); Equal(0L, await Recorded(a));
    await Pass(At(2, 9)); Equal(1L, await Recorded(a));
    await Pass(At(2, 18, 30)); Equal(2L, await Recorded(a));
});

await Check("finishing, turning off, deleting, or moving a task stops its waiting reminder", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Device(a, "a", At(1, 0));
    var done = await Task_(a, list, At(2, 9)); var off = await Task_(a, list, At(2, 9)); var deleted = await Task_(a, list, At(2, 9)); var moved = await Task_(a, list, At(2, 9)); var kept = await Task_(a, list, At(2, 9));
    await store.RecordDueAsync(At(2, 9).ToUniversalTime(), ct); Equal(5, await Unread(a, At(2, 9)));
    await auth.SetTaskCompletedAsync(a, list, done, true, ct); await Edit(a, list, off, At(2, 9), on: false); await auth.DeleteTaskAsync(a, list, deleted, ct); await Edit(a, list, moved, At(4, 9));
    // Changing only the text keeps the reminder.
    await Edit(a, list, kept, At(2, 9), title: "Reworded");
    await store.SendDueAsync(sender, ntfy, At(2, 9, 1).ToUniversalTime(), ct);
    Equal(1, await Unread(a, At(2, 9, 1))); Equal(1, service.Sent.Count); Equal(true, service.Sent[0].Url.StartsWith("/notifications/", StringComparison.Ordinal));
    // The moved task is reminded about again at its new time.
    await Sql("UPDATE householdhub.tasks SET reminders_from=$2 WHERE id=$1", moved, At(2, 10).UtcDateTime);
    await Pass(At(4, 9)); Equal(2, service.Sent.Count); Equal(2, await Unread(a, At(4, 9)));
});

await Check("reopening a task does not repeat a reminder that was sent", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); var task = await Task_(a, list, At(2, 9)); await Device(a, "a", At(1, 0));
    await Pass(At(2, 9)); await auth.SetTaskCompletedAsync(a, list, task, true, ct); await auth.SetTaskCompletedAsync(a, list, task, false, ct);
    await Pass(At(2, 10)); Equal(1, service.Sent.Count); Equal(1L, await Recorded(a));
});

await Check("shared tasks remind the assignee, or whoever added them", async () =>
{
    var a = await Member("a@example.test"); var b = await Member("b@example.test"); var list = await List(a, true);
    await Task_(b, list, At(2, 9)); var assigned = await Task_(b, list, At(2, 9), assignee: a.UserId);
    await Pass(At(2, 9)); Equal(1, await Unread(a, At(2, 9))); Equal(1, await Unread(b, At(2, 9)));
    await Edit(a, list, assigned, At(2, 9), assignee: b.UserId);
    Equal(0, await Unread(a, At(2, 9)));
    // The new assignee is not sent a reminder whose time had already passed.
    await Pass(At(2, 9, 5)); Equal(1L, await Recorded(b));
});

await Check("each missed date of a repeating task is recorded, but shown and pushed as one", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Device(a, "a", At(1, 0));
    var task = (await auth.CreateTaskAsync(a, list, "Daily", "", null, 2, null, true, 0, null, ct))!.Value;
    for (var day = 1; day <= 4; day++)
    {
        await Sql("INSERT INTO householdhub.task_occurrences(id,task_id,sequence_no,scheduled_local_date,scheduled_local_time,time_zone_id,due_at) VALUES(gen_random_uuid(),$1,$2,$3,'09:00',$4,$5)", task, (long)day, new DateOnly(2026, 6, day), zone.Id, At(day, 9).UtcDateTime);
    }

    await Sql("UPDATE householdhub.tasks SET reminders_from='2026-01-01' WHERE id=$1", task);
    // The app was off until June 4. All four are recorded, but only the last day's are recent enough to push.
    await Pass(At(4, 9, 30)); Equal(4L, await Recorded(a)); Equal(1, await Unread(a, At(4, 9, 30))); Equal(1, service.Sent.Count); Equal("Task reminder", service.Sent[0].Title);
    await store.MarkReadAsync(a.UserId, (await store.UnreadAsync(a.UserId, At(4, 10).ToUniversalTime(), ct)).Single().Id, ct); Equal(0, await Unread(a, At(4, 10)));
});

await Check("quiet hours hold pushes and then send one notification", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Device(a, "a", At(1, 0));
    await store.SaveSettingsAsync(a.UserId, new(true, true, true, new(22, 0), new(7, 0)), ct);
    await Task_(a, list, At(2, 22)); await Task_(a, list, At(3, 1)); var done = await Task_(a, list, At(3, 2));
    await Pass(At(2, 22)); await Pass(At(3, 2)); await Pass(At(3, 6, 59)); Equal(0, service.Sent.Count); Equal(3, await Unread(a, At(3, 2)));
    await auth.SetTaskCompletedAsync(a, list, done, true, ct);
    await Pass(At(3, 7)); await Pass(At(3, 7, 1)); Equal(1, service.Sent.Count); Equal("You have 2 reminders.", service.Sent[0].Body); Equal("/dashboard", service.Sent[0].Url);
});

await Check("a push that times out is tried again and does not stay stuck", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Task_(a, list, At(2, 9)); var device = await Device(a, "a", At(1, 0));
    service.Mode = "hang"; await Pass(At(2, 9));
    Equal("retrying", (string)(await Sql("SELECT status FROM householdhub.notification_devices WHERE id=$1 AND sending_until IS NULL", device))!);
    service.Mode = ""; await Pass(At(2, 9)); Equal(0, service.Sent.Count);
    await Pass(At(2, 9, 1)); Equal(1, service.Sent.Count); await Pass(At(2, 9, 30)); Equal(1, service.Sent.Count);
    Equal(service.Tried[0], service.Tried[1]);
});

await Check("a send interrupted by a restart frees itself", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Task_(a, list, At(2, 9)); var device = await Device(a, "a", At(1, 0));
    await Sql("UPDATE householdhub.notification_devices SET sending_until=$2 WHERE id=$1", device, (At(2, 9) + ReminderStore.SendLease).UtcDateTime);
    await Pass(At(2, 9)); Equal(0, service.Sent.Count); await Pass(At(2, 9, 2)); Equal(1, service.Sent.Count);
});

await Check("repeated failures wait longer, and an unreachable service gives up after a day", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Task_(a, list, At(2, 9)); await Device(a, "a", At(1, 0)); service.Mode = "503";
    for (var now = At(2, 9); now < At(2, 13); now = now.AddMinutes(1))
    {
        await Pass(now);
    }
    // 0, 1, 3, 7, 15, 31, 63, 123, and 183 minutes after the reminder.
    Equal(9, service.Tried.Count);
    await Pass(At(3, 8)); var tried = service.Tried.Count; await Pass(At(3, 10)); Equal(tried, service.Tried.Count); Equal(1, await Unread(a, At(3, 10)));
});

await Check("a device that unsubscribed is no longer used, and turning it on again starts fresh", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Task_(a, list, At(2, 9)); await Task_(a, list, At(2, 10)); await Task_(a, list, At(2, 12)); await Device(a, "a", At(1, 0));
    service.Mode = "410"; await Pass(At(2, 9)); await Pass(At(2, 10)); Equal(1, service.Tried.Count);
    service.Mode = ""; await Device(a, "a", At(2, 11)); await Pass(At(2, 11)); Equal(0, service.Sent.Count); await Pass(At(2, 12)); Equal(1, service.Sent.Count);
});

await Check("every device gets its own push, and a new device gets no old ones", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Task_(a, list, At(2, 9)); await Device(a, "a", At(1, 0)); await Device(a, "b", At(1, 0));
    await Pass(At(2, 9)); Equal(2, service.Sent.Count); await Device(a, "c", At(2, 9, 30)); await Pass(At(2, 10)); Equal(2, service.Sent.Count);
});

await Check("a browser follows the member who turned it on last", async () =>
{
    var a = await Member("a@example.test"); var b = await Member("b@example.test"); await Task_(a, await List(a, false), At(2, 9)); await Device(a, "same", At(1, 0)); await Device(b, "same", At(1, 0));
    await Pass(At(2, 9)); Equal(0, service.Sent.Count); Equal(0, (await store.DevicesAsync(a.UserId, ct)).Count); Equal(1, await Unread(a, At(2, 9)));
    Equal(false, await store.RemoveDeviceAsync(a.UserId, (await store.DevicesAsync(b.UserId, ct)).Single().Id, ct));
});

await Check("removing an account stops its pushes at once", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await Task_(a, list, At(2, 9)); await Task_(a, list, At(2, 10)); await Device(a, "a", At(1, 0));
    await store.RecordDueAsync(At(2, 9).ToUniversalTime(), ct); Equal(true, await auth.RemoveAccountAsync(a.UserId, ct));
    await Pass(At(2, 9, 1)); await Pass(At(2, 10)); Equal(0, service.Tried.Count); Equal(1L, await Recorded(a));
    Equal(true, await auth.RestoreAccountAsync(a.UserId, ct)); await Pass(At(2, 11)); Equal(1L, await Recorded(a));
    await auth.RemoveAccountAsync(a.UserId, ct); await Sql("UPDATE householdhub.users SET purge_after=now()-interval '1 second'"); await auth.PurgeExpiredAccountsAsync(ct);
    Equal(0L, await Count("SELECT (SELECT count(*) FROM householdhub.reminders)+(SELECT count(*) FROM householdhub.notification_devices)"));
});

await Check("shared events remind everyone and personal events only their owner", async () =>
{
    var a = await Member("a@example.test"); var b = await Member("b@example.test"); await Member("c@example.test");
    var shared = await SaveEvent(a, Event(true, new(2026, 6, 2), new(17, 0), new(18, 0), offset: 60)); await SaveEvent(a, Event(false, new(2026, 6, 2), null)); await SaveEvent(a, Event(true, new(2026, 6, 2), new(9, 0), offset: null));
    await Pass(At(2, 16)); Equal(2, await Unread(a, At(2, 16))); Equal(1, await Unread(b, At(2, 16)));
    var reminder = (await store.UnreadAsync(b.UserId, At(2, 16).ToUniversalTime(), ct)).Single(); Equal($"/calendar/{shared}?date=2026-06-02", reminder.Url);
    Equal(null, await store.MarkReadAsync(a.UserId, reminder.Id, ct));
    // The reminder goes away when the event is over.
    Equal(0, await Unread(b, At(2, 18)));
    // Making the event personal hides it, and its past reminders, from everyone else.
    Equal(EventSaveResult.Saved, await calendar.UpdateAsync(a, shared, 1, Event(false, new(2026, 6, 2), new(17, 0), new(18, 0), offset: 60), ct));
    Equal(0, (await store.RecentAsync(b.UserId, 30, ct)).Count);
});

await Check("repeating events remind on each date except removed ones", async () =>
{
    var a = await Member("a@example.test"); var daily = new RecurrenceRule("daily", 1, new(2026, 6, 1), new(9, 0), zone.Id, new(2026, 6, 5));
    var id = await SaveEvent(a, Event(false, new(2026, 6, 1), new(9, 0), rule: daily, offset: 1440)); await calendar.SkipAsync(a, id, new(2026, 6, 4), ct);
    var dates = new List<string>();
    for (var day = 1; day <= 6; day++)
    {
        await Pass(At(day, 9)); dates.AddRange((await store.UnreadAsync(a.UserId, At(day, 9).ToUniversalTime(), ct)).Select(r => r.ItemDate.Day.ToString())); foreach (var r in await store.UnreadAsync(a.UserId, At(day, 9).ToUniversalTime(), ct))
        {
            await store.MarkReadAsync(a.UserId, r.Id, ct);
        }
    }
    Equal("2,3,5", string.Join(",", dates));
});

await Check("editing an event's text keeps its reminder, and moving it sets a new one", async () =>
{
    var a = await Member("a@example.test"); var id = await SaveEvent(a, Event(false, new(2026, 6, 2), new(17, 0), offset: 60)); await Pass(At(2, 16));
    await calendar.UpdateAsync(a, id, 1, Event(false, new(2026, 6, 2), new(17, 0), offset: 60, title: "Reworded"), ct); Equal(1, await Unread(a, At(2, 16)));
    await calendar.UpdateAsync(a, id, 2, Event(false, new(2026, 6, 3), new(17, 0), offset: 60), ct); Equal(0, await Unread(a, At(2, 16)));
    await Sql("UPDATE householdhub.calendar_events SET reminders_from=$1", At(2, 16, 5).UtcDateTime); await Pass(At(3, 16)); Equal(1, await Unread(a, At(3, 16)));
});

await Check("a routine reminds only on chosen days and only while unfinished", async () =>
{
    var a = await Member("a@example.test"); await Device(a, "a", At(1, 0));
    // Monday and Tuesday at 8 PM, with a reset at 4 AM every day.
    var id = (await routines.CreateAsync(a, "Evening", true, true, new("daily", 1, new(2026, 6, 1), new(4, 0), zone.Id, null), new(new(20, 0), 0b0000110), ["One", "Two"], ct))!.Value;
    await Sql("UPDATE householdhub.routines SET reminders_from='2026-01-01',next_reset_at=$1", At(2, 4).UtcDateTime);
    await Pass(At(1, 20)); Equal(1, service.Sent.Count); Equal("Routine reminder", service.Sent[0].Title); Equal(1, await Unread(a, At(1, 21)));
    await Sql("UPDATE householdhub.routine_items SET checked_at=$1", At(1, 22).UtcDateTime); Equal(0, await Unread(a, At(1, 22)));
    // The passed reset makes the old check marks irrelevant, and does not bring yesterday's reminder back.
    Equal(0, await Unread(a, At(2, 5))); await Pass(At(2, 20)); Equal(2, service.Sent.Count);
    await Pass(At(3, 20)); Equal(2, service.Sent.Count);
    await Sql("UPDATE householdhub.routine_items SET checked_at=$1", At(8, 10).UtcDateTime); await Sql("UPDATE householdhub.routines SET next_reset_at=$1", At(9, 4).UtcDateTime);
    await Pass(At(8, 20)); Equal(2, service.Sent.Count); Equal($"/routines/{id}", (await store.RecentAsync(a.UserId, 1, ct)).Single().Url);
});

await Check("turning a kind of reminder off and on again does not release the ones missed between", async () =>
{
    var a = await Member("a@example.test"); await Task_(a, await List(a, false), At(2, 9));
    await store.SaveSettingsAsync(a.UserId, new(false, true, true, null, null), ct); await Pass(At(2, 9)); Equal(0L, await Recorded(a));
    await store.SaveSettingsAsync(a.UserId, new(true, true, true, null, null), ct); await Pass(At(2, 10)); Equal(0L, await Recorded(a));
});

await Check("turning a kind of reminder off dismisses the ones still waiting and leaves other kinds alone", async () =>
{
    var a = await Member("a@example.test"); await Device(a, "a", At(1, 0)); await Task_(a, await List(a, false), At(2, 9)); await SaveEvent(a, Event(false, new(2026, 6, 2), new(9, 0), new(12, 0)));
    await store.RecordDueAsync(At(2, 9).ToUniversalTime(), ct); Equal(2, await Unread(a, At(2, 9)));
    await store.SaveSettingsAsync(a.UserId, new(false, true, true, null, null), ct); await store.SaveSettingsAsync(a.UserId, new(true, true, true, null, null), ct);
    await store.SendDueAsync(sender, ntfy, At(2, 9, 1).ToUniversalTime(), ct); Equal(1, service.Sent.Count); Equal("Calendar reminder", service.Sent[0].Title); Equal(1, await Unread(a, At(2, 9, 1)));
});

await Check("ending a repeating event earlier drops the waiting reminder for a removed date", async () =>
{
    var a = await Member("a@example.test"); RecurrenceRule Until(int day) => new("daily", 1, new(2026, 6, 1), new(9, 0), zone.Id, new(2026, 6, day));
    var id = await SaveEvent(a, Event(false, new(2026, 6, 1), new(9, 0), rule: Until(5), offset: 1440)); await store.RecordDueAsync(At(2, 9).ToUniversalTime(), ct); Equal(1, await Unread(a, At(2, 11)));
    // By 11 AM the June 2 event is over, so only the reminder for June 3 is left.
    await calendar.UpdateAsync(a, id, 1, Event(false, new(2026, 6, 1), new(9, 0), rule: Until(3), offset: 1440), ct); Equal(1, await Unread(a, At(2, 11)));
    await calendar.UpdateAsync(a, id, 2, Event(false, new(2026, 6, 1), new(9, 0), rule: Until(2), offset: 1440), ct); Equal(0, await Unread(a, At(2, 11)));
});

await Check("old reminders are deleted and do not return", async () =>
{
    var a = await Member("a@example.test"); await Task_(a, await List(a, false), At(2, 9)); await Pass(At(2, 9));
    await store.DeleteOldAsync(At(2, 9).AddDays(29).ToUniversalTime(), ct); Equal(1L, await Recorded(a));
    await store.DeleteOldAsync(At(2, 9).AddDays(31).ToUniversalTime(), ct); await Pass(At(2, 9).AddDays(31)); Equal(0L, await Recorded(a));
});

await Check("pushes hold no private details, and a test reports its result", async () =>
{
    var a = await Member("a@example.test"); var b = await Member("b@example.test"); await Task_(a, await List(a, false), At(2, 9)); await SaveEvent(a, Event(false, new(2026, 6, 2), new(9, 0))); var device = await Device(a, "a", At(1, 0));
    await Pass(At(2, 9)); Equal(1, service.Sent.Count); Equal(false, service.Sent[0].Raw.Contains("Secret", StringComparison.Ordinal));
    Equal(null, await store.SendTestAsync(sender, ntfy, b.UserId, device, At(2, 10).ToUniversalTime(), ct));
    Equal(PushOutcome.Accepted, (await store.SendTestAsync(sender, ntfy, a.UserId, device, At(2, 10).ToUniversalTime(), ct))!.Outcome);
    service.Mode = "503"; Equal(PushOutcome.Retry, (await store.SendTestAsync(sender, ntfy, a.UserId, device, At(2, 10).ToUniversalTime(), ct))!.Outcome);
});

async Task Topic(AuthSession s, string topic, DateTimeOffset enabled)
{
    await store.SaveTopicAsync(s.UserId, topic, ct);
    await Sql("UPDATE householdhub.notification_devices SET enabled_at=$2 WHERE user_id=$1 AND topic IS NOT NULL", s.UserId, enabled.UtcDateTime);
}

await Check("ntfy gets each reminder once, without private details, next to push", async () =>
{
    var a = await Member("a@example.test"); await store.SaveNtfyServerAsync(ntfyServer, ct); await Device(a, "a", At(1, 0)); await Topic(a, "topic_a", At(1, 0));
    await Task_(a, await List(a, false), At(2, 9));
    await Task.WhenAll(Pass(At(2, 9)), Pass(At(2, 9))); await Pass(At(2, 9, 1));
    Equal(1, service.Sent.Count); Equal(1, ntfyService.Sent.Count);
    var sent = ntfyService.Sent[0];
    Equal("http://ntfy.example.test:8080/", sent.Address); Equal("Bearer tk_secret", sent.Authorization); Equal("topic_a", sent.Text("topic")); Equal("Task reminder", sent.Text("title"));
    Equal(true, sent.Text("click").StartsWith("https://hub.example.test/notifications/", StringComparison.Ordinal)); Equal(false, sent.Raw.Contains("Secret", StringComparison.Ordinal));
});

await Check("ntfy works without a push key and follows quiet hours", async () =>
{
    var a = await Member("a@example.test"); var list = await List(a, false); await store.SaveNtfyServerAsync(ntfyServer, ct); await Device(a, "a", At(1, 0)); await Topic(a, "topic_a", At(1, 0));
    await store.SaveSettingsAsync(a.UserId, new(true, true, true, new(22, 0), new(7, 0)), ct); await Task_(a, list, At(2, 22)); await Task_(a, list, At(3, 1));
    var withoutKey = new WebPushSender(null, new HttpClient(service));
    foreach (var now in new[] { At(2, 22), At(3, 6, 59), At(3, 7), At(3, 7, 1) })
    {
        await store.RecordDueAsync(now.ToUniversalTime(), ct); await store.SendDueAsync(withoutKey, ntfy, now.ToUniversalTime(), ct);
        Equal(now < At(3, 7) ? 0 : 1, ntfyService.Sent.Count);
    }
    Equal("You have 2 reminders.", ntfyService.Sent[0].Text("message")); Equal(0, service.Tried.Count);
    // The browser without a key was left alone, not marked as failed.
    Equal(1L, await Count("SELECT count(*) FROM householdhub.notification_devices WHERE topic IS NULL AND status='ready'"));
});

await Check("a failed ntfy message is tried again with the same id, and a changed server at once", async () =>
{
    var a = await Member("a@example.test"); await store.SaveNtfyServerAsync(ntfyServer, ct); await Topic(a, "topic_a", At(1, 0)); await Task_(a, await List(a, false), At(2, 9));
    ntfyService.Status = HttpStatusCode.Forbidden; await Pass(At(2, 9)); await Pass(At(2, 9)); Equal(1, ntfyService.Sent.Count);
    Equal(true, (await store.DevicesAsync(a.UserId, ct)).Single().LastError!.Contains("refused access", StringComparison.Ordinal));
    await Pass(At(2, 9, 1)); Equal(2, ntfyService.Sent.Count);
    ntfyService.Status = HttpStatusCode.OK; await store.SaveNtfyServerAsync(ntfyServer with { Token = null }, ct); await Pass(At(2, 9, 1)); await Pass(At(2, 9, 5));
    Equal(3, ntfyService.Sent.Count); Equal(null, ntfyService.Sent[2].Authorization); Equal(1, ntfyService.Sent.Select(m => m.Text("sequence_id")).Distinct().Count());
});

await Check("ntfy sends nothing old, keeps to one topic, and stops without a server", async () =>
{
    var a = await Member("a@example.test"); var b = await Member("b@example.test"); var list = await List(a, false); await store.SaveNtfyServerAsync(ntfyServer, ct);
    await Task_(a, list, At(2, 9)); await Task_(a, list, At(2, 10)); await Task_(a, list, At(2, 11)); await Pass(At(2, 9));
    // Two members may share a topic, such as one on a family tablet.
    await Topic(a, "old", At(2, 9, 30)); await Topic(a, "family", At(2, 9, 30)); await Topic(b, "family", At(2, 9, 30));
    await Pass(At(2, 9, 31)); Equal(0, ntfyService.Sent.Count); await Pass(At(2, 10)); Equal("family", ntfyService.Sent.Single().Text("topic"));
    var device = (await store.DevicesAsync(a.UserId, ct)).Single().Id;
    Equal(null, await store.SendTestAsync(sender, ntfy, b.UserId, device, At(2, 10).ToUniversalTime(), ct));
    Equal(PushOutcome.Accepted, (await store.SendTestAsync(sender, ntfy, a.UserId, device, At(2, 10).ToUniversalTime(), ct))!.Outcome); Equal(2, ntfyService.Sent.Count);
    await store.SaveNtfyServerAsync(null, ct); Equal(null, await store.NtfyServerAsync(ct)); await Pass(At(2, 11)); Equal(2, ntfyService.Sent.Count); Equal(3, await Unread(a, At(2, 11)));
});

Console.WriteLine($"PASS: {passed} reminder checks.");

internal sealed record SentPush(string Title, string Body, string Url, string Raw);

/// <summary>Answers like a push service, and opens each message with the device's own keys as a browser would.</summary>
internal sealed class PushService : HttpMessageHandler
{
    private readonly Lock _gate = new();
    public string Mode { get; set; } = "";
    public List<SentPush> Sent { get; } = [];
    /// <summary>The topic of every attempt. Retries of one reminder must share it.</summary>
    public List<string> Tried { get; } = [];
    public Dictionary<string, (ECDiffieHellman Key, byte[] Secret)> Devices { get; } = [];
    public void Reset() { Mode = ""; Sent.Clear(); Tried.Clear(); Devices.Clear(); }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (_gate)
        {
            Tried.Add(request.Headers.GetValues("Topic").Single());
        }

        if (Mode == "hang")
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }

        if (Mode.Length > 0)
        {
            return new((HttpStatusCode)int.Parse(Mode));
        }

        var (key, secret) = Devices[request.RequestUri!.AbsoluteUri];
        var raw = Open(await request.Content!.ReadAsByteArrayAsync(ct), key, secret);
        using var message = JsonDocument.Parse(raw);
        string Text(string name) => message.RootElement.GetProperty(name).GetString()!;
        lock (_gate)
        {
            Sent.Add(new(Text("title"), Text("body"), Text("url"), raw));
        }

        return new(HttpStatusCode.Created);
    }

    private static string Open(byte[] body, ECDiffieHellman key, byte[] secret)
    {
        var salt = body[..16]; var server = body[21..86]; var cipher = body[86..^16];
        using var sender = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = server[1..33], Y = server[33..] } });
        var shared = HKDF.DeriveKey(HashAlgorithmName.SHA256, key.DeriveRawSecretAgreement(sender.PublicKey), 32, secret, [.. "WebPush: info\0"u8, .. WebPushSender.RawPoint(key.ExportParameters(false).Q), .. server]);
        using var aes = new AesGcm(HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray()), 16);
        var plain = new byte[cipher.Length];
        aes.Decrypt(HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 12, salt, "Content-Encoding: nonce\0"u8.ToArray()), cipher, body[^16..], plain);
        return Encoding.UTF8.GetString(plain[..^1]);
    }
}

internal sealed record SentNtfy(string Address, string? Authorization, string Raw)
{
    public string Text(string name) { using var json = JsonDocument.Parse(Raw); return json.RootElement.GetProperty(name).GetString()!; }
}

/// <summary>Answers like an ntfy server and keeps every request, including the ones it refuses.</summary>
internal sealed class NtfyService : HttpMessageHandler
{
    private readonly Lock _gate = new();
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public List<SentNtfy> Sent { get; } = [];
    public void Reset() { Status = HttpStatusCode.OK; Sent.Clear(); }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var raw = await request.Content!.ReadAsStringAsync(ct);
        lock (_gate)
        {
            Sent.Add(new(request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(), raw));
        }

        return new(Status);
    }
}
