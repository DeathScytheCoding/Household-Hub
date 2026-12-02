using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Npgsql;

public sealed record AppUser(Guid Id, string Email, string NormalizedEmail, string Role, string PasswordHash = "");
public sealed record AuthSession(string Token, string TokenHash, string Csrf, string Email, string Role, Guid UserId);
public sealed record TaskList(Guid Id, Guid? OwnerId, string Name, string Description, bool IsShared);
public sealed record TaskItem(Guid Id, Guid ListId, string ListName, string Title, string Description, DateTimeOffset? DueAt, int Priority, Guid? AssigneeId, string? AssigneeEmail, bool NotificationsEnabled, DateTimeOffset? CompletedAt);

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
            await using var cmd = new NpgsqlCommand("SELECT to_regclass('householdhub.users') IS NOT NULL AND to_regclass('householdhub.sessions') IS NOT NULL AND to_regclass('householdhub.task_lists') IS NOT NULL", c);
            return (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
        }
        catch (PostgresException) { return false; }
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
    public async Task<bool> CreateTaskAsync(AuthSession s,Guid list,string title,string description,DateTimeOffset? due,int priority,Guid? assignee,bool notifications,CancellationToken ct)
    { await using var c=await OpenAsync(ct); await using var q=new NpgsqlCommand($"INSERT INTO householdhub.tasks(id,list_id,title,description,due_at,priority,assignee_id,notifications_enabled) SELECT @id,@list,@title,@description,@due,@priority,@assignee,@notify WHERE {VisibleList} AND (NOT @hasassignee OR (EXISTS(SELECT 1 FROM householdhub.users WHERE id=@assignee AND removed_at IS NULL) AND EXISTS(SELECT 1 FROM householdhub.task_lists WHERE id=@list AND is_shared)))",c);q.Parameters.AddWithValue("id",Guid.NewGuid());q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);q.Parameters.AddWithValue("title",title);q.Parameters.AddWithValue("description",description);q.Parameters.AddWithValue("due",(object?)due??DBNull.Value);q.Parameters.AddWithValue("priority",priority);q.Parameters.AddWithValue("assignee",(object?)assignee??DBNull.Value);q.Parameters.AddWithValue("notify",notifications);q.Parameters.AddWithValue("hasassignee",assignee.HasValue);return await q.ExecuteNonQueryAsync(ct)==1; }
    public async Task<IReadOnlyList<TaskItem>> ListTasksAsync(AuthSession s,Guid list,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand($"SELECT t.id,t.list_id,l.name,t.title,t.description,t.due_at,t.priority,t.assignee_id,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END,t.notifications_enabled,t.completed_at FROM householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id LEFT JOIN householdhub.users u ON u.id=t.assignee_id WHERE t.list_id=@list AND {VisibleList} ORDER BY t.due_at NULLS LAST,t.created_at DESC",c);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);await using var r=await q.ExecuteReaderAsync(ct);var rows=new List<TaskItem>();while(await r.ReadAsync(ct))rows.Add(ReadTask(r));return rows; }
    public async Task<TaskItem?> TaskAsync(AuthSession s,Guid list,Guid task,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand($"SELECT t.id,t.list_id,l.name,t.title,t.description,t.due_at,t.priority,t.assignee_id,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END,t.notifications_enabled,t.completed_at FROM householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id LEFT JOIN householdhub.users u ON u.id=t.assignee_id WHERE t.id=@task AND t.list_id=@list AND {VisibleList}",c);q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);await using var r=await q.ExecuteReaderAsync(ct);return await r.ReadAsync(ct)?ReadTask(r):null; }
    public async Task<bool> UpdateTaskAsync(AuthSession s,Guid list,Guid task,string title,string description,DateTimeOffset? due,int priority,bool notifications,Guid? assignee,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand($"UPDATE householdhub.tasks t SET title=@title,description=@description,due_at=@due,priority=@priority,notifications_enabled=@notify,assignee_id=@assignee,updated_at=now() WHERE t.id=@task AND t.list_id=@list AND {VisibleList} AND (NOT @hasassignee OR (EXISTS(SELECT 1 FROM householdhub.users WHERE id=@assignee AND removed_at IS NULL) AND EXISTS(SELECT 1 FROM householdhub.task_lists WHERE id=@list AND is_shared)))",c);q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);q.Parameters.AddWithValue("title",title);q.Parameters.AddWithValue("description",description);q.Parameters.AddWithValue("due",(object?)due??DBNull.Value);q.Parameters.AddWithValue("priority",priority);q.Parameters.AddWithValue("notify",notifications);q.Parameters.AddWithValue("assignee",(object?)assignee??DBNull.Value);q.Parameters.AddWithValue("hasassignee",assignee.HasValue);return await q.ExecuteNonQueryAsync(ct)==1; }
    public async Task<IReadOnlyList<TaskItem>> DashboardTasksAsync(AuthSession s,DateOnly today,TimeZoneInfo zone,CancellationToken ct)
    { var end=new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(today.AddDays(1).ToDateTime(TimeOnly.MinValue),zone),TimeSpan.Zero);await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("SELECT t.id,t.list_id,l.name,t.title,t.description,t.due_at,t.priority,t.assignee_id,CASE WHEN u.removed_at IS NULL THEN u.email ELSE 'Former member' END,t.notifications_enabled,t.completed_at FROM householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id LEFT JOIN householdhub.users o ON o.id=l.owner_id LEFT JOIN householdhub.users u ON u.id=t.assignee_id WHERE (l.is_shared OR (l.owner_id=@user AND o.removed_at IS NULL)) AND t.due_at<@end AND t.notifications_enabled AND t.completed_at IS NULL ORDER BY t.due_at,t.priority",c);q.Parameters.AddWithValue("user",s.UserId);q.Parameters.AddWithValue("end",end);await using var r=await q.ExecuteReaderAsync(ct);var rows=new List<TaskItem>();while(await r.ReadAsync(ct))rows.Add(ReadTask(r));return rows; }
    public async Task<bool> SetTaskCompletedAsync(AuthSession s,Guid list,Guid task,bool completed,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);await using var gate=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@task))",c,tx);gate.Parameters.AddWithValue("task",task.ToString());await gate.ExecuteNonQueryAsync(ct);await using var auth=new NpgsqlCommand($"SELECT EXISTS(SELECT 1 FROM householdhub.tasks t WHERE t.id=@task AND t.list_id=@list AND {VisibleList})",c,tx);auth.Parameters.AddWithValue("task",task);auth.Parameters.AddWithValue("list",list);auth.Parameters.AddWithValue("user",s.UserId);if(!(bool)(await auth.ExecuteScalarAsync(ct)??false))return false;if(completed){await using var ins=new NpgsqlCommand("INSERT INTO householdhub.task_completions(id,task_id,completed_by) SELECT @id,@task,@user WHERE NOT EXISTS(SELECT 1 FROM householdhub.task_completions WHERE task_id=@task AND reopened_at IS NULL); UPDATE householdhub.tasks SET completed_at=now(),completed_by=@user WHERE id=@task AND completed_at IS NULL",c,tx);ins.Parameters.AddWithValue("id",Guid.NewGuid());ins.Parameters.AddWithValue("task",task);ins.Parameters.AddWithValue("user",s.UserId);await ins.ExecuteNonQueryAsync(ct);}else{await using var reopen=new NpgsqlCommand("UPDATE householdhub.task_completions SET reopened_at=now() WHERE id=(SELECT id FROM householdhub.task_completions WHERE task_id=@task AND reopened_at IS NULL ORDER BY completed_at DESC LIMIT 1); UPDATE householdhub.tasks SET completed_at=NULL,completed_by=NULL WHERE id=@task",c,tx);reopen.Parameters.AddWithValue("task",task);await reopen.ExecuteNonQueryAsync(ct);}await tx.CommitAsync(ct);return true; }
    public async Task<bool> DeleteTaskAsync(AuthSession s,Guid list,Guid task,CancellationToken ct)
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand($"DELETE FROM householdhub.tasks t WHERE t.id=@task AND t.list_id=@list AND {VisibleList}",c);q.Parameters.AddWithValue("task",task);q.Parameters.AddWithValue("list",list);q.Parameters.AddWithValue("user",s.UserId);return await q.ExecuteNonQueryAsync(ct)==1; }
    private static TaskItem ReadTask(NpgsqlDataReader r)=>new(r.GetGuid(0),r.GetGuid(1),r.GetString(2),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:r.GetFieldValue<DateTimeOffset>(5),r.GetInt16(6),r.IsDBNull(7)?null:r.GetGuid(7),r.IsDBNull(8)?null:r.GetString(8),r.GetBoolean(9),r.IsDBNull(10)?null:r.GetFieldValue<DateTimeOffset>(10));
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
