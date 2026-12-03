using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Npgsql;

public sealed record PushDelivery(Guid Id,Guid DeviceId,int Count,string Endpoint,string PublicKey,string AuthSecret,Guid? TaskId,Guid? ListId,int Attempt);

public static class ReminderTiming
{
    public static DateTimeOffset Schedule(DateOnly localDate,TimeOnly? occurrenceTime,TimeOnly? dateOnlyReminderTime,int offsetMinutes,TimeZoneInfo zone)
    {
        var local=localDate.ToDateTime(occurrenceTime??dateOnlyReminderTime??new TimeOnly(9,0)).AddMinutes(-offsetMinutes);
        return ResolveLocalReminder(local,zone);
    }

    public static DateTimeOffset ResolveLocalReminder(DateTime local,TimeZoneInfo zone)
    {
        local=DateTime.SpecifyKind(local,DateTimeKind.Unspecified);
        while(zone.IsInvalidTime(local))local=local.AddMinutes(1);
        var offset=zone.IsAmbiguousTime(local)?zone.GetAmbiguousTimeOffsets(local).Max():zone.GetUtcOffset(local);
        return new DateTimeOffset(local,offset).ToUniversalTime();
    }

    public static DateTimeOffset DeferForQuietHours(DateTimeOffset scheduled,TimeOnly? start,TimeOnly? end,TimeZoneInfo zone)
    {
        if(start is null||end is null||start==end)return scheduled;
        var local=TimeZoneInfo.ConvertTime(scheduled,zone);
        var time=TimeOnly.FromDateTime(local.DateTime);
        var quiet=start<end ? time>=start&&time<end : time>=start||time<end;
        if(!quiet)return scheduled;
        var endDate=start<end ? DateOnly.FromDateTime(local.DateTime)
            : time>=start ? DateOnly.FromDateTime(local.DateTime).AddDays(1)
            : DateOnly.FromDateTime(local.DateTime);
        var candidate=endDate.ToDateTime(end.Value);
        while(zone.IsInvalidTime(candidate))candidate=candidate.AddMinutes(1);
        if(zone.IsAmbiguousTime(candidate))
        {
            var earlierOffset=zone.GetAmbiguousTimeOffsets(candidate).Max();
            return new DateTimeOffset(candidate,earlierOffset).ToUniversalTime();
        }
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(candidate,zone),TimeSpan.Zero);
    }
}

public sealed record AppUser(Guid Id, string Email, string NormalizedEmail, string Role, string PasswordHash = "");
public sealed record AuthSession(string Token, string TokenHash, string Csrf, string Email, string Role, Guid UserId);
public sealed record TaskList(Guid Id, Guid? OwnerId, string Name, string Description, bool IsShared);
public sealed record TaskOccurrence(Guid Id, long Sequence, DateOnly ScheduledDate, TimeOnly? ScheduledTime, string TimeZoneId, DateTimeOffset DueAt, string State, string? CompletedBy, DateTimeOffset? CompletedAt, DateTimeOffset? ReopenedAt);
public sealed record TaskOccurrenceEventSummary(string EventType,DateTimeOffset OccurredAt,string? Actor);
public sealed record TaskOccurrenceSummary(Guid Id,long Sequence,DateOnly ScheduledDate,TimeOnly? ScheduledTime,string TimeZoneId,DateTimeOffset DueAt,string State,string? CompletedBy,DateTimeOffset? CompletedAt,DateTimeOffset? ReopenedAt)
{ public IReadOnlyList<TaskOccurrenceEventSummary> Events { get; init; }=[]; }
public sealed record TaskCompletionSummary(DateTimeOffset CompletedAt,DateTimeOffset? ReopenedAt,string CompletedBy);
public sealed class TaskItem(Guid id,Guid listId,string listName,string title,string description,DateTimeOffset? dueAt,int priority,Guid? assigneeId,string? assigneeEmail,bool notificationsEnabled,DateTimeOffset? completedAt,RecurrenceRule? recurrence,IReadOnlyList<TaskOccurrenceSummary> occurrences,int reminderOffsetMinutes=0,TimeOnly? reminderLocalTime=null)
{public Guid Id {get;}=id;public Guid ListId {get;}=listId;public string ListName {get;}=listName;public string Title {get;}=title;public string Description {get;}=description;public DateTimeOffset? DueAt {get;}=dueAt;public int Priority {get;}=priority;public Guid? AssigneeId {get;}=assigneeId;public string? AssigneeEmail {get;}=assigneeEmail;public bool NotificationsEnabled {get;}=notificationsEnabled;public DateTimeOffset? CompletedAt {get;}=completedAt;public RecurrenceRule? Recurrence {get;set;}=recurrence;public IReadOnlyList<TaskOccurrenceSummary> Occurrences {get;set;}=occurrences;public IReadOnlyList<TaskCompletionSummary> Completions {get;set;}=[];public int ReminderOffsetMinutes {get;}=reminderOffsetMinutes;public TimeOnly? ReminderLocalTime {get;}=reminderLocalTime;}

