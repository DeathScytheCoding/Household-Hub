using Npgsql;
using NpgsqlTypes;

public sealed record ReminderSettings(bool Tasks, bool Calendar, bool Routines, TimeOnly? QuietStart, TimeOnly? QuietEnd);
public sealed record NotificationDevice(Guid Id, string Name, string Endpoint, string Status, DateTimeOffset? RetryAt, DateTimeOffset? LastSentAt, string? LastError, string? Topic);

/// <summary>One reminder for one member. <see cref="ItemAt"/> is empty for items that have a date but no time.</summary>
public sealed record Reminder(Guid Id, string Kind, Guid ItemId, Guid? ListId, string Title, DateOnly ItemDate, DateTimeOffset? ItemAt, DateTimeOffset RemindAt, bool Read)
{
    public string Url => Kind switch { "task" => $"/lists/{ListId}/tasks/{ItemId}", "event" => $"/calendar/{ItemId}?date={ItemDate:yyyy-MM-dd}", _ => $"/routines/{ItemId}" };
}

/// <summary>
/// Works out which reminders are due, records them, and sends them to members' devices.
/// Nothing is planned ahead: each pass compares the current items with the clock, so edits and completions need no cleanup.
/// Methods take the time as an argument so that tests can choose it.
/// </summary>
public sealed class ReminderStore(string? connectionString, TimeZoneInfo zone)
{
    /// <summary>How far back a pass looks after the app was stopped. It must stay shorter than <see cref="Kept"/>, or deleted reminders would return.</summary>
    public static readonly TimeSpan CatchUp = TimeSpan.FromDays(7);
    public static readonly TimeSpan Kept = TimeSpan.FromDays(30);
    /// <summary>A task or routine reminder later than this appears only in the app.</summary>
    public static readonly TimeSpan PushWindow = TimeSpan.FromHours(24);
    public static readonly TimeSpan SendLease = TimeSpan.FromMinutes(2);
    public const int MaxDevices = 10;

    // The member who is reminded about a task: the list's owner, or for shared lists the assignee, or else whoever added the task.
    private const string TaskRecipient = "CASE WHEN l.is_shared THEN COALESCE(t.assignee_id,t.created_by,l.owner_id) ELSE l.owner_id END";
    private const string Joins = """
        householdhub.reminders r JOIN householdhub.users u ON u.id=r.recipient_id AND u.removed_at IS NULL
        LEFT JOIN householdhub.tasks t ON t.id=r.task_id LEFT JOIN householdhub.task_lists l ON l.id=t.list_id LEFT JOIN householdhub.task_occurrences o ON o.id=r.occurrence_id
        LEFT JOIN householdhub.calendar_events e ON e.id=r.event_id LEFT JOIN householdhub.routines n ON n.id=r.routine_id
        """;
    // Applied whenever a reminder is read, so nothing is shown after the member loses access to the item.
    private const string Visible = "((t.id IS NOT NULL AND (l.is_shared OR l.owner_id=u.id)) OR (e.id IS NOT NULL AND (e.is_shared OR e.owner_id=u.id)) OR n.owner_id=u.id)";
    // Scheduled resets are applied when the member next opens the app, so check marks from before a passed reset do not count.
    private const string RoutineUnfinished = "EXISTS(SELECT 1 FROM householdhub.routine_items i WHERE i.routine_id=n.id AND (i.checked_at IS NULL OR n.next_reset_at<=@now))";
    // Whether the reminder still applies: the item is unfinished, still wants a reminder, and has not been rescheduled.
    private const string Current = $"""
        r.remind_at>=date_trunc('minute',COALESCE(t.reminders_from,e.reminders_from,n.reminders_from)) AND (
            (t.id IS NOT NULL AND u.remind_tasks AND t.notifications_enabled AND o.state='pending' AND r.recipient_id={TaskRecipient})
            OR (e.id IS NOT NULL AND u.remind_calendar AND e.reminder_offset_minutes IS NOT NULL AND (e.is_shared OR e.owner_id=u.id) AND r.stale_at>@now AND (e.until_date IS NULL OR r.item_date<=e.until_date)
                AND NOT EXISTS(SELECT 1 FROM householdhub.calendar_event_skips k WHERE k.event_id=e.id AND k.occurrence_date=r.item_date))
            OR (n.id IS NOT NULL AND u.remind_routines AND n.reminder_time IS NOT NULL AND n.owner_id=u.id AND r.stale_at>@now AND {RoutineUnfinished}))
        """;
    private const string Columns = "r.id,CASE WHEN t.id IS NOT NULL THEN 'task' WHEN e.id IS NOT NULL THEN 'event' ELSE 'routine' END,COALESCE(t.id,e.id,n.id),t.list_id,COALESCE(t.title,e.title,n.name),r.item_date,r.item_at,r.remind_at,r.read_at IS NOT NULL";

