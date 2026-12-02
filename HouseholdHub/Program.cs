using System.Security.Cryptography;
using Npgsql;

if (args.Contains("--healthcheck", StringComparer.Ordinal))
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try
    {
        using var response = await client.GetAsync("http://127.0.0.1:8080/health/ready");
        Environment.ExitCode = response.IsSuccessStatusCode ? 0 : 1;
        return;
    }
    catch
    {
        Environment.ExitCode = 1;
        return;
    }
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

if (builder.Environment.IsProduction())
{
    var connectionString = await GetConnectionStringAsync(builder.Configuration, requirePasswordFile: true, CancellationToken.None);
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException("Production requires a configured database connection string and non-empty DB_PASSWORD_FILE secret.");
}

var app = builder.Build();

app.Use(async (context, next) =>
{
    var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    context.Items["CspNonce"] = nonce;
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] = $"default-src 'none'; style-src 'nonce-{nonce}'; base-uri 'none'; frame-ancestors 'none'";
    await next();
});

app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));

app.MapGet("/health/ready", async (IConfiguration config, CancellationToken cancellationToken) =>
{
    var connectionString = await GetConnectionStringAsync(config, requirePasswordFile: false, cancellationToken);
    if (string.IsNullOrWhiteSpace(connectionString))
        return Results.Json(new { status = "degraded", database = "not configured" }, statusCode: 503);

    try
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync(cancellationToken);
        return Results.Ok(new { status = "ok", database = "connected" });
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        throw;
    }
    catch
    {
        return Results.Json(new { status = "degraded", database = "unavailable" }, statusCode: 503);
    }
});

app.MapGet("/", (HttpContext context) => Results.Content($$"""
    <!doctype html>
    <html lang="en">
    <head>
      <meta charset="utf-8">
      <meta name="viewport" content="width=device-width, initial-scale=1">
      <meta name="theme-color" content="#f5f3ed">
      <title>Household Hub</title>
      <style nonce="{{context.Items["CspNonce"]}}">
        :root { color-scheme: light; font-family: Inter, ui-sans-serif, system-ui, sans-serif; background:#f5f3ed; color:#202820; }
        * { box-sizing:border-box; }
        body { margin:0; min-height:100vh; display:grid; place-items:center; padding:24px; }
        main { width:min(100%, 640px); padding:clamp(28px, 7vw, 56px); background:#fffefa; border:1px solid #e5e2d7; border-radius:24px; box-shadow:0 18px 60px #2633230d; }
        .mark { display:grid; place-items:center; width:48px; height:48px; border-radius:15px; background:#e8efe4; color:#466447; font-size:24px; }
        h1 { margin:28px 0 12px; font-size:clamp(32px, 7vw, 48px); letter-spacing:-.045em; }
        p { color:#626b60; line-height:1.65; font-size:17px; margin:0; }
        .status { display:flex; align-items:center; gap:10px; margin-top:32px; color:#466447; font-size:14px; font-weight:600; }
        .dot { width:9px; height:9px; border-radius:50%; background:#6c9c68; box-shadow:0 0 0 4px #e8efe4; }
        footer { margin-top:40px; color:#92968e; font-size:12px; }
      </style>
    </head>
    <body><main>
      <div class="mark" aria-hidden="true">⌂</div>
      <h1>Welcome to Household Hub</h1>
      <p>Your household’s home base is up and running. This is the foundation—ready for the features you’ll add next.</p>
      <div class="status"><span class="dot" aria-hidden="true"></span>Application is running</div>
      <footer>Household Hub · Self-hosted household management</footer>
    </main></body>
    </html>
    """, "text/html; charset=utf-8"));

app.Run();

static async Task<string?> GetConnectionStringAsync(IConfiguration configuration, bool requirePasswordFile, CancellationToken cancellationToken)
{
    var baseConnection = configuration.GetConnectionString("Default");
    var passwordFile = Environment.GetEnvironmentVariable("DB_PASSWORD_FILE");

    if (requirePasswordFile && string.IsNullOrWhiteSpace(baseConnection))
        throw new InvalidOperationException("Production requires ConnectionStrings:Default to be configured.");
    if (requirePasswordFile && string.IsNullOrWhiteSpace(passwordFile))
        throw new InvalidOperationException("Production requires DB_PASSWORD_FILE to point to the database password secret.");
    if (string.IsNullOrWhiteSpace(passwordFile))
        return baseConnection;
    if (!File.Exists(passwordFile))
    {
        if (requirePasswordFile)
            throw new InvalidOperationException("The configured DB_PASSWORD_FILE does not exist.");
        return baseConnection;
    }

    var password = (await File.ReadAllTextAsync(passwordFile, cancellationToken)).Trim();
    if (string.IsNullOrWhiteSpace(password))
    {
        if (requirePasswordFile)
            throw new InvalidOperationException("The configured DB_PASSWORD_FILE is empty.");
        return baseConnection;
    }
    if (string.IsNullOrWhiteSpace(baseConnection))
        return null;

    var connectionBuilder = new NpgsqlConnectionStringBuilder(baseConnection) { Password = password };
    return connectionBuilder.ConnectionString;
}