public sealed class AuthStore(string? connectionString)
{
    public const string CookieName = "householdhub_session";
    public const string SetupCsrf = "first-run-form-token-v1";
    private readonly string? _connectionString = connectionString;
    public static AppUser DummyUser { get; } = new(Guid.Empty, "dummy@example.invalid", "DUMMY@EXAMPLE.INVALID", "standard");
    private static PasswordHasher<AppUser> CreatePasswordHasher() => new(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions { IterationCount = 600_000 }));
    public static string DummyHash { get; } = CreatePasswordHasher().HashPassword(DummyUser, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_connectionString)) throw new InvalidOperationException("Database is not configured.");
        var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    public async Task CheckAsync(CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT 1", c);
        await cmd.ExecuteScalarAsync(ct);
    }

    public async Task<bool> SchemaReadyAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_connectionString)) return false;
        try
        {
            await using var c = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("SELECT to_regclass('householdhub.users') IS NOT NULL AND to_regclass('householdhub.sessions') IS NOT NULL AND to_regclass('householdhub.task_lists') IS NOT NULL AND to_regclass('householdhub.task_occurrences') IS NOT NULL AND to_regclass('householdhub.task_occurrence_events') IS NOT NULL AND to_regclass('householdhub.task_reminders') IS NOT NULL AND to_regclass('householdhub.push_devices') IS NOT NULL AND to_regclass('householdhub.push_deliveries') IS NOT NULL AND to_regclass('householdhub.push_delivery_items') IS NOT NULL AND EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema='householdhub' AND table_name='task_recurrences' AND column_name='sequence_offset') AND EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema='householdhub' AND table_name='tasks' AND column_name='created_by') AND EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema='householdhub' AND table_name='tasks' AND column_name='reminder_offset_minutes') AND EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema='householdhub' AND table_name='users' AND column_name='notification_time_zone')", c);
            return (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
        }
        catch (NpgsqlException) { return false; }
    }

    public async Task<bool> HasAdministratorAsync(CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM householdhub.users WHERE role='administrator')", c);
        return (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
    }

    public async Task<bool> CreateFirstAdministratorAsync(AppUser user, string hash, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(728104235)", c, tx)) await lockCmd.ExecuteNonQueryAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM householdhub.users WHERE role='administrator')", c, tx))
            if ((bool)(await exists.ExecuteScalarAsync(ct) ?? false)) return false;
        await using var cmd = new NpgsqlCommand("INSERT INTO householdhub.users(id,email,email_normalized,password_hash,role) VALUES (@id,@email,@normalized,@hash,'administrator')", c, tx);
        cmd.Parameters.AddWithValue("id", user.Id); cmd.Parameters.AddWithValue("email", user.Email); cmd.Parameters.AddWithValue("normalized", user.NormalizedEmail); cmd.Parameters.AddWithValue("hash", hash);
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<AppUser?> FindUserAsync(string normalizedEmail, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT id,email,email_normalized,password_hash,role FROM householdhub.users WHERE email_normalized=@email AND removed_at IS NULL", c);
        cmd.Parameters.AddWithValue("email", normalizedEmail);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new AppUser(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(4), r.GetString(3)) : null;
    }

    public async Task<AuthSession> CreateSessionAsync(Guid userId, CancellationToken ct)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
        var csrf = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        await using var c = await OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("WITH created AS (INSERT INTO householdhub.sessions(token_hash,user_id,csrf_token,expires_at) SELECT @token,@id,@csrf,now()+interval '12 hours' FROM householdhub.users WHERE id=@id AND removed_at IS NULL RETURNING user_id) SELECT u.email,u.role FROM created s JOIN householdhub.users u ON u.id=s.user_id", c);
        cmd.Parameters.AddWithValue("token", tokenHash); cmd.Parameters.AddWithValue("id", userId); cmd.Parameters.AddWithValue("csrf", csrf);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new InvalidOperationException("Unable to create a session for the account.");
        return new AuthSession(token, tokenHash, csrf, r.GetString(0), r.GetString(1), userId);
    }

    public async Task<AuthSession?> FindSessionAsync(string? token, CancellationToken ct)
    {
        if (token is null || token.Length != 64 || !token.All(Uri.IsHexDigit)) return null;
        var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
        await using var c = await OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("UPDATE householdhub.sessions s SET last_seen_at=now() FROM householdhub.users u WHERE s.token_hash=@token AND s.user_id=u.id AND u.removed_at IS NULL AND s.expires_at>now() AND s.last_seen_at>now()-interval '30 minutes' RETURNING s.csrf_token,u.email,u.role,u.id", c);
        cmd.Parameters.AddWithValue("token", tokenHash);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new AuthSession(token, tokenHash, r.GetString(0), r.GetString(1), r.GetString(2), r.GetGuid(3)) : null;
    }

    public async Task RevokeSessionAsync(string tokenHash, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("DELETE FROM householdhub.sessions WHERE token_hash=@token", c);
        cmd.Parameters.AddWithValue("token", tokenHash); await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpdatePasswordAndRevokeSessionsAsync(Guid userId, string passwordHash, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var update = new NpgsqlCommand("UPDATE householdhub.users SET password_hash=@hash,password_changed_at=now() WHERE id=@id", c, tx))
        {
            update.Parameters.AddWithValue("hash", passwordHash); update.Parameters.AddWithValue("id", userId);
            if (await update.ExecuteNonQueryAsync(ct) != 1) throw new InvalidOperationException("Account no longer exists.");
        }
        await using (var revoke = new NpgsqlCommand("DELETE FROM householdhub.sessions WHERE user_id=@id", c, tx))
        {
            revoke.Parameters.AddWithValue("id", userId); await revoke.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<(Guid Id,string Email,string Role,DateTimeOffset? Removed,DateTimeOffset? Purge)>> AccountsAsync(CancellationToken ct)
    {
        await using var c=await OpenAsync(ct); await using var cmd=new NpgsqlCommand("SELECT id,email,role,removed_at,purge_after FROM householdhub.users ORDER BY removed_at NULLS FIRST,email",c);
        await using var r=await cmd.ExecuteReaderAsync(ct); var rows=new List<(Guid,string,string,DateTimeOffset?,DateTimeOffset?)>();
        while(await r.ReadAsync(ct)) rows.Add((r.GetGuid(0),r.GetString(1),r.GetString(2),r.IsDBNull(3)?null:r.GetFieldValue<DateTimeOffset>(3),r.IsDBNull(4)?null:r.GetFieldValue<DateTimeOffset>(4)));
        return rows;
    }
    public async Task<int> RecoveryDaysAsync(CancellationToken ct)
    { await using var c=await OpenAsync(ct); await using var q=new NpgsqlCommand("SELECT value::int FROM householdhub.settings WHERE key='account_recovery_days'",c); return Convert.ToInt32(await q.ExecuteScalarAsync(ct)??30); }
    public async Task SetRecoveryDaysAsync(int days,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("UPDATE householdhub.settings SET value=@v WHERE key='account_recovery_days'",c);q.Parameters.AddWithValue("v",days);await q.ExecuteNonQueryAsync(ct); }
    public async Task PurgeExpiredAccountsAsync(CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct); await using(var d=new NpgsqlCommand("DELETE FROM householdhub.task_lists l USING householdhub.users u WHERE l.owner_id=u.id AND NOT l.is_shared AND u.removed_at IS NOT NULL AND u.purge_after<=now()",c,tx)) await d.ExecuteNonQueryAsync(ct); await using(var q=new NpgsqlCommand("DELETE FROM householdhub.users WHERE removed_at IS NOT NULL AND purge_after<=now()",c,tx)) await q.ExecuteNonQueryAsync(ct); await tx.CommitAsync(ct); }

    public async Task<bool> SetRecurrenceAsync(AuthSession s, Guid list, Guid task, RecurrenceRule rule, CancellationToken ct, bool resetAnchor=false)
    {
        await using var c=await OpenAsync(ct); await using var tx=await c.BeginTransactionAsync(ct);
        await using(var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@task))",c,tx)){gate.Parameters.AddWithValue("task",task.ToString());await gate.ExecuteNonQueryAsync(ct);}
        await using(var auth=new NpgsqlCommand($"SELECT 1 FROM householdhub.tasks t WHERE t.id=@task AND t.list_id=@list AND {VisibleList} FOR UPDATE",c,tx)){auth.Parameters.AddWithValue("task",task);auth.Parameters.AddWithValue("list",list);auth.Parameters.AddWithValue("user",s.UserId);if(await auth.ExecuteScalarAsync(ct) is null)return false;}
        var offset=0L;
        await using(var current=new NpgsqlCommand("SELECT GREATEST(COALESCE((SELECT max(schedule_version) FROM householdhub.task_occurrences WHERE task_id=@task),0),COALESCE((SELECT schedule_version FROM householdhub.task_recurrences WHERE task_id=@task),0))+1",c,tx)){current.Parameters.AddWithValue("task",task);var version=Convert.ToInt32(await current.ExecuteScalarAsync(ct));
        await using(var archive=new NpgsqlCommand("SELECT COALESCE(sequence_offset,0)+COALESCE(next_sequence,0) FROM householdhub.task_recurrences WHERE task_id=@task FOR UPDATE",c,tx)){archive.Parameters.AddWithValue("task",task);var v=await archive.ExecuteScalarAsync(ct);offset=resetAnchor||v is null?0:Convert.ToInt64(v);}
        await using(var archive=new NpgsqlCommand("UPDATE householdhub.task_recurrences SET enabled=false,updated_at=now() WHERE task_id=@task",c,tx)){archive.Parameters.AddWithValue("task",task);await archive.ExecuteNonQueryAsync(ct);}
        await using(var archive=new NpgsqlCommand("DELETE FROM householdhub.task_occurrences WHERE task_id=@task AND state='pending' AND due_at>now()",c,tx)){archive.Parameters.AddWithValue("task",task);await archive.ExecuteNonQueryAsync(ct);}
        {
            var effectiveDate=Recurrence.At(rule,offset,TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId)).Date;
            await using var q=new NpgsqlCommand("INSERT INTO householdhub.task_recurrences(task_id,frequency,interval_count,anchor_date,anchor_time,time_zone_id,until_date,enabled,effective_after,schedule_version,sequence_offset,next_sequence) VALUES(@task,@frequency,@interval,@date,@time,@zone,@until,true,@effective,@version,@offset,0) ON CONFLICT(task_id) DO UPDATE SET frequency=EXCLUDED.frequency,interval_count=EXCLUDED.interval_count,anchor_date=EXCLUDED.anchor_date,anchor_time=EXCLUDED.anchor_time,time_zone_id=EXCLUDED.time_zone_id,until_date=EXCLUDED.until_date,enabled=true,effective_after=EXCLUDED.effective_after,schedule_version=EXCLUDED.schedule_version,sequence_offset=EXCLUDED.sequence_offset,next_sequence=0,updated_at=now()",c,tx);
            q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("frequency",rule.Frequency);q.Parameters.AddWithValue("interval",rule.Interval);q.Parameters.AddWithValue("date",rule.AnchorDate);q.Parameters.AddWithValue("time",(object?)rule.AnchorTime??DBNull.Value);q.Parameters.AddWithValue("zone",rule.TimeZoneId);q.Parameters.AddWithValue("until",(object?)rule.UntilDate??DBNull.Value);q.Parameters.AddWithValue("effective",effectiveDate);q.Parameters.AddWithValue("version",version);q.Parameters.AddWithValue("offset",offset);await q.ExecuteNonQueryAsync(ct);
            var first=Recurrence.At(rule,offset,TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId));
            var hasFirst=rule.UntilDate is null||first.Date<=rule.UntilDate;
            if(hasFirst)await InsertOccurrenceAsync(c,tx,task,version,0,first,rule.TimeZoneId,ct);
            await using var u=new NpgsqlCommand("UPDATE householdhub.tasks t SET due_at=(SELECT min(o.due_at) FROM householdhub.task_occurrences o WHERE o.task_id=t.id AND o.state='pending'),completed_at=NULL,completed_by=NULL,updated_at=now() WHERE t.id=@task",c,tx);u.Parameters.AddWithValue("task",task);await u.ExecuteNonQueryAsync(ct);
        }
        }
        await tx.CommitAsync(ct);return true;
    }

    public async Task<bool> StopRecurrenceAsync(AuthSession s,Guid list,Guid task,DateTimeOffset? due,CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
        await using(var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@task))",c,tx)){gate.Parameters.AddWithValue("task",task.ToString());await gate.ExecuteNonQueryAsync(ct);}
        await using(var auth=new NpgsqlCommand($"SELECT EXISTS(SELECT 1 FROM householdhub.task_recurrences r JOIN householdhub.tasks t ON t.id=r.task_id WHERE r.task_id=@task AND t.list_id=@list AND {VisibleList})",c,tx)){auth.Parameters.AddWithValue("task",task);auth.Parameters.AddWithValue("list",list);auth.Parameters.AddWithValue("user",s.UserId);if(!(bool)(await auth.ExecuteScalarAsync(ct)??false))return false;}
        await using(var disable=new NpgsqlCommand("UPDATE householdhub.task_recurrences SET enabled=false,updated_at=now() WHERE task_id=@task",c,tx)){disable.Parameters.AddWithValue("task",task);await disable.ExecuteNonQueryAsync(ct);}
        await using(var future=new NpgsqlCommand("DELETE FROM householdhub.task_occurrences WHERE task_id=@task AND state='pending' AND due_at>now() AND schedule_version<>0",c,tx)){future.Parameters.AddWithValue("task",task);await future.ExecuteNonQueryAsync(ct);}
        await using(var pending=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM householdhub.task_occurrences WHERE task_id=@task AND state='pending' AND due_at<=now() AND schedule_version<>0)",c,tx)){pending.Parameters.AddWithValue("task",task);if(!(bool)(await pending.ExecuteScalarAsync(ct)??false)){await using var delete=new NpgsqlCommand("DELETE FROM householdhub.task_recurrences WHERE task_id=@task",c,tx);delete.Parameters.AddWithValue("task",task);await delete.ExecuteNonQueryAsync(ct);}}
        await using(var u=new NpgsqlCommand("UPDATE householdhub.tasks t SET due_at=COALESCE((SELECT min(o.due_at) FROM householdhub.task_occurrences o WHERE o.task_id=t.id AND o.state='pending'),@due),completed_at=NULL,completed_by=NULL,updated_at=now() WHERE t.id=@task",c,tx)){u.Parameters.AddWithValue("task",task);u.Parameters.AddWithValue("due",(object?)due??DBNull.Value);await u.ExecuteNonQueryAsync(ct);}
        await tx.CommitAsync(ct);return true;
    }

    public async Task SeedOneTimeOccurrenceAsync(AuthSession s,Guid list,Guid task,DateTimeOffset? due,TimeZoneInfo zone,CancellationToken ct)
    {if(due is null)return;await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand($"INSERT INTO householdhub.task_occurrences(id,task_id,schedule_version,sequence_no,scheduled_local_date,scheduled_local_time,time_zone_id,due_at) SELECT @id,t.id,0,(SELECT COALESCE(max(sequence_no)+1,0) FROM householdhub.task_occurrences WHERE task_id=t.id AND schedule_version=0),@date,@time,@zone,@due FROM householdhub.tasks t WHERE t.id=@task AND t.list_id=@list AND {VisibleList} AND NOT EXISTS(SELECT 1 FROM householdhub.task_occurrences WHERE task_id=t.id AND schedule_version=0 AND state='pending')",c);q.Parameters.AddWithValue("id",Guid.NewGuid());q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);q.Parameters.AddWithValue("date",DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(due.Value,zone).DateTime));var localTime=TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(due.Value,zone).DateTime);q.Parameters.AddWithValue("time",localTime==TimeOnly.MinValue?DBNull.Value:localTime);q.Parameters.AddWithValue("zone",zone.Id);q.Parameters.AddWithValue("due",due.Value);await q.ExecuteNonQueryAsync(ct);}

    public async Task<int> GenerateOccurrencesAsync(CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("SELECT r.task_id,r.frequency,r.interval_count,r.anchor_date,r.anchor_time,r.time_zone_id,r.until_date,r.schedule_version FROM householdhub.task_recurrences r WHERE r.enabled ORDER BY r.updated_at,r.task_id LIMIT 100",c);
        var schedules=new List<(Guid Task,RecurrenceRule Rule,int Version)>();await using(var rd=await q.ExecuteReaderAsync(ct))while(await rd.ReadAsync(ct))schedules.Add((rd.GetGuid(0),new RecurrenceRule(rd.GetString(1),rd.GetInt32(2),DateOnly.FromDateTime(rd.GetDateTime(3)),rd.IsDBNull(4)?null:TimeOnly.FromTimeSpan(rd.GetTimeSpan(4)),rd.GetString(5),rd.IsDBNull(6)?null:DateOnly.FromDateTime(rd.GetDateTime(6))),rd.GetInt32(7)));
        var inserted=0;
        foreach(var item in schedules)
        {
            ct.ThrowIfCancellationRequested();var zone=TimeZoneInfo.FindSystemTimeZoneById(item.Rule.TimeZoneId);var now=DateTimeOffset.UtcNow;
            await using var tx=await c.BeginTransactionAsync(ct);
            await using(var global=new NpgsqlCommand("SELECT pg_try_advisory_xact_lock(728104237)",c,tx)){if(!(bool)(await global.ExecuteScalarAsync(ct)??false)){await tx.RollbackAsync(ct);return inserted;}}
            await using(var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@task))",c,tx)){gate.Parameters.AddWithValue("task",item.Task.ToString());await gate.ExecuteNonQueryAsync(ct);}
            long offset;long next;
            await using(var state=new NpgsqlCommand("SELECT sequence_offset,next_sequence FROM householdhub.task_recurrences WHERE task_id=@task AND enabled AND schedule_version=@version FOR UPDATE",c,tx)){state.Parameters.AddWithValue("task",item.Task);state.Parameters.AddWithValue("version",item.Version);await using var reader=await state.ExecuteReaderAsync(ct);if(!await reader.ReadAsync(ct)){await tx.CommitAsync(ct);continue;}offset=reader.GetInt64(0);next=reader.GetInt64(1);}
            var created=0;var finished=false;
            while(created<250)
            {
                ScheduledOccurrence occurrence;
                try{occurrence=Recurrence.At(item.Rule,checked(offset+next),zone);}catch(ArgumentOutOfRangeException){finished=true;break;}
                if(item.Rule.UntilDate is not null&&occurrence.Date>item.Rule.UntilDate){finished=true;break;}
                await InsertOccurrenceAsync(c,tx,item.Task,item.Version,next,occurrence,item.Rule.TimeZoneId,ct);
                inserted++;created++;
                if(occurrence.DueAt>now)break;
                next++;
            }
            await using(var save=new NpgsqlCommand("UPDATE householdhub.task_recurrences SET next_sequence=@next,enabled=CASE WHEN @finished THEN false ELSE enabled END,updated_at=now() WHERE task_id=@task AND schedule_version=@version",c,tx)){save.Parameters.AddWithValue("next",next);save.Parameters.AddWithValue("finished",finished);save.Parameters.AddWithValue("task",item.Task);save.Parameters.AddWithValue("version",item.Version);await save.ExecuteNonQueryAsync(ct);}
            if(finished){await using var clearDue=new NpgsqlCommand("UPDATE householdhub.tasks SET due_at=NULL,updated_at=now() WHERE id=@task",c,tx);clearDue.Parameters.AddWithValue("task",item.Task);await clearDue.ExecuteNonQueryAsync(ct);}
            await tx.CommitAsync(ct);
        }
        return inserted;
    }

    public async Task<int> QueueDueRemindersAsync(CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
        await using(var gateUsers=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(recipient_id::text)) FROM (SELECT DISTINCT CASE WHEN NOT l.is_shared THEN l.owner_id WHEN t.assignee_id IS NOT NULL THEN t.assignee_id ELSE t.created_by END recipient_id FROM householdhub.task_occurrences o JOIN householdhub.tasks t ON t.id=o.task_id JOIN householdhub.task_lists l ON l.id=t.list_id WHERE t.notifications_enabled AND o.state='pending') recipients WHERE recipient_id IS NOT NULL ORDER BY recipient_id",c,tx))await gateUsers.ExecuteNonQueryAsync(ct);
        await using(var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(task_id::text)) FROM (SELECT DISTINCT t.id task_id FROM householdhub.tasks t JOIN householdhub.task_occurrences o ON o.task_id=t.id WHERE t.notifications_enabled AND o.state='pending') eligible ORDER BY task_id",c,tx))await gate.ExecuteNonQueryAsync(ct);
        var candidates=new List<(Guid Task,Guid Occurrence,Guid Recipient,DateOnly LocalDate,TimeOnly? OccurrenceTime,TimeOnly? DateReminderTime,int Offset,string ScheduleZone,TimeOnly? QuietStart,TimeOnly? QuietEnd,string QuietZone)>();
        const string select="SELECT t.id,o.id,u.id,o.scheduled_local_date,o.scheduled_local_time,t.reminder_local_time,t.reminder_offset_minutes,o.time_zone_id,u.quiet_hours_start,u.quiet_hours_end,u.notification_time_zone FROM householdhub.task_occurrences o JOIN householdhub.tasks t ON t.id=o.task_id JOIN householdhub.task_lists l ON l.id=t.list_id JOIN householdhub.users u ON u.id=CASE WHEN NOT l.is_shared THEN l.owner_id WHEN t.assignee_id IS NOT NULL THEN t.assignee_id ELSE t.created_by END WHERE t.notifications_enabled AND o.state='pending' AND o.due_at IS NOT NULL AND u.removed_at IS NULL AND (NOT l.is_shared OR t.assignee_id IS NULL OR EXISTS(SELECT 1 FROM householdhub.users a WHERE a.id=t.assignee_id AND a.removed_at IS NULL)) ORDER BY t.id,o.due_at,o.id";
        await using(var q=new NpgsqlCommand(select,c,tx))await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))candidates.Add((r.GetGuid(0),r.GetGuid(1),r.GetGuid(2),DateOnly.FromDateTime(r.GetDateTime(3)),r.IsDBNull(4)?null:TimeOnly.FromTimeSpan(r.GetTimeSpan(4)),r.IsDBNull(5)?null:TimeOnly.FromTimeSpan(r.GetTimeSpan(5)),r.GetInt32(6),r.GetString(7),r.IsDBNull(8)?null:TimeOnly.FromTimeSpan(r.GetTimeSpan(8)),r.IsDBNull(9)?null:TimeOnly.FromTimeSpan(r.GetTimeSpan(9)),r.GetString(10)));
        var inserted=0;
        foreach(var candidate in candidates)
        {
            var scheduled=ReminderTiming.Schedule(candidate.LocalDate,candidate.OccurrenceTime,candidate.DateReminderTime,candidate.Offset,TimeZoneInfo.FindSystemTimeZoneById(candidate.ScheduleZone));
            var quietZone=TimeZoneInfo.FindSystemTimeZoneById(candidate.QuietZone);
            var due=ReminderTiming.DeferForQuietHours(scheduled,candidate.QuietStart,candidate.QuietEnd,quietZone);
            await using var insert=new NpgsqlCommand("INSERT INTO householdhub.task_reminders(id,task_id,occurrence_id,recipient_id,reminder_slot,due_at) VALUES(@id,@task,@occurrence,@recipient,0,@due) ON CONFLICT(occurrence_id,recipient_id,reminder_slot) DO UPDATE SET due_at=EXCLUDED.due_at,state='queued' WHERE householdhub.task_reminders.state IN('queued','cancelled')",c,tx);
            insert.Parameters.AddWithValue("id",Guid.NewGuid());insert.Parameters.AddWithValue("task",candidate.Task);insert.Parameters.AddWithValue("occurrence",candidate.Occurrence);insert.Parameters.AddWithValue("recipient",candidate.Recipient);insert.Parameters.AddWithValue("due",due);
            inserted+=await insert.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);return inserted;
    }
    public async Task<IReadOnlyList<(Guid Id,Guid TaskId,Guid ListId,string Title,string ListName,DateTimeOffset DueAt,bool Read)>> DueRemindersAsync(AuthSession s,CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);
        await using var q=new NpgsqlCommand($"""
        SELECT r.id,t.id,t.title,l.name,r.due_at,l.id,(r.read_at IS NOT NULL) FROM householdhub.task_reminders r
        JOIN householdhub.tasks t ON t.id=r.task_id JOIN householdhub.task_lists l ON l.id=t.list_id
        WHERE r.recipient_id=@user AND r.state IN('queued','sent') AND t.notifications_enabled AND r.due_at<=now()
          AND (l.is_shared OR l.owner_id=@user)
        ORDER BY r.due_at DESC LIMIT 100
        """,c);
        q.Parameters.AddWithValue("user",s.UserId);
        await using var rd=await q.ExecuteReaderAsync(ct);var rows=new List<(Guid,Guid,Guid,string,string,DateTimeOffset,bool)>();
        while(await rd.ReadAsync(ct))rows.Add((rd.GetGuid(0),rd.GetGuid(1),rd.GetGuid(5),rd.GetString(2),rd.GetString(3),rd.GetFieldValue<DateTimeOffset>(4),rd.GetBoolean(6)));
        return rows;
    }

    public async Task<bool> MarkReminderReadAsync(Guid user,Guid reminder,CancellationToken ct)
    {await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("UPDATE householdhub.task_reminders SET read_at=COALESCE(read_at,now()) WHERE id=@id AND recipient_id=@user AND state IN('queued','sent')",c);q.Parameters.AddWithValue("id",reminder);q.Parameters.AddWithValue("user",user);return await q.ExecuteNonQueryAsync(ct)==1;}

    public async Task SetQuietHoursAsync(Guid user,TimeOnly? start,TimeOnly? end,string timeZoneId,CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
        await using(var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@user))",c,tx)){gate.Parameters.AddWithValue("user",user.ToString());await gate.ExecuteNonQueryAsync(ct);}
        await using var q=new NpgsqlCommand("UPDATE householdhub.users SET quiet_hours_start=@start,quiet_hours_end=@end,notification_time_zone=@zone WHERE id=@user AND removed_at IS NULL",c,tx);
        q.Parameters.AddWithValue("start",(object?)start??DBNull.Value);q.Parameters.AddWithValue("end",(object?)end??DBNull.Value);q.Parameters.AddWithValue("zone",timeZoneId);q.Parameters.AddWithValue("user",user);
        await q.ExecuteNonQueryAsync(ct);
        await using(var cancel=new NpgsqlCommand("UPDATE householdhub.push_deliveries SET state='cancelled' WHERE recipient_id=@user AND state='queued'",c,tx)){cancel.Parameters.AddWithValue("user",user);await cancel.ExecuteNonQueryAsync(ct);}
        await using(var remove=new NpgsqlCommand("DELETE FROM householdhub.push_delivery_items i USING householdhub.push_deliveries d WHERE i.delivery_id=d.id AND d.recipient_id=@user AND d.state='cancelled'",c,tx)){remove.Parameters.AddWithValue("user",user);await remove.ExecuteNonQueryAsync(ct);}
        await using(var deferUntilRecalculated=new NpgsqlCommand("UPDATE householdhub.task_reminders SET due_at=GREATEST(due_at,now()+interval '1 minute') WHERE recipient_id=@user AND state='queued'",c,tx)){deferUntilRecalculated.Parameters.AddWithValue("user",user);await deferUntilRecalculated.ExecuteNonQueryAsync(ct);}
        await tx.CommitAsync(ct);
    }

    public async Task<(TimeOnly? Start,TimeOnly? End)> QuietHoursAsync(Guid user,CancellationToken ct)
    {await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("SELECT quiet_hours_start,quiet_hours_end FROM householdhub.users WHERE id=@user AND removed_at IS NULL",c);q.Parameters.AddWithValue("user",user);await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return(null,null);return(r.IsDBNull(0)?null:TimeOnly.FromTimeSpan(r.GetTimeSpan(0)),r.IsDBNull(1)?null:TimeOnly.FromTimeSpan(r.GetTimeSpan(1)));}

    public async Task<IReadOnlyList<(Guid Id,string Status,DateTimeOffset Created,DateTimeOffset? LastAttempt,string? Error)>> PushDevicesAsync(Guid user,CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("SELECT id,last_status,created_at,last_attempt_at,last_error FROM householdhub.push_devices WHERE user_id=@u ORDER BY created_at DESC",c);q.Parameters.AddWithValue("u",user);
        await using var r=await q.ExecuteReaderAsync(ct);var rows=new List<(Guid,string,DateTimeOffset,DateTimeOffset?,string?)>();while(await r.ReadAsync(ct))rows.Add((r.GetGuid(0),r.GetString(1),r.GetFieldValue<DateTimeOffset>(2),r.IsDBNull(3)?null:r.GetFieldValue<DateTimeOffset>(3),r.IsDBNull(4)?null:r.GetString(4)));return rows;
    }
    public async Task<Guid?> SavePushDeviceAsync(Guid user,string endpoint,string key,string auth,CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);var id=Guid.NewGuid();
        await using var q=new NpgsqlCommand("INSERT INTO householdhub.push_devices(id,user_id,endpoint,p256dh,auth_secret) VALUES(@id,@u,@e,@k,@a) ON CONFLICT(endpoint) DO UPDATE SET p256dh=EXCLUDED.p256dh,auth_secret=EXCLUDED.auth_secret,last_status='subscribed',last_error=NULL WHERE householdhub.push_devices.user_id=EXCLUDED.user_id RETURNING id",c);
        q.Parameters.AddWithValue("id",id);q.Parameters.AddWithValue("u",user);q.Parameters.AddWithValue("e",endpoint);q.Parameters.AddWithValue("k",key);q.Parameters.AddWithValue("a",auth);return await q.ExecuteScalarAsync(ct) as Guid?;
    }
    public async Task<bool> RemovePushDeviceAsync(Guid user,Guid device,CancellationToken ct)
    {await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("DELETE FROM householdhub.push_devices WHERE id=@d AND user_id=@u",c);q.Parameters.AddWithValue("d",device);q.Parameters.AddWithValue("u",user);return await q.ExecuteNonQueryAsync(ct)==1;}

    public async Task<int> PreparePushDeliveriesAsync(CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);
        var devices=new List<Guid>();await using(var q=new NpgsqlCommand("SELECT id FROM householdhub.push_devices",c))await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))devices.Add(r.GetGuid(0));
        var prepared=0;
        foreach(var device in devices)
        {
            await using var tx=await c.BeginTransactionAsync(ct);
            await using(var lockDevice=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@device))",c,tx)){lockDevice.Parameters.AddWithValue("device",device.ToString());await lockDevice.ExecuteNonQueryAsync(ct);}
            await using(var lockUser=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(user_id::text)) FROM householdhub.push_devices WHERE id=@device",c,tx)){lockUser.Parameters.AddWithValue("device",device);await lockUser.ExecuteNonQueryAsync(ct);}
            await using(var lockTasks=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(task_id::text)) FROM (SELECT DISTINCT t.id task_id FROM householdhub.task_reminders r JOIN householdhub.tasks t ON t.id=r.task_id JOIN householdhub.task_occurrences o ON o.id=r.occurrence_id WHERE r.recipient_id=(SELECT user_id FROM householdhub.push_devices WHERE id=@device) AND r.due_at<=now() AND r.state='queued' AND t.notifications_enabled AND o.state='pending') eligible ORDER BY task_id",c,tx)){lockTasks.Parameters.AddWithValue("device",device);await lockTasks.ExecuteNonQueryAsync(ct);}
            var items=new List<(Guid Reminder,Guid Task)>();
            await using(var q=new NpgsqlCommand("SELECT r.id,t.id FROM householdhub.task_reminders r JOIN householdhub.tasks t ON t.id=r.task_id JOIN householdhub.task_occurrences o ON o.id=r.occurrence_id JOIN householdhub.push_devices d ON d.user_id=r.recipient_id WHERE d.id=@device AND r.due_at<=now() AND r.state='queued' AND t.notifications_enabled AND o.state='pending' AND NOT EXISTS(SELECT 1 FROM householdhub.push_delivery_items i WHERE i.reminder_id=r.id AND i.device_id=d.id) ORDER BY r.due_at,r.id LIMIT 100",c,tx))
            {q.Parameters.AddWithValue("device",device);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))items.Add((r.GetGuid(0),r.GetGuid(1)));}
            if(items.Count>0)
            {
                var id=Guid.NewGuid();
                await using(var add=new NpgsqlCommand("INSERT INTO householdhub.push_deliveries(id,recipient_id,device_id,summary_count) SELECT @id,user_id,@device,@count FROM householdhub.push_devices WHERE id=@device",c,tx)){add.Parameters.AddWithValue("id",id);add.Parameters.AddWithValue("device",device);add.Parameters.AddWithValue("count",items.Count);await add.ExecuteNonQueryAsync(ct);}
                foreach(var item in items){await using var addItem=new NpgsqlCommand("INSERT INTO householdhub.push_delivery_items(delivery_id,device_id,reminder_id) VALUES(@delivery,@device,@reminder) ON CONFLICT(reminder_id,device_id) DO NOTHING",c,tx);addItem.Parameters.AddWithValue("delivery",id);addItem.Parameters.AddWithValue("device",device);addItem.Parameters.AddWithValue("reminder",item.Reminder);await addItem.ExecuteNonQueryAsync(ct);}
                prepared++;
            }
            await tx.CommitAsync(ct);
        }
        return prepared;
    }

    public async Task<PushDelivery?> ClaimPushDeliveryAsync(CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
        await using var q=new NpgsqlCommand("SELECT d.id,d.device_id,d.summary_count,p.endpoint,p.p256dh,p.auth_secret,target.valid_count,target.task_id,target.list_id,d.attempt_count FROM householdhub.push_deliveries d JOIN householdhub.push_devices p ON p.id=d.device_id LEFT JOIN LATERAL(SELECT count(*)::int valid_count,(array_agg(t.id ORDER BY r.due_at))[1] task_id,(array_agg(t.list_id ORDER BY r.due_at))[1] list_id FROM householdhub.push_delivery_items i JOIN householdhub.task_reminders r ON r.id=i.reminder_id JOIN householdhub.tasks t ON t.id=r.task_id JOIN householdhub.task_occurrences o ON o.id=r.occurrence_id JOIN householdhub.task_lists l ON l.id=t.list_id JOIN householdhub.users recipient ON recipient.id=r.recipient_id WHERE i.delivery_id=d.id AND r.state IN('queued','sent') AND t.notifications_enabled AND o.state='pending' AND recipient.removed_at IS NULL AND ((NOT l.is_shared AND l.owner_id=r.recipient_id) OR (l.is_shared AND r.recipient_id=COALESCE(t.assignee_id,t.created_by)))) target ON true WHERE d.state='queued' AND d.next_attempt_at<=now() ORDER BY d.created_at LIMIT 1 FOR UPDATE OF d SKIP LOCKED",c,tx);
        Guid id,device;int count,attempt,validCount;string endpoint,key,auth;Guid? task,list;
        await using(var r=await q.ExecuteReaderAsync(ct)){if(!await r.ReadAsync(ct)){await tx.CommitAsync(ct);return null;}id=r.GetGuid(0);device=r.GetGuid(1);count=r.GetInt32(2);endpoint=r.GetString(3);key=r.GetString(4);auth=r.GetString(5);validCount=r.GetInt32(6);task=r.IsDBNull(7)?null:r.GetGuid(7);list=r.IsDBNull(8)?null:r.GetGuid(8);attempt=r.GetInt32(9);}
        if(validCount==0){await using var cancel=new NpgsqlCommand("UPDATE householdhub.push_deliveries SET state='cancelled' WHERE id=@id",c,tx);cancel.Parameters.AddWithValue("id",id);await cancel.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);return null;}
        count=validCount;
        await using(var recount=new NpgsqlCommand("UPDATE householdhub.push_deliveries SET summary_count=@count WHERE id=@id",c,tx)){recount.Parameters.AddWithValue("count",count);recount.Parameters.AddWithValue("id",id);await recount.ExecuteNonQueryAsync(ct);}
        await using(var mark=new NpgsqlCommand("UPDATE householdhub.push_deliveries SET state='sending',attempt_count=attempt_count+1,last_attempt_at=now() WHERE id=@id",c,tx)){mark.Parameters.AddWithValue("id",id);await mark.ExecuteNonQueryAsync(ct);}
        await tx.CommitAsync(ct);return new(id,device,count,endpoint,key,auth,task,list,attempt+1);
    }

    public async Task CompletePushDeliveryAsync(PushDelivery delivery,WebPushResult result,CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
        var state=result.Accepted?"accepted":result.Status=="expired"?"failed":result.Status=="retryable"&&delivery.Attempt<5?"queued":"failed";
        var next=result.Status=="retryable"?DateTimeOffset.UtcNow.AddMinutes(Math.Min(30,Math.Pow(2,delivery.Attempt))):DateTimeOffset.UtcNow;
        await using(var q=new NpgsqlCommand("UPDATE householdhub.push_deliveries SET state=@state,next_attempt_at=@next,last_error=@error WHERE id=@id",c,tx)){q.Parameters.AddWithValue("state",state);q.Parameters.AddWithValue("next",next);q.Parameters.AddWithValue("error",(object?)result.Error??DBNull.Value);q.Parameters.AddWithValue("id",delivery.Id);await q.ExecuteNonQueryAsync(ct);}
        var deviceStatus=result.Accepted?"push service accepted":result.Status=="expired"?"expired":result.Status=="retryable"&&delivery.Attempt>=5?"retry limit reached":result.Status;
        await using(var q=new NpgsqlCommand("UPDATE householdhub.push_devices SET last_status=@status,last_attempt_at=now(),last_error=@error WHERE id=@device",c,tx)){q.Parameters.AddWithValue("status",deviceStatus);q.Parameters.AddWithValue("error",(object?)result.Error??DBNull.Value);q.Parameters.AddWithValue("device",delivery.DeviceId);await q.ExecuteNonQueryAsync(ct);}
        if(result.Accepted)await using(var q=new NpgsqlCommand("UPDATE householdhub.task_reminders SET state='sent' WHERE id IN(SELECT reminder_id FROM householdhub.push_delivery_items WHERE delivery_id=@delivery) AND state='queued'",c,tx)){q.Parameters.AddWithValue("delivery",delivery.Id);await q.ExecuteNonQueryAsync(ct);}
        await tx.CommitAsync(ct);
    }

    public async Task MarkInterruptedPushAttemptsAsync(CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
        await using(var q=new NpgsqlCommand("UPDATE householdhub.push_devices p SET last_status='delivery unknown after restart',last_error='The server stopped during a push attempt. It was not retried to avoid a duplicate notification.' WHERE EXISTS(SELECT 1 FROM householdhub.push_deliveries d WHERE d.device_id=p.id AND d.state='sending')",c,tx))await q.ExecuteNonQueryAsync(ct);
        await using(var q=new NpgsqlCommand("UPDATE householdhub.push_deliveries SET state='failed',last_error='Delivery result unknown after process restart; not retried to avoid duplicate notification.' WHERE state='sending'",c,tx))await q.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task InsertOccurrenceAsync(NpgsqlConnection c,NpgsqlTransaction tx,Guid task,int version,long sequence,ScheduledOccurrence o,string zone,CancellationToken ct)
    {await using var q=new NpgsqlCommand("INSERT INTO householdhub.task_occurrences(id,task_id,schedule_version,sequence_no,scheduled_local_date,scheduled_local_time,time_zone_id,due_at) VALUES(@id,@task,@version,@sequence,@date,@time,@zone,@due) ON CONFLICT(task_id,schedule_version,sequence_no) DO NOTHING",c,tx);q.Parameters.AddWithValue("id",Guid.NewGuid());q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("version",version);q.Parameters.AddWithValue("sequence",sequence);q.Parameters.AddWithValue("date",o.Date);q.Parameters.AddWithValue("time",(object?)o.Time??DBNull.Value);q.Parameters.AddWithValue("zone",zone);q.Parameters.AddWithValue("due",o.DueAt);await q.ExecuteNonQueryAsync(ct);}

    private const string VisibleList = "EXISTS(SELECT 1 FROM householdhub.task_lists l LEFT JOIN householdhub.users owner ON owner.id=l.owner_id WHERE l.id=@list AND (l.is_shared OR (l.owner_id=@user AND owner.removed_at IS NULL)))";
    public async Task<IReadOnlyList<TaskList>> ListsAsync(AuthSession s,CancellationToken ct)
    {
        await using var c=await OpenAsync(ct); await using var q=new NpgsqlCommand("SELECT l.id,l.owner_id,l.name,l.description,l.is_shared FROM householdhub.task_lists l LEFT JOIN householdhub.users o ON o.id=l.owner_id WHERE l.is_shared OR (l.owner_id=@u AND o.removed_at IS NULL) ORDER BY l.is_shared DESC,l.name",c); q.Parameters.AddWithValue("u",s.UserId); await using var r=await q.ExecuteReaderAsync(ct); var rows=new List<TaskList>(); while(await r.ReadAsync(ct)) rows.Add(new(r.GetGuid(0),r.IsDBNull(1)?null:r.GetGuid(1),r.GetString(2),r.GetString(3),r.GetBoolean(4))); return rows;
    }
    public async Task<TaskList?> ListAsync(AuthSession s,Guid id,CancellationToken ct)
    { await using var c=await OpenAsync(ct); await using var q=new NpgsqlCommand("SELECT l.id,l.owner_id,l.name,l.description,l.is_shared FROM householdhub.task_lists l LEFT JOIN householdhub.users o ON o.id=l.owner_id WHERE l.id=@id AND (l.is_shared OR (l.owner_id=@u AND o.removed_at IS NULL))",c); q.Parameters.AddWithValue("id",id);q.Parameters.AddWithValue("u",s.UserId);await using var r=await q.ExecuteReaderAsync(ct);return await r.ReadAsync(ct)?new(r.GetGuid(0),r.IsDBNull(1)?null:r.GetGuid(1),r.GetString(2),r.GetString(3),r.GetBoolean(4)):null; }
    public async Task CreateListAsync(AuthSession s,string name,string description,bool shared,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("INSERT INTO householdhub.task_lists(id,owner_id,name,description,is_shared) SELECT @id,@u,@n,@d,@s WHERE EXISTS(SELECT 1 FROM householdhub.users WHERE id=@u AND removed_at IS NULL)",c);q.Parameters.AddWithValue("id",Guid.NewGuid());q.Parameters.AddWithValue("u",s.UserId);q.Parameters.AddWithValue("n",name);q.Parameters.AddWithValue("d",description);q.Parameters.AddWithValue("s",shared);await q.ExecuteNonQueryAsync(ct); }
    public async Task<bool> UpdateListAsync(AuthSession s,Guid id,string name,string description,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("UPDATE householdhub.task_lists l SET name=@n,description=@d,updated_at=now() WHERE l.id=@id AND (l.is_shared OR (l.owner_id=@u AND EXISTS(SELECT 1 FROM householdhub.users o WHERE o.id=l.owner_id AND o.removed_at IS NULL)))",c);q.Parameters.AddWithValue("id",id);q.Parameters.AddWithValue("u",s.UserId);q.Parameters.AddWithValue("n",name);q.Parameters.AddWithValue("d",description);return await q.ExecuteNonQueryAsync(ct)==1; }
    public async Task<bool> DeleteListAsync(AuthSession s,Guid id,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("DELETE FROM householdhub.task_lists l WHERE l.id=@id AND (l.is_shared OR (l.owner_id=@u AND EXISTS(SELECT 1 FROM householdhub.users o WHERE o.id=l.owner_id AND o.removed_at IS NULL)))",c);q.Parameters.AddWithValue("id",id);q.Parameters.AddWithValue("u",s.UserId);return await q.ExecuteNonQueryAsync(ct)==1; }
    public async Task<IReadOnlyList<(Guid Id,string Email)>> ActiveMembersAsync(CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("SELECT id,email FROM householdhub.users WHERE removed_at IS NULL ORDER BY email",c);await using var r=await q.ExecuteReaderAsync(ct);var rows=new List<(Guid,string)>();while(await r.ReadAsync(ct))rows.Add((r.GetGuid(0),r.GetString(1)));return rows; }
    public async Task<Guid?> CreateTaskAsync(AuthSession s,Guid list,string title,string description,DateTimeOffset? due,int priority,Guid? assignee,bool notifications,int reminderOffsetMinutes,TimeOnly? reminderLocalTime,CancellationToken ct)
    { await using var c=await OpenAsync(ct); await using var q=new NpgsqlCommand($"INSERT INTO householdhub.tasks(id,list_id,title,description,due_at,priority,assignee_id,notifications_enabled,created_by,reminder_offset_minutes,reminder_local_time) SELECT @id,@list,@title,@description,@due,@priority,@assignee,@notify,@user,@offset,@localtime WHERE {VisibleList} AND (NOT @hasassignee OR (EXISTS(SELECT 1 FROM householdhub.users WHERE id=@assignee AND removed_at IS NULL) AND EXISTS(SELECT 1 FROM householdhub.task_lists WHERE id=@list AND is_shared))) RETURNING id",c);q.Parameters.AddWithValue("id",Guid.NewGuid());q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);q.Parameters.AddWithValue("title",title);q.Parameters.AddWithValue("description",description);q.Parameters.AddWithValue("due",(object?)due??DBNull.Value);q.Parameters.AddWithValue("priority",priority);q.Parameters.AddWithValue("assignee",(object?)assignee??DBNull.Value);q.Parameters.AddWithValue("notify",notifications);q.Parameters.AddWithValue("offset",reminderOffsetMinutes);q.Parameters.AddWithValue("localtime",(object?)reminderLocalTime??DBNull.Value);q.Parameters.AddWithValue("hasassignee",assignee.HasValue);return await q.ExecuteScalarAsync(ct) as Guid?; }
    public async Task<IReadOnlyList<TaskItem>> ListTasksAsync(AuthSession s,Guid list,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand($"SELECT t.id,t.list_id,l.name,t.title,t.description,COALESCE((SELECT min(o.due_at) FROM householdhub.task_occurrences o WHERE o.task_id=t.id AND o.state='pending'),t.due_at),t.priority,t.assignee_id,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END,t.notifications_enabled,t.completed_at,t.reminder_offset_minutes,t.reminder_local_time FROM householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id LEFT JOIN householdhub.users u ON u.id=t.assignee_id WHERE t.list_id=@list AND {VisibleList} ORDER BY COALESCE((SELECT min(o.due_at) FROM householdhub.task_occurrences o WHERE o.task_id=t.id AND o.state='pending'),t.due_at) NULLS LAST,t.created_at DESC",c);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);var rows=new List<TaskItem>();await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))rows.Add(ReadTask(r));foreach(var row in rows){row.Recurrence=await RecurrenceForAsync(c,row.Id,ct);row.Occurrences=await EnsureUpcomingAsync(c,row.Id,ct);if(row.Recurrence is null&&row.Occurrences.All(o=>o.State!="pending")&&row.CompletedAt is null)await SeedOneTimeOccurrenceAsync(s,list,row.Id,row.DueAt,TimeZoneInfo.Utc,ct);}return rows; }
    public async Task<TaskItem?> TaskAsync(AuthSession s,Guid list,Guid task,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand($"SELECT t.id,t.list_id,l.name,t.title,t.description,COALESCE((SELECT min(o.due_at) FROM householdhub.task_occurrences o WHERE o.task_id=t.id AND o.state='pending'),t.due_at),t.priority,t.assignee_id,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END,t.notifications_enabled,t.completed_at,t.reminder_offset_minutes,t.reminder_local_time FROM householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id LEFT JOIN householdhub.users u ON u.id=t.assignee_id WHERE t.id=@task AND t.list_id=@list AND {VisibleList}",c);q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);TaskItem? row;await using(var r=await q.ExecuteReaderAsync(ct))row=await r.ReadAsync(ct)?ReadTask(r):null;if(row is not null){row.Recurrence=await RecurrenceForAsync(c,row.Id,ct);row.Occurrences=await EnsureUpcomingAsync(c,row.Id,ct);row.Occurrences=await OccurrenceEventsAsync(c,row.Id,row.Occurrences,ct);row.Completions=await CompletionHistoryAsync(c,row.Id,ct);}return row; }
    public async Task<bool> UpdateTaskAsync(AuthSession s,Guid list,Guid task,string title,string description,DateTimeOffset? due,int priority,bool notifications,int reminderOffsetMinutes,TimeOnly? reminderLocalTime,Guid? assignee,bool updateRecurringOccurrence,TimeZoneInfo dueZone,CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
        await using(var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@task))",c,tx)){gate.Parameters.AddWithValue("task",task.ToString());await gate.ExecuteNonQueryAsync(ct);}
        await using var q=new NpgsqlCommand($"UPDATE householdhub.tasks t SET title=@title,description=@description,due_at=CASE WHEN EXISTS(SELECT 1 FROM householdhub.task_recurrences WHERE task_id=t.id) THEN t.due_at ELSE @due END,priority=@priority,notifications_enabled=@notify,reminder_offset_minutes=@offset,reminder_local_time=@localtime,assignee_id=@assignee,updated_at=now() WHERE t.id=@task AND t.list_id=@list AND {VisibleList} AND (NOT @hasassignee OR (EXISTS(SELECT 1 FROM householdhub.users WHERE id=@assignee AND removed_at IS NULL) AND EXISTS(SELECT 1 FROM householdhub.task_lists WHERE id=@list AND is_shared)))",c,tx);
        q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);q.Parameters.AddWithValue("title",title);q.Parameters.AddWithValue("description",description);q.Parameters.AddWithValue("due",(object?)due??DBNull.Value);q.Parameters.AddWithValue("priority",priority);q.Parameters.AddWithValue("notify",notifications);q.Parameters.AddWithValue("offset",reminderOffsetMinutes);q.Parameters.AddWithValue("localtime",(object?)reminderLocalTime??DBNull.Value);q.Parameters.AddWithValue("assignee",(object?)assignee??DBNull.Value);q.Parameters.AddWithValue("hasassignee",assignee.HasValue);
        if(await q.ExecuteNonQueryAsync(ct)!=1)return false;
        await using(var cancel=new NpgsqlCommand("UPDATE householdhub.task_reminders SET state='cancelled' WHERE task_id=@task AND state='queued'",c,tx)){cancel.Parameters.AddWithValue("task",task);await cancel.ExecuteNonQueryAsync(ct);}
        await using(var cancelDeliveries=new NpgsqlCommand("UPDATE householdhub.push_deliveries d SET state='cancelled' WHERE d.id IN(SELECT i.delivery_id FROM householdhub.push_delivery_items i JOIN householdhub.task_reminders r ON r.id=i.reminder_id WHERE r.task_id=@task) AND d.state='queued'",c,tx)){cancelDeliveries.Parameters.AddWithValue("task",task);await cancelDeliveries.ExecuteNonQueryAsync(ct);}
        await using(var removeItems=new NpgsqlCommand("DELETE FROM householdhub.push_delivery_items i USING householdhub.task_reminders r,householdhub.push_deliveries d WHERE i.reminder_id=r.id AND d.id=i.delivery_id AND r.task_id=@task AND d.state='cancelled'",c,tx)){removeItems.Parameters.AddWithValue("task",task);await removeItems.ExecuteNonQueryAsync(ct);}
        DateOnly? localDate=due is null?null:DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(due.Value,dueZone).DateTime);
        TimeOnly? localTime=due is null?null:TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(due.Value,dueZone).DateTime);
        if(updateRecurringOccurrence)
        {
            if(due is null)return false;
            await using(var move=new NpgsqlCommand("UPDATE householdhub.task_occurrences SET due_at=@due,scheduled_local_date=@date,scheduled_local_time=@time,time_zone_id=@zone WHERE id=(SELECT id FROM householdhub.task_occurrences WHERE task_id=@task AND schedule_version<>0 AND state='pending' ORDER BY due_at,created_at LIMIT 1)",c,tx)){move.Parameters.AddWithValue("task",task);move.Parameters.AddWithValue("due",due.Value);move.Parameters.AddWithValue("date",localDate!.Value);move.Parameters.AddWithValue("time",localTime is null||localTime==TimeOnly.MinValue?DBNull.Value:localTime.Value);move.Parameters.AddWithValue("zone",dueZone.Id);if(await move.ExecuteNonQueryAsync(ct)!=1)return false;}
            await using var sync=new NpgsqlCommand("UPDATE householdhub.tasks t SET due_at=(SELECT min(o.due_at) FROM householdhub.task_occurrences o WHERE o.task_id=t.id AND o.state='pending') WHERE t.id=@task",c,tx);sync.Parameters.AddWithValue("task",task);await sync.ExecuteNonQueryAsync(ct);
        }
        else if(!await HasRecurrenceAsync(c,tx,task,ct))
        {
            if(due is null){await using var delete=new NpgsqlCommand("DELETE FROM householdhub.task_occurrences WHERE task_id=@task AND schedule_version=0 AND state='pending'",c,tx);delete.Parameters.AddWithValue("task",task);await delete.ExecuteNonQueryAsync(ct);}
            else
            {
                await using var sync=new NpgsqlCommand("UPDATE householdhub.task_occurrences SET due_at=@due,scheduled_local_date=@date,scheduled_local_time=@time,time_zone_id=@zone WHERE task_id=@task AND schedule_version=0 AND state='pending'",c,tx);sync.Parameters.AddWithValue("task",task);sync.Parameters.AddWithValue("due",due.Value);sync.Parameters.AddWithValue("date",localDate!.Value);sync.Parameters.AddWithValue("time",localTime is null||localTime==TimeOnly.MinValue?DBNull.Value:localTime.Value);sync.Parameters.AddWithValue("zone",dueZone.Id);var updated=await sync.ExecuteNonQueryAsync(ct);
                if(updated==0)await InsertOneTimeOccurrenceAsync(c,tx,task,due.Value,dueZone,ct);
            }
        }
        await tx.CommitAsync(ct);return true;
    }

    private static async Task<bool> HasRecurrenceAsync(NpgsqlConnection c,NpgsqlTransaction tx,Guid task,CancellationToken ct)
    {await using var q=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM householdhub.task_recurrences WHERE task_id=@task)",c,tx);q.Parameters.AddWithValue("task",task);return (bool)(await q.ExecuteScalarAsync(ct)??false);}

    private static async Task InsertOneTimeOccurrenceAsync(NpgsqlConnection c,NpgsqlTransaction tx,Guid task,DateTimeOffset due,TimeZoneInfo zone,CancellationToken ct)
    {var local=TimeZoneInfo.ConvertTime(due,zone);var time=TimeOnly.FromDateTime(local.DateTime);await using var q=new NpgsqlCommand("INSERT INTO householdhub.task_occurrences(id,task_id,schedule_version,sequence_no,scheduled_local_date,scheduled_local_time,time_zone_id,due_at) SELECT @id,@task,0,COALESCE((SELECT max(sequence_no)+1 FROM householdhub.task_occurrences WHERE task_id=@task AND schedule_version=0),0),@date,@time,@zone,@due WHERE EXISTS(SELECT 1 FROM householdhub.tasks WHERE id=@task AND completed_at IS NULL)",c,tx);q.Parameters.AddWithValue("id",Guid.NewGuid());q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("due",due);q.Parameters.AddWithValue("date",DateOnly.FromDateTime(local.DateTime));q.Parameters.AddWithValue("time",time==TimeOnly.MinValue?DBNull.Value:time);q.Parameters.AddWithValue("zone",zone.Id);await q.ExecuteNonQueryAsync(ct);}
    public async Task<IReadOnlyList<TaskItem>> DashboardTasksAsync(AuthSession s,DateOnly today,TimeZoneInfo zone,CancellationToken ct)
    { var end=new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(today.AddDays(1).ToDateTime(TimeOnly.MinValue),zone),TimeSpan.Zero);await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("SELECT t.id,t.list_id,l.name,t.title,t.description,COALESCE((SELECT min(oc.due_at) FROM householdhub.task_occurrences oc WHERE oc.task_id=t.id AND oc.state='pending'),t.due_at),t.priority,t.assignee_id,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END,t.notifications_enabled,t.completed_at FROM householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id LEFT JOIN householdhub.users o ON o.id=l.owner_id LEFT JOIN householdhub.users u ON u.id=t.assignee_id WHERE (l.is_shared OR (l.owner_id=@user AND o.removed_at IS NULL)) AND t.notifications_enabled AND ((NOT EXISTS(SELECT 1 FROM householdhub.task_recurrences rr WHERE rr.task_id=t.id) AND t.due_at<@end AND t.completed_at IS NULL) OR (EXISTS(SELECT 1 FROM householdhub.task_recurrences rr WHERE rr.task_id=t.id) AND EXISTS(SELECT 1 FROM householdhub.task_occurrences oc WHERE oc.task_id=t.id AND oc.state='pending'))) ORDER BY COALESCE((SELECT min(oc.due_at) FROM householdhub.task_occurrences oc WHERE oc.task_id=t.id AND oc.state='pending'),t.due_at),t.priority",c);q.Parameters.AddWithValue("user",s.UserId);q.Parameters.AddWithValue("end",end);var rows=new List<TaskItem>();await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))rows.Add(ReadTask(r));var now=DateTimeOffset.UtcNow;foreach(var row in rows){row.Recurrence=await RecurrenceForAsync(c,row.Id,ct);row.Occurrences=await EnsureUpcomingAsync(c,row.Id,ct);if(row.Recurrence is null&&row.CompletedAt is null&&row.DueAt is not null&&row.Occurrences.All(o=>o.State!="pending"))await SeedOneTimeOccurrenceAsync(s,row.ListId,row.Id,row.DueAt,zone,ct);if(row.Recurrence is null)row.Occurrences=await EnsureUpcomingAsync(c,row.Id,ct);}return rows.Where(row=>row.Occurrences.Any(o=>o.State=="pending"&&o.ScheduledDate<=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,TimeZoneInfo.FindSystemTimeZoneById(o.TimeZoneId)).DateTime))).ToList(); }
    public async Task<bool> SetTaskCompletedAsync(AuthSession s,Guid list,Guid task,bool completed,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);await using var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@task))",c,tx);gate.Parameters.AddWithValue("task",task.ToString());await gate.ExecuteNonQueryAsync(ct);await using var auth=new NpgsqlCommand($"SELECT EXISTS(SELECT 1 FROM householdhub.tasks t WHERE t.id=@task AND t.list_id=@list AND {VisibleList} AND NOT EXISTS(SELECT 1 FROM householdhub.task_recurrences r WHERE r.task_id=t.id AND r.enabled))",c,tx);auth.Parameters.AddWithValue("task",task);auth.Parameters.AddWithValue("list",list);auth.Parameters.AddWithValue("user",s.UserId);if(!(bool)(await auth.ExecuteScalarAsync(ct)??false))return false;if(completed){await using var ins=new NpgsqlCommand("INSERT INTO householdhub.task_completions(id,task_id,completed_by) SELECT @id,@task,@user WHERE NOT EXISTS(SELECT 1 FROM householdhub.task_completions WHERE task_id=@task AND reopened_at IS NULL); UPDATE householdhub.tasks SET completed_at=now(),completed_by=@user WHERE id=@task AND completed_at IS NULL; UPDATE householdhub.task_occurrences SET state='completed',completed_by=@user,completed_at=now() WHERE task_id=@task AND schedule_version=0 AND state='pending'",c,tx);ins.Parameters.AddWithValue("id",Guid.NewGuid());ins.Parameters.AddWithValue("task",task);ins.Parameters.AddWithValue("user",s.UserId);await ins.ExecuteNonQueryAsync(ct);}else{await using var reopen=new NpgsqlCommand("UPDATE householdhub.task_completions SET reopened_at=now() WHERE id=(SELECT id FROM householdhub.task_completions WHERE task_id=@task AND reopened_at IS NULL ORDER BY completed_at DESC LIMIT 1); UPDATE householdhub.task_occurrences SET state='pending',completed_by=NULL,completed_at=NULL,reopened_at=now() WHERE task_id=@task AND schedule_version=0 AND state='completed'; UPDATE householdhub.tasks SET completed_at=NULL,completed_by=NULL WHERE id=@task",c,tx);reopen.Parameters.AddWithValue("task",task);await reopen.ExecuteNonQueryAsync(ct);}await tx.CommitAsync(ct);return true; }
    public async Task<bool> DeleteTaskAsync(AuthSession s,Guid list,Guid task,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand($"DELETE FROM householdhub.tasks t WHERE t.id=@task AND t.list_id=@list AND {VisibleList}",c);q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);return await q.ExecuteNonQueryAsync(ct)==1; }
    public async Task<bool> SetOccurrenceCompletedAsync(AuthSession s,Guid list,Guid task,Guid occurrence,bool completed,CancellationToken ct)
    {
        await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
        await using(var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@task))",c,tx)){gate.Parameters.AddWithValue("task",task.ToString());await gate.ExecuteNonQueryAsync(ct);}
        var state=completed?"completed":"pending";
        await using var q=new NpgsqlCommand($"UPDATE householdhub.task_occurrences o SET state=@state,completed_by=CASE WHEN @done THEN @user ELSE NULL END,completed_at=CASE WHEN @done THEN now() ELSE NULL END,reopened_at=CASE WHEN @done THEN o.reopened_at ELSE now() END WHERE o.id=@occurrence AND o.task_id=@task AND EXISTS(SELECT 1 FROM householdhub.tasks t WHERE t.id=@task AND t.list_id=@list AND {VisibleList}) AND ((@done AND o.state='pending') OR (NOT @done AND o.state='completed'))",c,tx);
        q.Parameters.AddWithValue("state",state);q.Parameters.AddWithValue("done",completed);q.Parameters.AddWithValue("user",s.UserId);q.Parameters.AddWithValue("occurrence",occurrence);q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("list",list);
        var changed=await q.ExecuteNonQueryAsync(ct)==1;
        if(changed)
        {
            if(completed)
            {
                await using(var cancel=new NpgsqlCommand("UPDATE householdhub.task_reminders SET state='cancelled' WHERE occurrence_id=@occurrence AND state='queued'",c,tx)){cancel.Parameters.AddWithValue("occurrence",occurrence);await cancel.ExecuteNonQueryAsync(ct);}
                await using(var cancelBatch=new NpgsqlCommand("UPDATE householdhub.push_deliveries d SET state='cancelled' WHERE d.id IN(SELECT i.delivery_id FROM householdhub.push_delivery_items i JOIN householdhub.task_reminders r ON r.id=i.reminder_id WHERE r.occurrence_id=@occurrence) AND d.state='queued'",c,tx)){cancelBatch.Parameters.AddWithValue("occurrence",occurrence);await cancelBatch.ExecuteNonQueryAsync(ct);}
                await using(var removeSiblings=new NpgsqlCommand("DELETE FROM householdhub.push_delivery_items i USING householdhub.push_deliveries d,householdhub.task_reminders r WHERE i.delivery_id=d.id AND i.reminder_id=r.id AND d.state='cancelled' AND i.delivery_id IN(SELECT i2.delivery_id FROM householdhub.push_delivery_items i2 JOIN householdhub.task_reminders r2 ON r2.id=i2.reminder_id WHERE r2.occurrence_id=@occurrence) AND r.occurrence_id<>@occurrence",c,tx)){removeSiblings.Parameters.AddWithValue("occurrence",occurrence);await removeSiblings.ExecuteNonQueryAsync(ct);}
            }
            await using(var ev=new NpgsqlCommand("INSERT INTO householdhub.task_occurrence_events(id,occurrence_id,event_type,actor_id,occurred_at) SELECT @id,o.id,@event,@user,CASE WHEN @done THEN o.completed_at ELSE o.reopened_at END FROM householdhub.task_occurrences o WHERE o.id=@occurrence",c,tx)){ev.Parameters.AddWithValue("id",Guid.NewGuid());ev.Parameters.AddWithValue("occurrence",occurrence);ev.Parameters.AddWithValue("event",completed?"completed":"reopened");ev.Parameters.AddWithValue("user",s.UserId);ev.Parameters.AddWithValue("done",completed);await ev.ExecuteNonQueryAsync(ct);}
            if(completed)
            {
                var advanced=false;
                await using(var advance=new NpgsqlCommand("UPDATE householdhub.task_recurrences r SET next_sequence=r.next_sequence+1,updated_at=now() FROM householdhub.task_occurrences o WHERE o.id=@occurrence AND o.task_id=@task AND r.enabled AND o.schedule_version=r.schedule_version AND o.sequence_no=r.next_sequence",c,tx))
                {advance.Parameters.AddWithValue("occurrence",occurrence);advance.Parameters.AddWithValue("task",task);advanced=await advance.ExecuteNonQueryAsync(ct)==1;}
                if(advanced)
                {
                    RecurrenceRule? rule=null;long offset=0,next=0;int version=0;
                    await using(var current=new NpgsqlCommand("SELECT frequency,interval_count,anchor_date,anchor_time,time_zone_id,until_date,schedule_version,sequence_offset,next_sequence FROM householdhub.task_recurrences WHERE task_id=@task AND enabled FOR UPDATE",c,tx))
                    {
                        current.Parameters.AddWithValue("task",task);await using var reader=await current.ExecuteReaderAsync(ct);
                        if(await reader.ReadAsync(ct)){rule=new(reader.GetString(0),reader.GetInt32(1),DateOnly.FromDateTime(reader.GetDateTime(2)),reader.IsDBNull(3)?null:TimeOnly.FromTimeSpan(reader.GetTimeSpan(3)),reader.GetString(4),reader.IsDBNull(5)?null:DateOnly.FromDateTime(reader.GetDateTime(5)));version=reader.GetInt32(6);offset=reader.GetInt64(7);next=reader.GetInt64(8);}
                    }
                    if(rule is not null)
                    {
                        ScheduledOccurrence? following=null;
                        try{following=Recurrence.At(rule,checked(offset+next),TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId));}catch(ArgumentOutOfRangeException){}
                        if(following is null||rule.UntilDate is not null&&following.Date>rule.UntilDate)
                        {
                            await using(var stop=new NpgsqlCommand("UPDATE householdhub.task_recurrences SET enabled=false,updated_at=now() WHERE task_id=@task",c,tx)){stop.Parameters.AddWithValue("task",task);await stop.ExecuteNonQueryAsync(ct);}
                            await using(var clearDue=new NpgsqlCommand("UPDATE householdhub.tasks SET due_at=NULL,updated_at=now() WHERE id=@task",c,tx)){clearDue.Parameters.AddWithValue("task",task);await clearDue.ExecuteNonQueryAsync(ct);}
                        }
                        else await InsertOccurrenceAsync(c,tx,task,version,next,following,rule.TimeZoneId,ct);
                    }
                }
                await using var legacy=new NpgsqlCommand("INSERT INTO householdhub.task_completions(id,task_id,completed_by) SELECT @id,@task,@user WHERE EXISTS(SELECT 1 FROM householdhub.task_occurrences WHERE id=@occurrence AND schedule_version=0) AND NOT EXISTS(SELECT 1 FROM householdhub.task_completions WHERE task_id=@task AND reopened_at IS NULL)",c,tx);
                legacy.Parameters.AddWithValue("id",Guid.NewGuid());legacy.Parameters.AddWithValue("task",task);legacy.Parameters.AddWithValue("user",s.UserId);legacy.Parameters.AddWithValue("occurrence",occurrence);await legacy.ExecuteNonQueryAsync(ct);
                await using(var stopped=new NpgsqlCommand("DELETE FROM householdhub.task_recurrences r WHERE r.task_id=@task AND NOT r.enabled AND NOT EXISTS(SELECT 1 FROM householdhub.task_occurrences o WHERE o.task_id=@task AND o.state='pending' AND o.schedule_version<>0)",c,tx)){stopped.Parameters.AddWithValue("task",task);await stopped.ExecuteNonQueryAsync(ct);}
            }
            else
            {
                await using var legacy=new NpgsqlCommand("UPDATE householdhub.task_completions SET reopened_at=now() WHERE id=(SELECT id FROM householdhub.task_completions WHERE task_id=@task AND reopened_at IS NULL ORDER BY completed_at DESC LIMIT 1) AND EXISTS(SELECT 1 FROM householdhub.task_occurrences WHERE id=@occurrence AND schedule_version=0)",c,tx);
                legacy.Parameters.AddWithValue("task",task);legacy.Parameters.AddWithValue("occurrence",occurrence);await legacy.ExecuteNonQueryAsync(ct);
            }
            await using var sync=new NpgsqlCommand("UPDATE householdhub.tasks t SET completed_at=(SELECT o.completed_at FROM householdhub.task_occurrences o WHERE o.task_id=t.id AND o.state='completed' ORDER BY o.schedule_version DESC,o.sequence_no DESC LIMIT 1),completed_by=(SELECT o.completed_by FROM householdhub.task_occurrences o WHERE o.task_id=t.id AND o.state='completed' ORDER BY o.schedule_version DESC,o.sequence_no DESC LIMIT 1),updated_at=now() WHERE t.id=@task",c,tx);
            sync.Parameters.AddWithValue("task",task);await sync.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);return changed;
    }

    public async Task<IReadOnlyList<TaskOccurrenceSummary>> HistoryAsync(AuthSession s,Guid list,Guid task,CancellationToken ct)
    {await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand($"WITH picked AS (SELECT o.* FROM householdhub.task_occurrences o WHERE o.task_id=@task AND o.state='pending' UNION ALL SELECT recent.* FROM (SELECT o.* FROM householdhub.task_occurrences o WHERE o.task_id=@task AND o.state='completed' ORDER BY o.due_at DESC LIMIT 500) recent) SELECT o.id,o.sequence_no,o.scheduled_local_date,o.scheduled_local_time,o.time_zone_id,o.due_at,o.state,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END,o.completed_at,o.reopened_at FROM picked o JOIN householdhub.tasks t ON t.id=o.task_id LEFT JOIN householdhub.users u ON u.id=o.completed_by WHERE o.task_id=@task AND t.list_id=@list AND {VisibleList} ORDER BY o.due_at DESC",c);q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);await using var r=await q.ExecuteReaderAsync(ct);var rows=new List<TaskOccurrenceSummary>();while(await r.ReadAsync(ct))rows.Add(ReadOccurrence(r));var withEvents=await OccurrenceEventsAsync(c,task,rows,ct);return withEvents;}

    private static async Task<RecurrenceRule?> RecurrenceForAsync(NpgsqlConnection c,Guid task,CancellationToken ct)
    {await using var q=new NpgsqlCommand("SELECT frequency,interval_count,anchor_date,anchor_time,time_zone_id,until_date,enabled FROM householdhub.task_recurrences WHERE task_id=@task",c);q.Parameters.AddWithValue("task",task);await using var r=await q.ExecuteReaderAsync(ct);return await r.ReadAsync(ct)?new(r.GetString(0),r.GetInt32(1),DateOnly.FromDateTime(r.GetDateTime(2)),r.IsDBNull(3)?null:TimeOnly.FromTimeSpan(r.GetTimeSpan(3)),r.GetString(4),r.IsDBNull(5)?null:DateOnly.FromDateTime(r.GetDateTime(5)),r.GetBoolean(6)):null;}
    private static async Task<IReadOnlyList<TaskOccurrenceSummary>> OccurrencesForAsync(NpgsqlConnection c,Guid task,CancellationToken ct)
    {await using var q=new NpgsqlCommand("WITH picked AS (SELECT o.* FROM householdhub.task_occurrences o WHERE o.task_id=@task AND o.state='pending' UNION ALL SELECT recent.* FROM (SELECT o.* FROM householdhub.task_occurrences o WHERE o.task_id=@task AND o.state='completed' ORDER BY o.due_at DESC LIMIT 500) recent) SELECT o.id,o.sequence_no,o.scheduled_local_date,o.scheduled_local_time,o.time_zone_id,o.due_at,o.state,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END,o.completed_at,o.reopened_at FROM picked o LEFT JOIN householdhub.users u ON u.id=o.completed_by WHERE o.task_id=@task ORDER BY o.due_at",c);q.Parameters.AddWithValue("task",task);await using var r=await q.ExecuteReaderAsync(ct);var rows=new List<TaskOccurrenceSummary>();while(await r.ReadAsync(ct))rows.Add(ReadOccurrence(r));return rows;}

    private static async Task<IReadOnlyList<TaskOccurrenceSummary>> OccurrenceEventsAsync(NpgsqlConnection c,Guid task,IReadOnlyList<TaskOccurrenceSummary> occurrences,CancellationToken ct)
    {if(occurrences.Count==0)return occurrences;await using var q=new NpgsqlCommand("SELECT e.occurrence_id,e.event_type,e.occurred_at,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END FROM householdhub.task_occurrence_events e LEFT JOIN householdhub.users u ON u.id=e.actor_id WHERE e.occurrence_id=ANY(@ids) ORDER BY e.occurred_at",c);q.Parameters.AddWithValue("ids",occurrences.Select(o=>o.Id).ToArray());var events=new Dictionary<Guid,List<TaskOccurrenceEventSummary>>();await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct)){var id=r.GetGuid(0);if(!events.TryGetValue(id,out var list))events[id]=list=[];list.Add(new(r.GetString(1),r.GetFieldValue<DateTimeOffset>(2),r.IsDBNull(3)?null:r.GetString(3)));}return occurrences.Select(o=>o with{Events=events.GetValueOrDefault(o.Id,[])}).ToList();}
    private static TaskOccurrenceSummary ReadOccurrence(NpgsqlDataReader r)=>new(r.GetGuid(0),r.GetInt64(1),DateOnly.FromDateTime(r.GetDateTime(2)),r.IsDBNull(3)?null:TimeOnly.FromTimeSpan(r.GetTimeSpan(3)),r.GetString(4),r.GetFieldValue<DateTimeOffset>(5),r.GetString(6),r.IsDBNull(7)?null:r.GetString(7),r.IsDBNull(8)?null:r.GetFieldValue<DateTimeOffset>(8),r.IsDBNull(9)?null:r.GetFieldValue<DateTimeOffset>(9));
    private static async Task<IReadOnlyList<TaskCompletionSummary>> CompletionHistoryAsync(NpgsqlConnection c,Guid task,CancellationToken ct)
    {await using var q=new NpgsqlCommand("SELECT tc.completed_at,tc.reopened_at,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END FROM householdhub.task_completions tc LEFT JOIN householdhub.users u ON u.id=tc.completed_by WHERE tc.task_id=@task ORDER BY tc.completed_at DESC LIMIT 500",c);q.Parameters.AddWithValue("task",task);await using var r=await q.ExecuteReaderAsync(ct);var rows=new List<TaskCompletionSummary>();while(await r.ReadAsync(ct))rows.Add(new(r.GetFieldValue<DateTimeOffset>(0),r.IsDBNull(1)?null:r.GetFieldValue<DateTimeOffset>(1),r.IsDBNull(2)?"Former member":r.GetString(2)));return rows;}
    private static async Task<IReadOnlyList<TaskOccurrenceSummary>> EnsureUpcomingAsync(NpgsqlConnection c,Guid task,CancellationToken ct)
    {
        var rule=await RecurrenceForAsync(c,task,ct);if(rule is not null&&rule.Enabled)
        {
            var zone=TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZoneId);long next=0;long offset=0;
            await using(var q=new NpgsqlCommand("SELECT next_sequence,sequence_offset FROM householdhub.task_recurrences WHERE task_id=@task",c)){q.Parameters.AddWithValue("task",task);await using var reader=await q.ExecuteReaderAsync(ct);if(await reader.ReadAsync(ct)){next=reader.GetInt64(0);offset=reader.GetInt64(1);}}
            var at=Recurrence.At(rule,checked(offset+next),zone);if(rule.UntilDate is null||at.Date<=rule.UntilDate)await using(var ins=new NpgsqlCommand("INSERT INTO householdhub.task_occurrences(id,task_id,schedule_version,sequence_no,scheduled_local_date,scheduled_local_time,time_zone_id,due_at) SELECT @id,@task,schedule_version,@sequence,@date,@time,@zone,@due FROM householdhub.task_recurrences WHERE task_id=@task ON CONFLICT(task_id,schedule_version,sequence_no) DO NOTHING",c)){ins.Parameters.AddWithValue("id",Guid.NewGuid());ins.Parameters.AddWithValue("task",task);ins.Parameters.AddWithValue("sequence",next);ins.Parameters.AddWithValue("date",at.Date);ins.Parameters.AddWithValue("time",(object?)at.Time??DBNull.Value);ins.Parameters.AddWithValue("zone",rule.TimeZoneId);ins.Parameters.AddWithValue("due",at.DueAt);await ins.ExecuteNonQueryAsync(ct);}
        }
        return await OccurrencesForAsync(c,task,ct);
    }
    private static TaskItem ReadTask(NpgsqlDataReader r)=>new(r.GetGuid(0),r.GetGuid(1),r.GetString(2),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:r.GetFieldValue<DateTimeOffset>(5),r.GetInt16(6),r.IsDBNull(7)?null:r.GetGuid(7),r.IsDBNull(8)?null:r.GetString(8),r.GetBoolean(9),r.IsDBNull(10)?null:r.GetFieldValue<DateTimeOffset>(10),null,[],r.FieldCount>11?r.GetInt32(11):0,r.FieldCount>12&&!r.IsDBNull(12)?TimeOnly.FromTimeSpan(r.GetTimeSpan(12)):null);
    public async Task<string?> InviteAsync(Guid admin,string email,CancellationToken ct)
    {
        var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(); var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
        await using var c=await OpenAsync(ct); await using var tx=await c.BeginTransactionAsync(ct);
        await using(var lk=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@e))",c,tx)){lk.Parameters.AddWithValue("e",email.ToUpperInvariant());await lk.ExecuteNonQueryAsync(ct);}
        await using var cleanup=new NpgsqlCommand("DELETE FROM householdhub.task_lists l USING householdhub.users u WHERE l.owner_id=u.id AND NOT l.is_shared AND u.email_normalized=@e AND u.removed_at IS NOT NULL AND u.purge_after<=now(); DELETE FROM householdhub.users WHERE email_normalized=@e AND removed_at IS NOT NULL AND purge_after<=now()",c,tx);cleanup.Parameters.AddWithValue("e",email.ToUpperInvariant());await cleanup.ExecuteNonQueryAsync(ct);
        await using var check=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM householdhub.users WHERE email_normalized=@e) OR EXISTS(SELECT 1 FROM householdhub.invitations WHERE email_normalized=@e AND claimed_at IS NULL AND expires_at>now())",c,tx); check.Parameters.AddWithValue("e",email.ToUpperInvariant()); if((bool)(await check.ExecuteScalarAsync(ct)??false)) return null;
        await using var q=new NpgsqlCommand("INSERT INTO householdhub.invitations(token_hash,email,email_normalized,created_by,expires_at) VALUES(@h,@e,@n,@a,now()+interval '7 days')",c,tx); q.Parameters.AddWithValue("h",hash);q.Parameters.AddWithValue("e",email);q.Parameters.AddWithValue("n",email.ToUpperInvariant());q.Parameters.AddWithValue("a",admin); await q.ExecuteNonQueryAsync(ct); await tx.CommitAsync(ct); return token;
    }
    public async Task<IReadOnlyList<(string Hash,string Email,DateTimeOffset Expires)>> PendingInvitesAsync(CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("SELECT token_hash,email,expires_at FROM householdhub.invitations WHERE claimed_at IS NULL AND expires_at>now() ORDER BY created_at DESC",c);await using var r=await q.ExecuteReaderAsync(ct);var rows=new List<(string,string,DateTimeOffset)>();while(await r.ReadAsync(ct))rows.Add((r.GetString(0),r.GetString(1),r.GetFieldValue<DateTimeOffset>(2)));return rows; }
    public async Task RevokeInviteAsync(string hash,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("DELETE FROM householdhub.invitations WHERE token_hash=@h AND claimed_at IS NULL",c);q.Parameters.AddWithValue("h",hash);await q.ExecuteNonQueryAsync(ct); }
    public async Task<Guid?> ClaimInviteAsync(string token,string passwordHash,CancellationToken ct)
    {
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant(); await using var c=await OpenAsync(ct); await using var tx=await c.BeginTransactionAsync(ct);
        await using var q=new NpgsqlCommand("UPDATE householdhub.invitations SET claimed_at=now() WHERE token_hash=@h AND claimed_at IS NULL AND expires_at>now() AND NOT EXISTS(SELECT 1 FROM householdhub.users WHERE email_normalized=invitations.email_normalized) RETURNING email,email_normalized",c,tx); q.Parameters.AddWithValue("h",hash); await using var r=await q.ExecuteReaderAsync(ct); if(!await r.ReadAsync(ct)) return null; var email=r.GetString(0);var norm=r.GetString(1); await r.CloseAsync(); var id=Guid.NewGuid(); await using var ins=new NpgsqlCommand("INSERT INTO householdhub.users(id,email,email_normalized,password_hash,role) VALUES(@id,@e,@n,@p,'standard')",c,tx);ins.Parameters.AddWithValue("id",id);ins.Parameters.AddWithValue("e",email);ins.Parameters.AddWithValue("n",norm);ins.Parameters.AddWithValue("p",passwordHash);await ins.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);return id;
    }
    public async Task<bool> RemoveAccountAsync(Guid id,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct); await using(var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(728104236)",c,tx))await gate.ExecuteNonQueryAsync(ct); await using var q=new NpgsqlCommand("SELECT role FROM householdhub.users WHERE id=@id AND removed_at IS NULL FOR UPDATE",c,tx);q.Parameters.AddWithValue("id",id);var role=(string?)await q.ExecuteScalarAsync(ct);if(role is null)return false; if(role=="administrator"){await using var n=new NpgsqlCommand("SELECT count(*) FROM householdhub.users WHERE role='administrator' AND removed_at IS NULL",c,tx);if(Convert.ToInt32(await n.ExecuteScalarAsync(ct))<=1)return false;} await using var d=new NpgsqlCommand("UPDATE householdhub.users SET removed_at=now(),purge_after=now()+((SELECT value::int FROM householdhub.settings WHERE key='account_recovery_days')*interval '1 day') WHERE id=@id; DELETE FROM householdhub.sessions WHERE user_id=@id",c,tx);d.Parameters.AddWithValue("id",id);await d.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);return true; }
    public async Task<bool> RestoreAccountAsync(Guid id,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("UPDATE householdhub.users SET removed_at=NULL,purge_after=NULL WHERE id=@id AND removed_at IS NOT NULL AND purge_after>now()",c);q.Parameters.AddWithValue("id",id);return await q.ExecuteNonQueryAsync(ct)==1; }
    public async Task RevokeAllSessionsAsync(Guid id,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("DELETE FROM householdhub.sessions WHERE user_id=@id",c);q.Parameters.AddWithValue("id",id);await q.ExecuteNonQueryAsync(ct); }

    private static bool SecureCookie(HttpContext context) => context.Request.IsHttps || !context.RequestServices.GetRequiredService<IConfiguration>().GetValue("AllowInsecureHttp", false);
    public static void SetCookie(HttpContext context, string token) => context.Response.Cookies.Append(CookieName, token, new CookieOptions { HttpOnly = true, Secure = SecureCookie(context), SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true, MaxAge = TimeSpan.FromHours(12) });
    public static void ClearCookie(HttpContext context) => context.Response.Cookies.Delete(CookieName, new CookieOptions { HttpOnly = true, Secure = SecureCookie(context), SameSite = SameSiteMode.Strict, Path = "/" });
}