    /// <summary>A reminder time worked out from an item. It is stored only once the time has come.</summary>
    private sealed record Planned(Guid Recipient, Guid? Task, Guid? Occurrence, Guid? Event, Guid? Routine, Guid? List, string Title, DateOnly Date, DateTimeOffset? ItemAt, DateTimeOffset RemindAt, DateTimeOffset StaleAt);

    /// <summary>What a notification says and opens. It names no task, event, or person.</summary>
    private sealed record Message(string Title, string Body, string Url);

    /// <summary>Where a notification goes: to the ntfy topic when there is one, or else to the browser.</summary>
    private sealed record Destination(PushTarget Push, string? Topic);

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Database is not configured.");
        }

        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Callers build the SQL only from constants in this class. Every value is a parameter.")]
    private static NpgsqlCommand Command(NpgsqlConnection c, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, c);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static T? Optional<T>(NpgsqlDataReader r, int at) where T : struct => r.IsDBNull(at) ? null : r.GetFieldValue<T>(at);
    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    /// <summary>Every reminder time after <paramref name="after"/> and up to <paramref name="to"/>, for one member or for all.</summary>
    private async Task<List<Planned>> PlanAsync(NpgsqlConnection c, DateTimeOffset after, DateTimeOffset to, DateTimeOffset now, Guid? member, CancellationToken ct)
    {
        var plans = new List<Planned>();
        void Add(Planned plan, DateTimeOffset from)
        {
            // Settings changed at 9:00:30 still allow a 9:00 reminder, because members enter whole minutes.
            from = from.AddTicks(-(from.Ticks % TimeSpan.TicksPerMinute));
            if (plan.RemindAt > after && plan.RemindAt <= to && plan.RemindAt >= from)
            {
                plans.Add(plan);
            }
        }

        await using (var q = Command(c, $"""
            SELECT u.id,t.id,o.id,t.list_id,t.title,o.scheduled_local_date,o.scheduled_local_time,o.time_zone_id,o.due_at,t.reminder_offset_minutes,t.reminder_local_time,t.reminders_from,u.reminders_from
            FROM householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id JOIN householdhub.task_occurrences o ON o.task_id=t.id
            JOIN householdhub.users u ON u.id={TaskRecipient} AND u.removed_at IS NULL AND u.remind_tasks
            WHERE t.notifications_enabled AND o.state='pending' AND o.due_at BETWEEN @from AND @until AND (@all OR u.id=@member)
            """, ("from", after.AddDays(-2)), ("until", to.AddDays(9)), ("all", member is null), ("member", member ?? Guid.Empty)))
        await using (var r = await q.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var date = r.GetFieldValue<DateOnly>(5); var time = Optional<TimeOnly>(r, 6);
                var at = ReminderTiming.At(date, time, Optional<TimeOnly>(r, 10), r.GetInt32(9), TimeZoneInfo.FindSystemTimeZoneById(r.GetString(7)));
                Add(new(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), null, null, r.GetGuid(3), r.GetString(4), date, time is null ? null : r.GetFieldValue<DateTimeOffset>(8), at, at + PushWindow), Later(r.GetFieldValue<DateTimeOffset>(11), r.GetFieldValue<DateTimeOffset>(12)));
            }
        }

        await using (var q = Command(c, """
            SELECT u.id,e.id,e.title,e.start_date,e.start_time,e.end_date,e.end_time,e.time_zone_id,e.frequency,e.interval_count,e.until_date,e.reminder_offset_minutes,e.reminder_local_time,e.reminders_from,u.reminders_from,
                ARRAY(SELECT k.occurrence_date FROM householdhub.calendar_event_skips k WHERE k.event_id=e.id)
            FROM householdhub.calendar_events e JOIN householdhub.users u ON (e.is_shared OR e.owner_id=u.id) AND u.removed_at IS NULL AND u.remind_calendar
            WHERE e.reminder_offset_minutes IS NOT NULL AND e.start_date<=@until AND (CASE WHEN e.frequency='none' THEN e.end_date>=@from ELSE e.until_date IS NULL OR e.until_date+(e.end_date-e.start_date)>=@from END) AND (@all OR u.id=@member)
            """, ("from", LocalDate(after).AddDays(-2)), ("until", LocalDate(to).AddDays(9)), ("all", member is null), ("member", member ?? Guid.Empty)))
        await using (var r = await q.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var item = new CalendarEvent(r.GetGuid(1), null, r.GetString(2), "", "", false, r.GetFieldValue<DateOnly>(3), Optional<TimeOnly>(r, 4), r.GetFieldValue<DateOnly>(5), Optional<TimeOnly>(r, 6),
                    r.GetString(7), r.GetString(8), r.GetInt32(9), Optional<DateOnly>(r, 10), 0, default, null, r.GetFieldValue<DateOnly[]>(15));
                var eventZone = TimeZoneInfo.FindSystemTimeZoneById(item.TimeZoneId);
                foreach (var occurrence in CalendarSchedule.Between(item, LocalDate(after).AddDays(-1), LocalDate(to).AddDays(8), zone))
                {
                    var remindAt = ReminderTiming.At(occurrence.Date, item.StartTime, Optional<TimeOnly>(r, 12), r.GetInt32(11), eventZone);
                    DateTimeOffset? start = item.StartTime is { } from ? Recurrence.InstantAt(occurrence.Date, from, eventZone) : null;
                    var lastDate = occurrence.Date.AddDays(item.EndDate.DayNumber - item.StartDate.DayNumber);
                    // An event stops needing a reminder when it ends. Without an end time, allow an hour.
                    var ends = start is not { } begins ? Recurrence.InstantAt(lastDate.AddDays(1), TimeOnly.MinValue, eventZone)
                        : item.EndTime is { } end ? Later(Recurrence.InstantAt(lastDate, end, eventZone), begins.AddMinutes(1)) : begins.AddHours(1);
                    if (ends > now)
                    {
                        Add(new(r.GetGuid(0), null, null, item.Id, null, null, item.Title, occurrence.Date, start, remindAt, ends), Later(r.GetFieldValue<DateTimeOffset>(13), r.GetFieldValue<DateTimeOffset>(14)));
                    }
                }
            }
        }

        await using (var q = Command(c, $"""
            SELECT u.id,n.id,n.name,n.reminder_time,n.reminder_days,n.reset_frequency,n.reset_interval,n.reset_anchor,n.reset_time,n.reminders_from,u.reminders_from
            FROM householdhub.routines n JOIN householdhub.users u ON u.id=n.owner_id AND u.removed_at IS NULL AND u.remind_routines
            WHERE n.reminder_time IS NOT NULL AND {RoutineUnfinished} AND (@all OR u.id=@member)
            """, ("now", to), ("all", member is null), ("member", member ?? Guid.Empty)))
        await using (var r = await q.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                for (var date = LocalDate(Later(after, now - PushWindow)).AddDays(-1); date <= LocalDate(to); date = date.AddDays(1))
                {
                    if ((r.GetInt16(4) & (1 << (int)date.DayOfWeek)) == 0)
                    {
                        continue;
                    }

                    var remindAt = Recurrence.InstantAt(date, r.GetFieldValue<TimeOnly>(3), zone);
                    var stale = remindAt + PushWindow;
                    // The next reset starts the checklist over, so yesterday's reminder must not come back with it.
                    if (!r.IsDBNull(5))
                    {
                        var reset = Recurrence.NextAfter(new(r.GetString(5), r.GetInt32(6), r.GetFieldValue<DateOnly>(7), r.GetFieldValue<TimeOnly>(8), zone.Id, null), remindAt, zone).DueAt;
                        if (reset < stale)
                        {
                            stale = reset;
                        }
                    }
                    if (stale > now)
                    {
                        Add(new(r.GetGuid(0), null, null, null, r.GetGuid(1), null, r.GetString(2), date, null, remindAt, stale), Later(r.GetFieldValue<DateTimeOffset>(9), r.GetFieldValue<DateTimeOffset>(10)));
                    }
                }
            }
        }

        return plans;
    }

    private DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

    /// <summary>Records every reminder that has come due. Running it again, or twice at once, adds nothing new.</summary>
    public async Task<int> RecordDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        var plans = await PlanAsync(c, now - CatchUp, now, now, null, ct);
        if (plans.Count == 0)
        {
            return 0;
        }
        // The item can be deleted between the read and this insert, so only existing items are added.
        await using var q = Command(c, """
            INSERT INTO householdhub.reminders(recipient_id,task_id,occurrence_id,event_id,routine_id,item_date,item_at,remind_at,stale_at)
            SELECT p.recipient,p.task,p.occurrence,p.event,p.routine,p.date,p.item_at,p.remind_at,p.stale_at
            FROM unnest(@recipients,@tasks,@occurrences,@events,@routines,@dates,@itemTimes,@remindTimes,@staleTimes) AS p(recipient,task,occurrence,event,routine,date,item_at,remind_at,stale_at)
            WHERE EXISTS(SELECT 1 FROM householdhub.users u WHERE u.id=p.recipient)
              AND (p.occurrence IS NULL OR EXISTS(SELECT 1 FROM householdhub.task_occurrences o WHERE o.id=p.occurrence))
              AND (p.event IS NULL OR EXISTS(SELECT 1 FROM householdhub.calendar_events e WHERE e.id=p.event))
              AND (p.routine IS NULL OR EXISTS(SELECT 1 FROM householdhub.routines n WHERE n.id=p.routine))
            ON CONFLICT ON CONSTRAINT reminders_once DO NOTHING
            """);
        void AddArray<T>(string name, NpgsqlDbType type, Func<Planned, T> value) => q.Parameters.Add(new(name, NpgsqlDbType.Array | type) { Value = plans.Select(value).ToArray() });
        AddArray("recipients", NpgsqlDbType.Uuid, p => p.Recipient); AddArray("tasks", NpgsqlDbType.Uuid, p => p.Task); AddArray("occurrences", NpgsqlDbType.Uuid, p => p.Occurrence);
        AddArray("events", NpgsqlDbType.Uuid, p => p.Event); AddArray("routines", NpgsqlDbType.Uuid, p => p.Routine); AddArray("dates", NpgsqlDbType.Date, p => p.Date);
        AddArray("itemTimes", NpgsqlDbType.TimestampTz, p => p.ItemAt); AddArray("remindTimes", NpgsqlDbType.TimestampTz, p => p.RemindAt); AddArray("staleTimes", NpgsqlDbType.TimestampTz, p => p.StaleAt);
        return await q.ExecuteNonQueryAsync(ct);
    }

    private static async Task<IReadOnlyList<Reminder>> ReadAsync(NpgsqlCommand q, CancellationToken ct)
    {
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<Reminder>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(new(r.GetGuid(0), r.GetString(1), r.GetGuid(2), Optional<Guid>(r, 3), r.GetString(4), r.GetFieldValue<DateOnly>(5), Optional<DateTimeOffset>(r, 6), r.GetFieldValue<DateTimeOffset>(7), r.GetBoolean(8)));
        }

        return rows;
    }

    /// <summary>Reminders that still need attention. An item missed several times appears once.</summary>
    public async Task<IReadOnlyList<Reminder>> UnreadAsync(Guid member, DateTimeOffset now, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"SELECT * FROM (SELECT DISTINCT ON (COALESCE(t.id,e.id,n.id)) {Columns} FROM {Joins} WHERE r.recipient_id=@member AND r.read_at IS NULL AND {Visible} AND {Current} ORDER BY COALESCE(t.id,e.id,n.id),r.remind_at DESC) x ORDER BY x.remind_at DESC LIMIT 50", ("member", member), ("now", now));
        return await ReadAsync(q, ct);
    }

    /// <summary>The member's past reminders, newest first, including ones they dismissed or finished.</summary>
    public async Task<IReadOnlyList<Reminder>> RecentAsync(Guid member, int limit, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"SELECT {Columns} FROM {Joins} WHERE r.recipient_id=@member AND {Visible} ORDER BY r.remind_at DESC,r.id LIMIT @limit", ("member", member), ("limit", limit));
        return await ReadAsync(q, ct);
    }

    /// <summary>What will be sent between now and <paramref name="to"/> if nothing changes.</summary>
    public async Task<IReadOnlyList<Reminder>> UpcomingAsync(Guid member, DateTimeOffset now, DateTimeOffset to, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        return (await PlanAsync(c, now, to, now, member, ct)).OrderBy(p => p.RemindAt).ThenBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
            .Select(p => new Reminder(Guid.Empty, p.Task is not null ? "task" : p.Event is not null ? "event" : "routine", (p.Task ?? p.Event ?? p.Routine)!.Value, p.List, p.Title, p.Date, p.ItemAt, p.RemindAt, false)).ToList();
    }

    /// <summary>Marks a reminder and older ones for the same item as read, and returns it. Null when the member has no such reminder.</summary>
    public async Task<Reminder?> MarkReadAsync(Guid member, Guid id, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var find = Command(c, $"SELECT {Columns} FROM {Joins} WHERE r.id=@id AND r.recipient_id=@member AND {Visible}", ("id", id), ("member", member));
        if ((await ReadAsync(find, ct)).SingleOrDefault() is not { } reminder)
        {
            return null;
        }

        await using var q = Command(c, "UPDATE householdhub.reminders SET read_at=now() WHERE recipient_id=@member AND COALESCE(task_id,event_id,routine_id)=@item AND remind_at<=@at AND read_at IS NULL", ("member", member), ("item", reminder.ItemId), ("at", reminder.RemindAt));
        await q.ExecuteNonQueryAsync(ct);
        return reminder;
    }

    public async Task<ReminderSettings> SettingsAsync(Guid member, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, "SELECT remind_tasks,remind_calendar,remind_routines,quiet_hours_start,quiet_hours_end FROM householdhub.users WHERE id=@member", ("member", member));
        await using var r = await q.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetBoolean(0), r.GetBoolean(1), r.GetBoolean(2), Optional<TimeOnly>(r, 3), Optional<TimeOnly>(r, 4)) : new(true, true, true, null, null);
    }

    public async Task SaveSettingsAsync(Guid member, ReminderSettings s, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        // Turning a kind back on starts from now instead of sending what was missed while it was off,
        // and turning it off dismisses what is still waiting, so that cannot return either.
        await using var q = Command(c, """
            UPDATE householdhub.users SET remind_tasks=@tasks,remind_calendar=@calendar,remind_routines=@routines,quiet_hours_start=@start::time,quiet_hours_end=@end::time,
                reminders_from=CASE WHEN (@tasks AND NOT remind_tasks) OR (@calendar AND NOT remind_calendar) OR (@routines AND NOT remind_routines) THEN now() ELSE reminders_from END
            WHERE id=@member AND removed_at IS NULL;
            UPDATE householdhub.reminders SET read_at=now() WHERE recipient_id=@member AND read_at IS NULL
                AND ((task_id IS NOT NULL AND NOT @tasks) OR (event_id IS NOT NULL AND NOT @calendar) OR (routine_id IS NOT NULL AND NOT @routines))
            """, ("member", member), ("tasks", s.Tasks), ("calendar", s.Calendar), ("routines", s.Routines), ("start", s.QuietStart), ("end", s.QuietEnd));
        await q.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<NotificationDevice>> DevicesAsync(Guid member, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, "SELECT id,name,endpoint,status,retry_at,last_sent_at,last_error,topic FROM householdhub.notification_devices WHERE user_id=@member ORDER BY enabled_at DESC,id", ("member", member));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<NotificationDevice>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), Optional<DateTimeOffset>(r, 4), Optional<DateTimeOffset>(r, 5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7)));
        }

        return rows;
    }

    /// <summary>
    /// Turns notifications on for a browser. One browser belongs to one member, so a second member who signs in there and
    /// turns them on takes it over, and the first member's reminders stop appearing on it. Returns false at the device limit.
    /// </summary>
    public async Task<bool> SaveDeviceAsync(Guid member, string name, PushTarget target, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, """
            INSERT INTO householdhub.notification_devices AS d(user_id,name,endpoint,p256dh,auth_secret)
            SELECT @member,@name,@endpoint,@key,@auth WHERE (SELECT count(*) FROM householdhub.notification_devices x WHERE x.user_id=@member AND x.topic IS NULL AND x.endpoint<>@endpoint)<@max
            ON CONFLICT(endpoint) DO UPDATE SET user_id=EXCLUDED.user_id,name=EXCLUDED.name,p256dh=EXCLUDED.p256dh,auth_secret=EXCLUDED.auth_secret,
                enabled_at=CASE WHEN d.user_id=EXCLUDED.user_id AND d.status<>'expired' THEN d.enabled_at ELSE now() END,status='ready',failures=0,retry_at=NULL,last_error=NULL
            """, ("member", member), ("name", name), ("endpoint", target.Endpoint), ("key", target.PublicKey), ("auth", target.AuthSecret), ("max", MaxDevices));
        return await q.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>
    /// Turns ntfy on for a member, or changes their topic. It is kept like a device, so quiet hours, retries, and
    /// tests work the same way. Reminders from before it was turned on are not sent.
    /// </summary>
    /// <param name="member">The member.</param>
    /// <param name="topic">A topic that <see cref="NtfySender.IsTopic"/> accepts.</param>
    /// <param name="ct">Cancels the change.</param>
    /// <returns>A task that ends when the topic is saved.</returns>
    public async Task SaveTopicAsync(Guid member, string topic, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, """
            INSERT INTO householdhub.notification_devices(user_id,name,endpoint,p256dh,auth_secret,topic)
            VALUES(@member,'ntfy','ntfy:'||@member,'','',@topic)
            ON CONFLICT(endpoint) DO UPDATE SET topic=EXCLUDED.topic,status='ready',failures=0,retry_at=NULL,last_error=NULL
            """, ("member", member), ("topic", topic));
        await q.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Reads the household's ntfy server.</summary>
    /// <param name="ct">Cancels the read.</param>
    /// <returns>The server, or null when an administrator has not set one.</returns>
    public async Task<NtfyServer?> NtfyServerAsync(CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        return await NtfyServerAsync(c, ct);
    }

    private static async Task<NtfyServer?> NtfyServerAsync(NpgsqlConnection c, CancellationToken ct)
    {
        await using var q = Command(c, "SELECT key,value FROM householdhub.settings WHERE key IN ('ntfy_address','ntfy_token','ntfy_app_address')");
        await using var r = await q.ExecuteReaderAsync(ct);
        var values = new Dictionary<string, string>();
        while (await r.ReadAsync(ct))
        {
            values[r.GetString(0)] = r.GetString(1);
        }

        return values.TryGetValue("ntfy_address", out var address)
            ? new(address, values.GetValueOrDefault("ntfy_token"), values.GetValueOrDefault("ntfy_app_address", ""))
            : null;
    }

    /// <summary>
    /// Replaces the household's ntfy server. Members keep their topics, and failed sends are tried again at once.
    /// </summary>
    /// <param name="server">The new server, or null to turn ntfy off for everyone.</param>
    /// <param name="ct">Cancels the change.</param>
    /// <returns>A task that ends when the server is saved.</returns>
    public async Task SaveNtfyServerAsync(NtfyServer? server, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using var q = Command(c, """
            DELETE FROM householdhub.settings WHERE key IN ('ntfy_address','ntfy_token','ntfy_app_address');
            INSERT INTO householdhub.settings(key,value) SELECT v.key,v.value
                FROM (VALUES('ntfy_address',@address::text),('ntfy_token',@token::text),('ntfy_app_address',@app::text)) v(key,value) WHERE v.value IS NOT NULL;
            UPDATE householdhub.notification_devices SET status='ready',failures=0,retry_at=NULL,last_error=NULL WHERE topic IS NOT NULL
            """, ("address", server?.Address), ("token", server?.Token), ("app", server?.AppAddress));
        await q.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<bool> RemoveDeviceAsync(Guid member, Guid device, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, "DELETE FROM householdhub.notification_devices WHERE id=@device AND user_id=@member", ("device", device), ("member", member));
        return await q.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>
    /// Sends each device one notification for everything it has not been told about yet. A failed or unfinished send is
    /// tried again later with whatever still applies then, so nothing can stay stuck and finished items drop out.
    /// </summary>
    public async Task<int> SendDueAsync(WebPushSender sender, NtfySender ntfy, DateTimeOffset now, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        var server = await NtfyServerAsync(c, ct);
        if (sender.PublicKey is null && server is null)
        {
            return 0;
        }

        var devices = new List<Guid>();
        await using (var q = Command(c, $"SELECT d.id,u.quiet_hours_start,u.quiet_hours_end FROM householdhub.notification_devices d JOIN householdhub.users u ON u.id=d.user_id AND u.removed_at IS NULL WHERE {Ready} AND CASE WHEN d.topic IS NULL THEN @push ELSE @ntfy END ORDER BY d.last_attempt_at NULLS FIRST,d.id", ("now", now), ("push", sender.PublicKey is not null), ("ntfy", server is not null)))
        await using (var r = await q.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                if (!ReminderTiming.IsQuiet(now, Optional<TimeOnly>(r, 1), Optional<TimeOnly>(r, 2), zone))
                {
                    devices.Add(r.GetGuid(0));
                }
            }
        }

        var sent = 0;
        foreach (var device in devices)
        {
            if ((await WaitingAsync(c, device, now, ct)).Count == 0)
            {
                continue;
            }

            if (await ClaimAsync(c, device, now, ct) is not { } target)
            {
                continue;
            }
            // Another pass may have finished between the first look and the claim.
            var waiting = await WaitingAsync(c, device, now, ct);
            if (waiting.Count == 0) { await ReleaseAsync(c, device, ct); continue; }
            var first = waiting[0];
            // The text names no task, event, or person, because a lock screen can be read by anyone.
            var message = waiting.Count > 1
                ? new Message("Household Hub", $"You have {waiting.Count} reminders.", "/dashboard")
                : new Message(first.Kind switch { "task" => "Task reminder", "event" => "Calendar reminder", _ => "Routine reminder" }, "Open Household Hub to see it.", $"/notifications/{first.Id}/open");
            var result = await DeliverAsync(sender, ntfy, server, target, message, first.Id, waiting.Max(w => w.StaleAt) - now, ct);
            await FinishAsync(c, device, result, waiting.Select(w => w.Id).ToArray(), now, ct);
            if (result.Outcome == PushOutcome.Accepted)
            {
                sent++;
            }
        }
        return sent;
    }

    private static Task<PushResult> DeliverAsync(
        WebPushSender sender, NtfySender ntfy, NtfyServer? server, Destination target, Message message, Guid id, TimeSpan keepFor, CancellationToken ct) =>
        target.Topic is { } topic
            ? ntfy.SendAsync(server, topic, message.Title, message.Body, message.Url, id, ct)
            : sender.SendAsync(target.Push, new { title = message.Title, body = message.Body, tag = id.ToString("N"), url = message.Url }, id, keepFor, ct);

    /// <summary>Sends a test message to one of the member's devices or their ntfy topic. Null when there is no such device or it is busy.</summary>
    public async Task<PushResult?> SendTestAsync(WebPushSender sender, NtfySender ntfy, Guid member, Guid device, DateTimeOffset now, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using (var q = Command(c, "SELECT 1 FROM householdhub.notification_devices WHERE id=@device AND user_id=@member", ("device", device), ("member", member)))
        {
            if (await q.ExecuteScalarAsync(ct) is null)
            {
                return null;
            }
        }
        // Asking for a test also ends the wait after an earlier failure.
        await using (var q = Command(c, "UPDATE householdhub.notification_devices SET retry_at=NULL WHERE id=@device", ("device", device)))
        {
            await q.ExecuteNonQueryAsync(ct);
        }

        if (await ClaimAsync(c, device, now, ct) is not { } target)
        {
            return null;
        }

        var id = Guid.NewGuid();
        var message = new Message("Household Hub", target.Topic is null ? "Notifications work on this device." : "Notifications through ntfy work.", "/notifications");
        var result = await DeliverAsync(sender, ntfy, await NtfyServerAsync(c, ct), target, message, id, TimeSpan.FromMinutes(5), ct);
        await FinishAsync(c, device, result, [], now, ct);
        return result;
    }

    private const string Ready = "d.status<>'expired' AND (d.retry_at IS NULL OR d.retry_at<=@now) AND (d.sending_until IS NULL OR d.sending_until<=@now)";

    private static async Task<List<(Guid Id, string Kind, DateTimeOffset StaleAt)>> WaitingAsync(NpgsqlConnection c, Guid device, DateTimeOffset now, CancellationToken ct)
    {
        await using var q = Command(c, $"""
            SELECT r.id,CASE WHEN t.id IS NOT NULL THEN 'task' WHEN e.id IS NOT NULL THEN 'event' ELSE 'routine' END,r.stale_at FROM {Joins} JOIN householdhub.notification_devices d ON d.user_id=u.id
            WHERE d.id=@device AND r.read_at IS NULL AND r.stale_at>@now AND r.remind_at>=date_trunc('minute',d.enabled_at) AND NOT EXISTS(SELECT 1 FROM householdhub.reminder_pushes p WHERE p.reminder_id=r.id AND p.device_id=d.id) AND {Current}
            ORDER BY r.remind_at,r.id
            """, ("device", device), ("now", now));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<(Guid, string, DateTimeOffset)>();
        while (await r.ReadAsync(ct))
        {
            rows.Add((r.GetGuid(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2)));
        }

        return rows;
    }

    private static async Task<Destination?> ClaimAsync(NpgsqlConnection c, Guid device, DateTimeOffset now, CancellationToken ct)
    {
        await using var q = Command(c, $"UPDATE householdhub.notification_devices d SET sending_until=@until,last_attempt_at=@now WHERE d.id=@device AND {Ready} RETURNING d.endpoint,d.p256dh,d.auth_secret,d.topic", ("device", device), ("now", now), ("until", now + SendLease));
        await using var r = await q.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(new(r.GetString(0), r.GetString(1), r.GetString(2)), r.IsDBNull(3) ? null : r.GetString(3)) : null;
    }

    private static async Task ReleaseAsync(NpgsqlConnection c, Guid device, CancellationToken ct)
    {
        await using var q = Command(c, "UPDATE householdhub.notification_devices SET sending_until=NULL WHERE id=@device", ("device", device));
        await q.ExecuteNonQueryAsync(ct);
    }

    private static async Task FinishAsync(NpgsqlConnection c, Guid device, PushResult result, Guid[] reminders, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await c.BeginTransactionAsync(ct);
        if (result.Outcome == PushOutcome.Accepted)
        {
            // The device or a reminder can be deleted while the message is on its way.
            await using var record = Command(c, "INSERT INTO householdhub.reminder_pushes(reminder_id,device_id,pushed_at) SELECT r.id,d.id,@now FROM householdhub.reminders r,householdhub.notification_devices d WHERE r.id=ANY(@reminders) AND d.id=@device ON CONFLICT DO NOTHING", ("reminders", reminders), ("device", device), ("now", now));
            await record.ExecuteNonQueryAsync(ct);
        }
        // Waits 1, 2, 4, and so on up to 60 minutes after each failure in a row.
        await using var q = Command(c, """
            UPDATE householdhub.notification_devices SET sending_until=NULL,status=@status,last_error=@problem,last_sent_at=CASE WHEN @status='sent' THEN @now ELSE last_sent_at END,
                failures=CASE WHEN @status='retrying' THEN failures+1 ELSE 0 END,retry_at=CASE WHEN @status='retrying' THEN @now+LEAST(60,power(2,LEAST(failures,6)))*interval '1 minute' END
            WHERE id=@device
            """, ("device", device), ("status", result.Outcome switch { PushOutcome.Accepted => "sent", PushOutcome.Expired => "expired", _ => "retrying" }), ("now", now));
        q.Parameters.Add(new("problem", NpgsqlDbType.Text) { Value = (object?)result.Problem ?? DBNull.Value });
        await q.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteOldAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, "DELETE FROM householdhub.reminders WHERE remind_at<@before; DELETE FROM householdhub.notification_devices WHERE status='expired' AND last_attempt_at<@before", ("before", now - Kept));
        await q.ExecuteNonQueryAsync(ct);
    }
}

public sealed class ReminderService(AuthStore auth, ReminderStore store, WebPushSender sender, NtfySender ntfy, ILogger<ReminderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                if (!await auth.SchemaReadyAsync(stoppingToken))
                {
                    continue;
                }

                await store.RecordDueAsync(DateTimeOffset.UtcNow, stoppingToken);
                await store.SendDueAsync(sender, ntfy, DateTimeOffset.UtcNow, stoppingToken);
                await store.DeleteOldAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Reminder pass failed. The next pass will try again."); }
        } while (await NextAsync(timer, stoppingToken));
    }

    private static async Task<bool> NextAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
