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
        await using var cmd = new NpgsqlCommand("SELECT id,email,email_normalized,password_hash,role FROM householdhub.users WHERE email_normalized=@email", c);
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
        await using var cmd = new NpgsqlCommand("WITH created AS (INSERT INTO householdhub.sessions(token_hash,user_id,csrf_token,expires_at) SELECT @token,@id,@csrf,now()+interval '12 hours' FROM householdhub.users WHERE id=@id RETURNING user_id) SELECT u.email,u.role FROM created s JOIN householdhub.users u ON u.id=s.user_id", c);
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
        await using var cmd = new NpgsqlCommand("UPDATE householdhub.sessions s SET last_seen_at=now() FROM householdhub.users u WHERE s.token_hash=@token AND s.user_id=u.id AND s.expires_at>now() AND s.last_seen_at>now()-interval '30 minutes' RETURNING s.csrf_token,u.email,u.role,u.id", c);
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

    private static bool SecureCookie(HttpContext context) => context.Request.IsHttps || !context.RequestServices.GetRequiredService<IConfiguration>().GetValue("AllowInsecureHttp", false);
    public static void SetCookie(HttpContext context, string token) => context.Response.Cookies.Append(CookieName, token, new CookieOptions { HttpOnly = true, Secure = SecureCookie(context), SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true, MaxAge = TimeSpan.FromHours(12) });
    public static void ClearCookie(HttpContext context) => context.Response.Cookies.Delete(CookieName, new CookieOptions { HttpOnly = true, Secure = SecureCookie(context), SameSite = SameSiteMode.Strict, Path = "/" });
}
