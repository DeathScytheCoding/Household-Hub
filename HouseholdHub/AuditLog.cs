using System.Globalization;
using System.Net;
using Npgsql;

public sealed record AuditEntry(long Id, DateTimeOffset OccurredAt, string Event, string? Actor, string? Subject, string Detail, string? Address);

/// <summary>
/// Records sign-in and administrator activity. Entries hold account ids, never passwords, codes, session tokens, or
/// typed email addresses, because people sometimes type a password into the email box.
/// </summary>
public sealed class AuditLog(string? connectionString, ILogger<AuditLog> logger)
{
    public const string SetupCompleted = "setup.completed", SetupCodeFailed = "setup.code_failed", SignedIn = "login.succeeded", SignInFailed = "login.failed", SignedOut = "logout";
    public const string SessionsRevoked = "sessions.revoked", PasswordChanged = "password.changed", PasswordChangeFailed = "password.change_failed";
    public const string InviteCreated = "invite.created", InviteRevoked = "invite.revoked", InviteClaimed = "invite.claimed", InviteFailed = "invite.claim_failed";
    public const string AccountRemoved = "account.removed", AccountRemoveFailed = "account.remove_failed", AccountRestored = "account.restored", AccountPurged = "account.purged";
    public const string RecoveryChanged = "settings.recovery_days", RetentionChanged = "settings.audit_retention_days", AdminDenied = "admin.denied", NtfyChanged = "settings.ntfy", AdminConfirmFailed = "admin.confirm_failed";
    // The database cleanup function keeps at least this many days, whatever the setting says.
    public const int MinRetentionDays = 30, MaxRetentionDays = 3650, PageSize = 50;

    private static readonly Dictionary<string, string> Labels = new()
    {
        [SetupCompleted] = "First administrator created",
        [SetupCodeFailed] = "Wrong setup code tried",
        ["setup.reopened"] = "Administrator recovery run on the server",
        [SignedIn] = "Signed in",
        [SignInFailed] = "Sign-in failed",
        [SignedOut] = "Signed out",
        [SessionsRevoked] = "Signed out all devices",
        [PasswordChanged] = "Password changed",
        [PasswordChangeFailed] = "Password change failed: wrong current password",
        [InviteCreated] = "Invitation created",
        [InviteRevoked] = "Invitation revoked",
        [InviteClaimed] = "Joined with an invitation",
        [InviteFailed] = "Invalid or expired invitation code tried",
        [AccountRemoved] = "Account removed",
        [AccountRemoveFailed] = "Account removal failed: wrong password",
        [AccountRestored] = "Account restored",
        [AccountPurged] = "Removed account deleted after its recovery window",
        [RecoveryChanged] = "Recovery window changed",
        [RetentionChanged] = "Activity log retention changed",
        [NtfyChanged] = "ntfy server changed",
        [AdminConfirmFailed] = "Invitation or restore failed: wrong password",
        [AdminDenied] = "Standard member tried an administrator page"
    };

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

