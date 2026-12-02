using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Npgsql;

public sealed record AppUser(Guid Id, string Email, string NormalizedEmail, string Role, string PasswordHash = "");
public sealed record AuthSession(string Token, string TokenHash, string Csrf, string Email, string Role, Guid UserId);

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
            await using var cmd = new NpgsqlCommand("SELECT to_regclass('householdhub.users') IS NOT NULL AND to_regclass('householdhub.sessions') IS NOT NULL", c);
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
    { await using var c=await OpenAsync(ct);await using var q=new NpgsqlCommand("DELETE FROM householdhub.users WHERE removed_at IS NOT NULL AND purge_after<=now()",c);await q.ExecuteNonQueryAsync(ct); }
    public async Task<string?> InviteAsync(Guid admin,string email,CancellationToken ct)
    {
        var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(); var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
        await using var c=await OpenAsync(ct); await using var tx=await c.BeginTransactionAsync(ct);
        await using(var lk=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@e))",c,tx)){lk.Parameters.AddWithValue("e",email.ToUpperInvariant());await lk.ExecuteNonQueryAsync(ct);}
        await using var cleanup=new NpgsqlCommand("DELETE FROM householdhub.users WHERE email_normalized=@e AND removed_at IS NOT NULL AND purge_after<=now()",c,tx);cleanup.Parameters.AddWithValue("e",email.ToUpperInvariant());await cleanup.ExecuteNonQueryAsync(ct);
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
