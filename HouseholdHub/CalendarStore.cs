using Npgsql;

public sealed record CalendarEventDetails(string Title, string Location, string Notes, bool IsShared, DateOnly StartDate, TimeOnly? StartTime, DateOnly EndDate, TimeOnly? EndTime, string TimeZoneId, RecurrenceRule? Rule, int? ReminderOffset, TimeOnly? ReminderTime);
public sealed record EventTask(Guid Id, Guid ListId, string Title, string ListName, bool IsShared);
public enum EventSaveResult { Saved, NotFound, Conflict }

public sealed class CalendarStore(string? connectionString)
{
    // Every query that returns or changes an event applies this rule: shared events, plus the member's own personal events.
    private const string VisibleEvent = "(e.is_shared OR (e.owner_id=@user AND EXISTS(SELECT 1 FROM householdhub.users owner WHERE owner.id=e.owner_id AND owner.removed_at IS NULL)))";
    private const string VisibleTaskList = "(l.is_shared OR (l.owner_id=@user AND EXISTS(SELECT 1 FROM householdhub.users owner WHERE owner.id=l.owner_id AND owner.removed_at IS NULL)))";
    private const string SelectEvent = """
        SELECT e.id,e.owner_id,e.title,e.location,e.notes,e.is_shared,e.start_date,e.start_time,e.end_date,e.end_time,e.time_zone_id,e.frequency,e.interval_count,e.until_date,e.version,e.updated_at,
            CASE WHEN u.removed_at IS NULL THEN u.email END,ARRAY(SELECT k.occurrence_date FROM householdhub.calendar_event_skips k WHERE k.event_id=e.id ORDER BY k.occurrence_date),e.reminder_offset_minutes,e.reminder_local_time
        FROM householdhub.calendar_events e LEFT JOIN householdhub.users u ON u.id=e.updated_by
        """;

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
    private static NpgsqlCommand Command(NpgsqlConnection c, string sql, NpgsqlTransaction? tx, params (string Name, object? Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, c, tx);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    /// <summary>Events that may have an occurrence between these days. <see cref="CalendarSchedule"/> works out the exact dates.</summary>
    public Task<IReadOnlyList<CalendarEvent>> EventsAsync(AuthSession s, DateOnly from, DateOnly to, CancellationToken ct) =>
        // The extra day on each side covers events entered in another time zone.
        ReadAsync(s, "WHERE e.start_date<=@to AND (CASE WHEN e.frequency='none' THEN e.end_date>=@from ELSE e.until_date IS NULL OR e.until_date+(e.end_date-e.start_date)>=@from END)", ct, ("from", from.AddDays(-1)), ("to", to.AddDays(1)));

    public Task<IReadOnlyList<CalendarEvent>> EventsForTaskAsync(AuthSession s, Guid task, CancellationToken ct) =>
        ReadAsync(s, "WHERE EXISTS(SELECT 1 FROM householdhub.calendar_event_tasks k WHERE k.event_id=e.id AND k.task_id=@task)", ct, ("task", task));

    public async Task<CalendarEvent?> EventAsync(AuthSession s, Guid id, CancellationToken ct) =>
        (await ReadAsync(s, "WHERE e.id=@id", ct, ("id", id))).SingleOrDefault();

    private async Task<IReadOnlyList<CalendarEvent>> ReadAsync(AuthSession s, string where, CancellationToken ct, params (string Name, object? Value)[] parameters)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"{SelectEvent} {where} AND {VisibleEvent} ORDER BY lower(e.title),e.id", null, [("user", s.UserId), .. parameters]);
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<CalendarEvent>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(new(r.GetGuid(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetFieldValue<DateOnly>(6), r.IsDBNull(7) ? null : r.GetFieldValue<TimeOnly>(7),
                r.GetFieldValue<DateOnly>(8), r.IsDBNull(9) ? null : r.GetFieldValue<TimeOnly>(9), r.GetString(10), r.GetString(11), r.GetInt32(12), r.IsDBNull(13) ? null : r.GetFieldValue<DateOnly>(13),
                r.GetInt32(14), r.GetFieldValue<DateTimeOffset>(15), r.IsDBNull(16) ? null : r.GetString(16), r.GetFieldValue<DateOnly[]>(17), r.IsDBNull(18) ? null : r.GetInt32(18), r.IsDBNull(19) ? null : r.GetFieldValue<TimeOnly>(19)));
        }