public sealed class AccountPurgeService(AuthStore store,ILogger<AccountPurgeService> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(5));
        while(await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await store.PurgeExpiredAccountsAsync(stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
            catch(Exception ex) { logger.LogError(ex,"Expired account cleanup failed."); }
        }
    }
}

public sealed class OccurrenceGenerationService(AuthStore store,ILogger<OccurrenceGenerationService> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(1));
        while(!stoppingToken.IsCancellationRequested)
        {
            try { await store.GenerateOccurrencesAsync(stoppingToken); await store.QueueDueRemindersAsync(stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
            catch(Exception ex) { logger.LogError(ex,"Recurring task occurrence generation failed."); }
            try { await timer.WaitForNextTickAsync(stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
        }
    }
}

public sealed class ReminderPushDeliveryService(AuthStore store,WebPushSender sender,ILogger<ReminderPushDeliveryService> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(1));
        while(!stoppingToken.IsCancellationRequested&&!await store.SchemaReadyAsync(stoppingToken))
        {
            logger.LogInformation("Reminder schema is not ready; delivery will resume after migrations are applied.");
            try{await timer.WaitForNextTickAsync(stoppingToken);}catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){return;}
        }
        try{await store.MarkInterruptedPushAttemptsAsync(stoppingToken);}catch(Exception ex) when(ex is not OperationCanceledException){logger.LogError(ex,"Could not reconcile interrupted push attempts.");}
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if(!await store.SchemaReadyAsync(stoppingToken))
                {
                    logger.LogInformation("Reminder schema is not ready; delivery will resume after migrations are applied.");
                    await timer.WaitForNextTickAsync(stoppingToken);
                    continue;
                }
                if(!sender.IsConfigured){await timer.WaitForNextTickAsync(stoppingToken);continue;}
                await store.PreparePushDeliveriesAsync(stoppingToken);
                for(var processed=0;processed<100;processed++)
                {
                    var delivery=await store.ClaimPushDeliveryAsync(stoppingToken);
                    if(delivery is null)break;
                    var taskUrl=delivery.TaskId is not null&&delivery.ListId is not null?$"/lists/{delivery.ListId}/tasks/{delivery.TaskId}":"/account";
                    var result=await sender.SendGenericAsync(delivery.Id,delivery.Endpoint,delivery.PublicKey,delivery.AuthSecret,delivery.Count,taskUrl,stoppingToken);
                    await store.CompletePushDeliveryAsync(delivery,result,stoppingToken);
                }
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception ex){logger.LogError(ex,"Task reminder push delivery pass failed.");}
            try{await timer.WaitForNextTickAsync(stoppingToken);}
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
        }
    }
}