    /// <summary>
    /// Runs after the action is complete, so a failure here is logged instead of reported as a failed action. It ignores
    /// request cancellation so that closing the connection cannot hide an entry.
    /// </summary>
    public async Task WriteAsync(HttpContext context, string name, Guid? actor, Guid? subject = null, string detail = "")
    {
        var address = context.Connection.RemoteIpAddress is { IsIPv4MappedToIPv6: true } mapped ? mapped.MapToIPv4() : context.Connection.RemoteIpAddress;
        logger.LogInformation("Audit: event={Event}, actor={Actor}, subject={Subject}, detail={Detail}, client={Client}", name, actor, subject, detail, address);
        try
        {
            await using var c = await OpenAsync(CancellationToken.None);
            await using var q = new NpgsqlCommand("INSERT INTO householdhub.audit_events(event,actor_id,subject_id,detail,client_address) VALUES(@event,(SELECT id FROM householdhub.users WHERE id=@actor),(SELECT id FROM householdhub.users WHERE id=@subject),@detail,@address)", c);
            q.Parameters.AddWithValue("event", name); q.Parameters.AddWithValue("detail", detail);
            q.Parameters.Add(new("actor", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)actor ?? DBNull.Value });
            q.Parameters.Add(new("subject", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)subject ?? DBNull.Value });
            q.Parameters.Add(new("address", NpgsqlTypes.NpgsqlDbType.Inet) { Value = (object?)address ?? DBNull.Value });
            await q.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (Exception ex) { logger.LogError(ex, "Could not store audit event {Event}.", name); }
    }

    /// <summary>Hides administrator routes from everyone else and records attempts by signed-in members.</summary>
    public async Task<IResult> DenyAdminAsync(HttpContext context, AuthSession? session)
    {
        if (session is not null)
        {
            await WriteAsync(context, AdminDenied, session.UserId);
        }

        return Results.NotFound();
    }

    public async Task<IReadOnlyList<AuditEntry>> RecentAsync(long? before, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = new NpgsqlCommand("SELECT e.id,e.occurred_at,e.event,a.email,s.email,e.detail,host(e.client_address) FROM householdhub.audit_events e LEFT JOIN householdhub.users a ON a.id=e.actor_id LEFT JOIN householdhub.users s ON s.id=e.subject_id WHERE e.id<@before ORDER BY e.id DESC LIMIT @limit", c);
        q.Parameters.AddWithValue("before", before ?? long.MaxValue); q.Parameters.AddWithValue("limit", PageSize + 1);
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<AuditEntry>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(new(r.GetInt64(0), r.GetFieldValue<DateTimeOffset>(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6)));
        }

        return rows;
    }

    public async Task<int> RetentionDaysAsync(CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = new NpgsqlCommand("SELECT value::int FROM householdhub.settings WHERE key='audit_retention_days'", c);
        return Convert.ToInt32(await q.ExecuteScalarAsync(ct) ?? 180, CultureInfo.InvariantCulture);
    }

    public async Task SetRetentionDaysAsync(int days, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = new NpgsqlCommand("INSERT INTO householdhub.settings(key,value) VALUES('audit_retention_days',@days) ON CONFLICT(key) DO UPDATE SET value=EXCLUDED.value", c);
        q.Parameters.AddWithValue("days", days.ToString(CultureInfo.InvariantCulture));
        await q.ExecuteNonQueryAsync(ct);
    }

    public async Task PurgeAsync(CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = new NpgsqlCommand("SELECT householdhub.purge_audit_events()", c);
        await q.ExecuteNonQueryAsync(ct);
    }

    public static string Page(IReadOnlyList<AuditEntry> rows, int retentionDays, AuthSession session, TimeZoneInfo zone, bool saved)
    {
        static string E(string value) => WebUtility.HtmlEncode(value);
        var body = "<p>Sign-ins and administrator actions, newest first.</p>";
        body += rows.Count == 0 ? "<p>No activity to show.</p>" : "<ol class='audit-log'>" + string.Concat(rows.Take(PageSize).Select(row =>
        {
            var who = row.Actor is not null ? E(row.Actor) : row.Event is SignInFailed ? "Unknown address" : row.Event is InviteFailed or SetupCodeFailed ? "Not signed in" : row.Event is AccountPurged or "setup.reopened" ? "System" : "Deleted account";
            var time = TimeZoneInfo.ConvertTime(row.OccurredAt, zone).ToString("MMM d, yyyy, h:mm:ss tt", CultureInfo.InvariantCulture);
            return $"<li><strong>{E(Labels.GetValueOrDefault(row.Event, row.Event))}</strong><span>{who}{(row.Subject is null ? "" : $" · Account: {E(row.Subject)}")}{(row.Detail.Length == 0 ? "" : $" · {E(row.Detail)}")}</span><span>{time}{(row.Address is null ? "" : $" · {E(row.Address)}")}</span></li>";
        })) + "</ol>";
        if (rows.Count > PageSize)
        {
            body += $"<p><a class='button-link secondary' href='/admin/activity?before={rows[PageSize - 1].Id}'>Older activity</a></p>";
        }

        return body + $"<form data-settings id='retention' method='post' action='/admin/activity/retention'><input type='hidden' name='csrf' value='{session.Csrf}'><label>Days to keep activity<input type='number' min='{MinRetentionDays}' max='{MaxRetentionDays}' name='days' value='{retentionDays}' required></label>{SettingsForms.SaveRow("Save", saved)}</form>";
    }
}

public sealed class AuditCleanupService(AuditLog audit, ILogger<AuditCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        try
        {
            do
            {
                try { await audit.PurgeAsync(stoppingToken); }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogError(ex, "Audit log cleanup failed."); }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
