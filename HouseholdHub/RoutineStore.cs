using Npgsql;
using NpgsqlTypes;

public sealed record RoutineItem(Guid Id, string Title, DateTimeOffset? CheckedAt);
public sealed record Routine(Guid Id, string Name, bool OnDashboard, bool KeepHistory, RecurrenceRule? Reset, DateTimeOffset? NextResetAt, IReadOnlyList<RoutineItem> Items, RoutineReminder? Reminder = null)
{
    public int Done => Items.Count(item => item.CheckedAt is not null);
}
/// <summary>A time and the weekdays it applies to. Bit 0 of <paramref name="Days"/> is Sunday.</summary>
public sealed record RoutineReminder(TimeOnly Time, int Days);
public sealed record RoutineRunItem(string Title, DateTimeOffset? CheckedAt);
public sealed record RoutineRun(long Id, DateTimeOffset ResetAt, bool Scheduled, IReadOnlyList<RoutineRunItem> Items);

/// <summary>
/// Personal checklists. Every operation first applies the member's scheduled resets that have come due, so nothing has
/// to run in the background and a restart cannot miss one.
/// </summary>
public sealed class RoutineStore(string? connectionString, TimeZoneInfo zone)
{
    public const int MaxItems = 100, HistoryPageSize = 30;
    // Routines are never shared, so this is the only access rule.
    private const string Mine = "(r.owner_id=@user AND EXISTS(SELECT 1 FROM householdhub.users owner WHERE owner.id=r.owner_id AND owner.removed_at IS NULL))";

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
    private static NpgsqlCommand Command(NpgsqlConnection c, string sql, NpgsqlTransaction? tx, params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, c, tx);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    public async Task<IReadOnlyList<Routine>> ListAsync(AuthSession s, CancellationToken ct) => await ReadAsync(s, null, ct);
    public async Task<Routine?> FindAsync(AuthSession s, Guid id, CancellationToken ct) => (await ReadAsync(s, id, ct)).SingleOrDefault();