        return rows;
    }

    private static (string, object?)[] Values(AuthSession s, Guid id, CalendarEventDetails d) =>
    [
        ("id", id), ("user", s.UserId), ("title", d.Title), ("location", d.Location), ("notes", d.Notes), ("shared", d.IsShared), ("start", d.StartDate), ("startTime", d.StartTime), ("end", d.EndDate), ("endTime", d.EndTime),
        ("zone", d.TimeZoneId), ("frequency", d.Rule?.Frequency ?? "none"), ("interval", d.Rule?.Interval ?? 1), ("until", d.Rule?.UntilDate), ("reminder", d.ReminderOffset), ("reminderTime", d.ReminderTime)
    ];

    public async Task<Guid?> CreateAsync(AuthSession s, CalendarEventDetails details, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, """
            INSERT INTO householdhub.calendar_events(id,owner_id,title,location,notes,is_shared,start_date,start_time,end_date,end_time,time_zone_id,frequency,interval_count,until_date,updated_by,reminder_offset_minutes,reminder_local_time)
            SELECT @id,@user,@title,@location,@notes,@shared,@start,@startTime::time,@end,@endTime::time,@zone,@frequency,@interval,@until::date,@user,@reminder::integer,@reminderTime::time
            WHERE EXISTS(SELECT 1 FROM householdhub.users WHERE id=@user AND removed_at IS NULL) RETURNING id
            """, null, Values(s, Guid.NewGuid(), details));
        return await q.ExecuteScalarAsync(ct) as Guid?;
    }

    /// <summary>Saves an edit made against <paramref name="version"/>. Only the owner's choice of visibility is applied.</summary>
    public async Task<EventSaveResult> UpdateAsync(AuthSession s, Guid id, int version, CalendarEventDetails details, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using (var tx = await c.BeginTransactionAsync(ct))
        {
            // Removed dates belong to the old schedule, so a new start date or repeat pattern starts without them.
            await using var skips = Command(c, $"DELETE FROM householdhub.calendar_event_skips k USING householdhub.calendar_events e WHERE e.id=k.event_id AND e.id=@id AND e.version=@version AND {VisibleEvent} AND (e.start_date,e.frequency,e.interval_count) IS DISTINCT FROM (@start,@frequency,@interval)", tx, [.. Values(s, id, details), ("version", version)]);
            await skips.ExecuteNonQueryAsync(ct);
            await using var q = Command(c, $"""
                UPDATE householdhub.calendar_events e SET title=@title,location=@location,notes=@notes,is_shared=CASE WHEN e.owner_id=@user THEN @shared ELSE e.is_shared END,start_date=@start,start_time=@startTime::time,end_date=@end,end_time=@endTime::time,
                    time_zone_id=@zone,frequency=@frequency,interval_count=@interval,until_date=@until::date,reminder_offset_minutes=@reminder::integer,reminder_local_time=@reminderTime::time,
                    reminders_from=CASE WHEN (e.start_date,e.start_time,e.end_date,e.end_time,e.frequency,e.interval_count,e.reminder_offset_minutes,e.reminder_local_time) IS DISTINCT FROM (@start,@startTime::time,@end,@endTime::time,@frequency,@interval,@reminder::integer,@reminderTime::time)
                        OR (e.owner_id=@user AND e.is_shared<>@shared) THEN now() ELSE e.reminders_from END,
                    version=e.version+1,updated_by=@user,updated_at=now()
                WHERE e.id=@id AND e.version=@version AND {VisibleEvent}
                """, tx, [.. Values(s, id, details), ("version", version)]);
            if (await q.ExecuteNonQueryAsync(ct) == 1) { await tx.CommitAsync(ct); return EventSaveResult.Saved; }
        }
        return await EventAsync(s, id, ct) is null ? EventSaveResult.NotFound : EventSaveResult.Conflict;
    }

    public Task<bool> DeleteAsync(AuthSession s, Guid id, CancellationToken ct) =>
        ChangeAsync($"DELETE FROM householdhub.calendar_events e WHERE e.id=@id AND {VisibleEvent}", ct, ("id", id), ("user", s.UserId));

    /// <summary>Removes one date from a repeating event. The caller checks that the schedule includes the date.</summary>
    public Task<bool> SkipAsync(AuthSession s, Guid id, DateOnly date, CancellationToken ct) =>
        ChangeAsync($"INSERT INTO householdhub.calendar_event_skips(event_id,occurrence_date) SELECT e.id,@date FROM householdhub.calendar_events e WHERE e.id=@id AND e.frequency<>'none' AND {VisibleEvent} ON CONFLICT DO NOTHING", ct, ("id", id), ("date", date), ("user", s.UserId));

    public Task<bool> UnskipAsync(AuthSession s, Guid id, DateOnly date, CancellationToken ct) =>
        ChangeAsync($"DELETE FROM householdhub.calendar_event_skips k USING householdhub.calendar_events e WHERE e.id=k.event_id AND e.id=@id AND k.occurrence_date=@date AND {VisibleEvent}", ct, ("id", id), ("date", date), ("user", s.UserId));

    public Task<IReadOnlyList<EventTask>> TasksForEventAsync(AuthSession s, Guid id, CancellationToken ct) =>
        TasksAsync(s, "EXISTS(SELECT 1 FROM householdhub.calendar_event_tasks k WHERE k.task_id=t.id AND k.event_id=@id)", id, ct);

    /// <summary>Unfinished tasks the member can open that are not linked yet, for the link picker.</summary>
    public Task<IReadOnlyList<EventTask>> PickerTasksAsync(AuthSession s, Guid id, CancellationToken ct) =>
        TasksAsync(s, "t.completed_at IS NULL AND NOT EXISTS(SELECT 1 FROM householdhub.calendar_event_tasks k WHERE k.task_id=t.id AND k.event_id=@id)", id, ct);

    private async Task<IReadOnlyList<EventTask>> TasksAsync(AuthSession s, string where, Guid id, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"SELECT t.id,t.list_id,t.title,l.name,l.is_shared FROM householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id WHERE {where} AND {VisibleTaskList} ORDER BY lower(l.name),lower(t.title),t.id", null, ("id", id), ("user", s.UserId));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<EventTask>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetBoolean(4)));
        }

        return rows;
    }

    public Task<bool> LinkTaskAsync(AuthSession s, Guid id, Guid task, CancellationToken ct) =>
        ChangeAsync($"INSERT INTO householdhub.calendar_event_tasks(event_id,task_id) SELECT e.id,t.id FROM householdhub.calendar_events e,householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id WHERE e.id=@id AND t.id=@task AND {VisibleEvent} AND {VisibleTaskList} ON CONFLICT(event_id,task_id) DO UPDATE SET created_at=calendar_event_tasks.created_at", ct, ("id", id), ("task", task), ("user", s.UserId));

    public Task<bool> UnlinkTaskAsync(AuthSession s, Guid id, Guid task, CancellationToken ct) =>
        ChangeAsync($"DELETE FROM householdhub.calendar_event_tasks k USING householdhub.calendar_events e,householdhub.tasks t,householdhub.task_lists l WHERE k.event_id=@id AND k.task_id=@task AND e.id=k.event_id AND t.id=k.task_id AND l.id=t.list_id AND {VisibleEvent} AND {VisibleTaskList}", ct, ("id", id), ("task", task), ("user", s.UserId));

    private async Task<bool> ChangeAsync(string sql, CancellationToken ct, params (string Name, object? Value)[] parameters)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, sql, null, parameters);
        return await q.ExecuteNonQueryAsync(ct) == 1;
    }
}