    private async Task<List<Routine>> ReadAsync(AuthSession s, Guid? id, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await ApplyDueResetsAsync(c, s, ct);
        await using var q = Command(c, $"""
            SELECT r.id,r.name,r.on_dashboard,r.keep_history,r.reset_frequency,r.reset_interval,r.reset_anchor,r.reset_time,r.next_reset_at,i.id,i.title,i.checked_at,r.reminder_time,r.reminder_days
            FROM householdhub.routines r LEFT JOIN householdhub.routine_items i ON i.routine_id=r.id
            WHERE {Mine} AND (@all OR r.id=@id) ORDER BY lower(r.name),r.id,i.position,i.id
            """, null, ("user", s.UserId), ("all", id is null), ("id", id ?? Guid.Empty));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<Routine>(); var items = new List<RoutineItem>();
        while (await r.ReadAsync(ct))
        {
            if (rows.Count == 0 || rows[^1].Id != r.GetGuid(0))
            {
                rows.Add(new(r.GetGuid(0), r.GetString(1), r.GetBoolean(2), r.GetBoolean(3), ReadRule(r, 4), r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8), items = [], r.IsDBNull(12) ? null : new(r.GetFieldValue<TimeOnly>(12), r.GetInt16(13))));
            }

            if (!r.IsDBNull(9))
            {
                items.Add(new(r.GetGuid(9), r.GetString(10), r.IsDBNull(11) ? null : r.GetFieldValue<DateTimeOffset>(11)));
            }
        }
        return rows;
    }

    private RecurrenceRule? ReadRule(NpgsqlDataReader r, int at) => r.IsDBNull(at) ? null :
        new(r.GetString(at), r.GetInt32(at + 1), r.GetFieldValue<DateOnly>(at + 2), r.GetFieldValue<TimeOnly>(at + 3), zone.Id, null);

    public async Task<Guid?> CreateAsync(AuthSession s, string name, bool onDashboard, bool keepHistory, RecurrenceRule? reset, RoutineReminder? reminder, IReadOnlyList<string> items, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using var q = Command(c, "INSERT INTO householdhub.routines(id,owner_id,name,on_dashboard,keep_history,reset_frequency,reset_interval,reset_anchor,reset_time,next_reset_at,reminder_time,reminder_days) SELECT @id,@user,@name,@dashboard,@history,@frequency,@interval,@anchor,@time,@next,@reminderTime,@reminderDays WHERE EXISTS(SELECT 1 FROM householdhub.users WHERE id=@user AND removed_at IS NULL) RETURNING id", tx,
            ("id", Guid.NewGuid()), ("user", s.UserId), ("name", name), ("dashboard", onDashboard), ("history", keepHistory));
        AddSchedule(q, reset, reminder);
        if (await q.ExecuteScalarAsync(ct) is not Guid id)
        {
            return null;
        }

        await SaveItemsAsync(c, tx, id, items, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    /// <summary>Saves the settings and the whole item list. Items whose text is unchanged keep their check marks.</summary>
    public Task<bool> UpdateAsync(AuthSession s, Guid id, string name, bool onDashboard, bool keepHistory, RecurrenceRule? reset, RoutineReminder? reminder, IReadOnlyList<string> items, CancellationToken ct) =>
        ChangeAsync(s, id, async (c, tx) =>
        {
            await using var q = Command(c, "UPDATE householdhub.routines SET name=@name,on_dashboard=@dashboard,keep_history=@history,reset_frequency=@frequency,reset_interval=@interval,reset_anchor=@anchor,reset_time=@time,next_reset_at=@next,reminder_time=@reminderTime,reminder_days=@reminderDays,reminders_from=CASE WHEN (reminder_time,reminder_days) IS DISTINCT FROM (@reminderTime,@reminderDays) THEN now() ELSE reminders_from END,updated_at=now() WHERE id=@id", tx,
                ("id", id), ("name", name), ("dashboard", onDashboard), ("history", keepHistory));
            AddSchedule(q, reset, reminder);
            await q.ExecuteNonQueryAsync(ct);
            await SaveItemsAsync(c, tx, id, items, ct);
            return true;
        }, ct);

    private void AddSchedule(NpgsqlCommand q, RecurrenceRule? reset, RoutineReminder? reminder)
    {
        void Add(string name, NpgsqlDbType type, object? value) => q.Parameters.Add(new(name, type) { Value = value ?? DBNull.Value });
        Add("frequency", NpgsqlDbType.Text, reset?.Frequency); Add("interval", NpgsqlDbType.Integer, reset?.Interval ?? 1);
        Add("anchor", NpgsqlDbType.Date, reset?.AnchorDate); Add("time", NpgsqlDbType.Time, reset?.AnchorTime);
        Add("next", NpgsqlDbType.TimestampTz, reset is null ? null : Recurrence.NextAfter(reset, DateTimeOffset.UtcNow, zone).DueAt);
        Add("reminderTime", NpgsqlDbType.Time, reminder?.Time); Add("reminderDays", NpgsqlDbType.Smallint, (short)(reminder?.Days ?? 127));
    }

    private static async Task SaveItemsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid routine, IReadOnlyList<string> titles, CancellationToken ct)
    {
        var existing = new List<(Guid Id, string Title)>();
        await using (var q = Command(c, "SELECT id,title FROM householdhub.routine_items WHERE routine_id=@id ORDER BY position,id", tx, ("id", routine)))
        await using (var r = await q.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                existing.Add((r.GetGuid(0), r.GetString(1)));
            }
        }
        // Two items may share a title, so each saved row is matched only once.
        var byTitle = existing.GroupBy(item => item.Title, StringComparer.Ordinal).ToDictionary(group => group.Key, group => new Queue<Guid>(group.Select(item => item.Id)), StringComparer.Ordinal);
        var ids = titles.Select(title => byTitle.TryGetValue(title, out var saved) && saved.TryDequeue(out var id) ? id : Guid.NewGuid()).ToArray();
        await using (var delete = Command(c, "DELETE FROM householdhub.routine_items WHERE routine_id=@id AND id<>ALL(@ids)", tx, ("id", routine), ("ids", ids)))
        {
            await delete.ExecuteNonQueryAsync(ct);
        }

        await using var save = Command(c, "INSERT INTO householdhub.routine_items(id,routine_id,position,title) SELECT item.id,@id,item.position,item.title FROM unnest(@ids,@titles) WITH ORDINALITY AS item(id,title,position) ON CONFLICT(id) DO UPDATE SET position=EXCLUDED.position", tx,
            ("id", routine), ("ids", ids), ("titles", titles.ToArray()));
        await save.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Adds an item at the end. Returns null when the routine is missing and false when it is full.</summary>
    public async Task<bool?> AddItemAsync(AuthSession s, Guid id, string title, CancellationToken ct)
    {
        var added = false;
        var found = await ChangeAsync(s, id, async (c, tx) =>
        {
            await using var q = Command(c, "INSERT INTO householdhub.routine_items(id,routine_id,position,title) SELECT @item,@id,COALESCE(max(position),0)+1,@title FROM householdhub.routine_items WHERE routine_id=@id HAVING count(*)<@max", tx,
                ("item", Guid.NewGuid()), ("id", id), ("title", title), ("max", MaxItems));
            return added = await q.ExecuteNonQueryAsync(ct) == 1;
        }, ct, whenUnchanged: true);
        return found ? added : null;
    }

    /// <summary>Sets one item to the state the member asked for, so a repeated or stale tap cannot flip it back.</summary>
    public Task<bool> SetCheckedAsync(AuthSession s, Guid id, Guid item, bool done, CancellationToken ct) =>
        ChangeAsync(s, id, async (c, tx) =>
        {
            await using var q = Command(c, "UPDATE householdhub.routine_items SET checked_at=CASE WHEN @done THEN COALESCE(checked_at,@now) END WHERE id=@item AND routine_id=@id", tx,
                ("id", id), ("item", item), ("done", done), ("now", DateTimeOffset.UtcNow));
            return await q.ExecuteNonQueryAsync(ct) == 1;
        }, ct);

    public Task<bool> ResetAsync(AuthSession s, Guid id, CancellationToken ct) =>
        ChangeAsync(s, id, async (c, tx) => { await ClearAsync(c, tx, id, DateTimeOffset.UtcNow, false, ct); return true; }, ct);

    public Task<bool> DeleteAsync(AuthSession s, Guid id, CancellationToken ct) =>
        ChangeAsync(s, id, async (c, tx) =>
        {
            await using var q = Command(c, "DELETE FROM householdhub.routines WHERE id=@id", tx, ("id", id));
            return await q.ExecuteNonQueryAsync(ct) == 1;
        }, ct);

    /// <summary>Runs a change while holding the member's routine, so it cannot interleave with a reset.</summary>
    private async Task<bool> ChangeAsync(AuthSession s, Guid id, Func<NpgsqlConnection, NpgsqlTransaction, Task<bool>> change, CancellationToken ct, bool whenUnchanged = false)
    {
        await using var c = await OpenAsync(ct);
        await ApplyDueResetsAsync(c, s, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var gate = Command(c, $"SELECT 1 FROM householdhub.routines r WHERE r.id=@id AND {Mine} FOR UPDATE OF r", tx, ("id", id), ("user", s.UserId)))
        {
            if (await gate.ExecuteScalarAsync(ct) is null)
            {
                return false;
            }
        }

        if (!await change(c, tx))
        {
            return whenUnchanged;
        }

        await tx.CommitAsync(ct);
        return true;
    }

    private async Task ApplyDueResetsAsync(NpgsqlConnection c, AuthSession s, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow; var due = new List<(Guid Id, RecurrenceRule Rule, DateTimeOffset At)>();
        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var q = Command(c, $"SELECT r.id,r.next_reset_at,r.reset_frequency,r.reset_interval,r.reset_anchor,r.reset_time FROM householdhub.routines r WHERE r.next_reset_at<=@now AND {Mine} ORDER BY r.id FOR UPDATE OF r", tx, ("user", s.UserId), ("now", now)))
        await using (var r = await q.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                due.Add((r.GetGuid(0), ReadRule(r, 2)!, r.GetFieldValue<DateTimeOffset>(1)));
            }
        }

        foreach (var (id, rule, at) in due)
        {
            // Nothing can have been checked since the first missed reset, so later missed ones have nothing to record.
            await ClearAsync(c, tx, id, at, true, ct);
            await using var save = Command(c, "UPDATE householdhub.routines SET next_reset_at=@next WHERE id=@id", tx, ("id", id), ("next", Recurrence.NextAfter(rule, now, zone).DueAt));
            await save.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    private static async Task ClearAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, DateTimeOffset at, bool scheduled, CancellationToken ct)
    {
        // A checklist nobody touched is not worth a history entry.
        await using var record = Command(c, """
            WITH run AS (
                INSERT INTO householdhub.routine_runs(routine_id,reset_at,scheduled)
                SELECT r.id,@at,@scheduled FROM householdhub.routines r WHERE r.id=@id AND r.keep_history
                  AND EXISTS(SELECT 1 FROM householdhub.routine_items i WHERE i.routine_id=r.id AND i.checked_at IS NOT NULL)
                RETURNING id)
            INSERT INTO householdhub.routine_run_items(run_id,position,title,checked_at)
            SELECT run.id,row_number() OVER (ORDER BY i.position,i.id),i.title,i.checked_at FROM run JOIN householdhub.routine_items i ON i.routine_id=@id
            """, tx, ("id", id), ("at", at), ("scheduled", scheduled));
        await record.ExecuteNonQueryAsync(ct);
        await using var clear = Command(c, "UPDATE householdhub.routine_items SET checked_at=NULL WHERE routine_id=@id AND checked_at IS NOT NULL", tx, ("id", id));
        await clear.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Past resets, newest first. Returns one more than a page when older ones exist.</summary>
    public async Task<IReadOnlyList<RoutineRun>> HistoryAsync(AuthSession s, Guid id, long? before, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"""
            SELECT run.id,run.reset_at,run.scheduled,i.title,i.checked_at
            FROM (SELECT h.* FROM householdhub.routine_runs h JOIN householdhub.routines r ON r.id=h.routine_id WHERE r.id=@id AND h.id<@before AND {Mine} ORDER BY h.id DESC LIMIT @limit) run
            JOIN householdhub.routine_run_items i ON i.run_id=run.id ORDER BY run.id DESC,i.position
            """, null, ("id", id), ("user", s.UserId), ("before", before ?? long.MaxValue), ("limit", HistoryPageSize + 1));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<RoutineRun>(); var items = new List<RoutineRunItem>();
        while (await r.ReadAsync(ct))
        {
            if (rows.Count == 0 || rows[^1].Id != r.GetInt64(0))
            {
                rows.Add(new(r.GetInt64(0), r.GetFieldValue<DateTimeOffset>(1), r.GetBoolean(2), items = []));
            }

            items.Add(new(r.GetString(3), r.IsDBNull(4) ? null : r.GetFieldValue<DateTimeOffset>(4)));
        }
        return rows;
    }
}
