using System.Security.Cryptography;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;
using System.Threading.RateLimiting;

if (args.Contains("--healthcheck", StringComparer.Ordinal))
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try { using var response = await client.GetAsync("http://127.0.0.1:8080/health/ready"); Environment.ExitCode = response.IsSuccessStatusCode ? 0 : 1; }
    catch { Environment.ExitCode = 1; }
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => { options.AddServerHeader = false; options.Limits.MaxRequestBodySize = 16 * 1024; });
var allowInsecureHttp = builder.Configuration.GetValue("AllowInsecureHttp", false);
var trustedProxies = TrustedProxySettings.Parse(builder.Configuration["TrustedProxyIps"], builder.Configuration["TrustedProxyCidrs"]);
if (builder.Configuration.GetValue("RequireTrustedProxy", builder.Environment.IsProduction()) && !trustedProxies.HasTrustedProxies)
    throw new InvalidOperationException("Production requires TRUSTED_PROXY_IPS or TRUSTED_PROXY_CIDRS to trust forwarded client addresses from the reverse proxy.");
var configuredConnection = await GetConnectionStringAsync(builder.Configuration, builder.Environment.IsProduction(), CancellationToken.None);
builder.Services.AddSingleton(new AuthStore(configuredConnection));
builder.Services.AddHostedService<AccountPurgeService>();
builder.Services.Configure<ForwardedHeadersOptions>(options => trustedProxies.Configure(options));
builder.Services.AddSingleton<Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser>>(_ =>
    new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>(Microsoft.Extensions.Options.Options.Create(
        new Microsoft.AspNetCore.Identity.PasswordHasherOptions { IterationCount = 600_000 })));
builder.Services.AddRateLimiter(options => options.AddPolicy("login", context =>
    RateLimitPartition.GetFixedWindowLimiter(
        (context.Connection.RemoteIpAddress?.ToString() ?? "unknown") + (context.GetEndpoint()?.DisplayName ?? "unmatched-endpoint"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true })));

var app = builder.Build();
app.UseForwardedHeaders();
app.Use(async (context, next) =>
{
    var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    context.Items["CspNonce"] = nonce;
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    // no-referrer makes browser form POSTs send Origin: null, which fails the origin check below.
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    context.Response.Headers["Content-Security-Policy"] = $"default-src 'none'; style-src 'self' 'nonce-{nonce}'; img-src 'self' data:; manifest-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    if (HttpMethods.IsPost(context.Request.Method))
    {
        var origin = context.Request.Headers.Origin.ToString();
        var referer = context.Request.Headers.Referer.ToString();
        var source = Uri.TryCreate(origin, UriKind.Absolute, out var parsedOrigin) ? parsedOrigin : Uri.TryCreate(referer, UriKind.Absolute, out var parsedReferer) ? parsedReferer : null;
        var hostName = context.Request.Host.Host;
        var isLoopbackHost = string.Equals(hostName, "localhost", StringComparison.OrdinalIgnoreCase) ||
            (System.Net.IPAddress.TryParse(hostName, out var requestAddress) && System.Net.IPAddress.IsLoopback(requestAddress));
        var loopbackHttp = builder.Environment.IsProduction() && source?.Scheme == "http" && isLoopbackHost;
        var explicitlyAllowedHttp = allowInsecureHttp && source?.Scheme == "http" && context.Request.Scheme == "http";
        var expectedSchemeMatches = source is not null && (source.Scheme == "https" || (!builder.Environment.IsProduction() && source.Scheme == context.Request.Scheme) || loopbackHttp || explicitlyAllowedHttp);
        if (!expectedSchemeMatches || !string.Equals(source!.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase))
        {
            app.Logger.LogWarning(
                "Rejected POST origin: path={Path}, sourceScheme={SourceScheme}, sourceAuthority={SourceAuthority}, requestScheme={RequestScheme}, requestHost={RequestHost}, originPresent={OriginPresent}, refererPresent={RefererPresent}, fetchSite={FetchSite}, insecureHttpAllowed={InsecureHttpAllowed}",
                context.Request.Path, source?.Scheme, source?.Authority, context.Request.Scheme,
                context.Request.Host.Value, !string.IsNullOrEmpty(origin), !string.IsNullOrEmpty(referer),
                context.Request.Headers["Sec-Fetch-Site"].ToString(), allowInsecureHttp);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    await next();
});
app.UseRateLimiter();

app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
app.MapGet("/health/ready", async (AuthStore store, CancellationToken ct) =>
{
    try { await store.CheckAsync(ct); return Results.Ok(new { status = "ok", database = "connected" }); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
    catch { return Results.Json(new { status = "degraded", database = "unavailable" }, statusCode: 503); }
});
app.MapGet("/app.css", () => Results.File(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "app.css"), "text/css; charset=utf-8"));
app.MapGet("/manifest.webmanifest", () => Results.File(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "manifest.webmanifest"), "application/manifest+json"));
app.MapGet("/icon.svg", () => Results.File(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "icon.svg"), "image/svg+xml"));
app.MapGet("/icon-192.png", () => Results.File(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "icon-192.png"), "image/png"));
app.MapGet("/icon-512.png", () => Results.File(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "icon-512.png"), "image/png"));

app.MapGet("/", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    if (!await store.SchemaReadyAsync(ct)) return Html(ctx, "Setup required", "Authentication schema is not initialized. The operator must run scripts/Initialize-AuthSchema.ps1.");
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    var setup = await store.HasAdministratorAsync(ct);
    if (session is not null) return Results.Redirect("/dashboard");
    return setup ? Html(ctx, "Welcome to Household Hub", "<p>Sign in to continue.</p><p><a href='/login'>Sign in</a></p>") : Html(ctx, "Set up Household Hub", "<p>Create the first administrator account. Setup closes permanently after this account is created.</p><form method='post' action='/setup'><input type='hidden' name='csrf' value='" + AuthStore.SetupCsrf + "'><label>Email <input name='email' type='email' maxlength='254' required></label><label>Password <input name='password' type='password' minlength='15' maxlength='256' required autocomplete='new-password'></label><button>Create administrator</button></form>");
});

app.MapGet("/setup", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    if (!await store.SchemaReadyAsync(ct)) return Html(ctx, "Setup unavailable", "Authentication schema is not initialized.");
    if (await store.HasAdministratorAsync(ct)) return Results.NotFound();
    return Results.Redirect("/");
});

app.MapPost("/setup", async (HttpContext ctx, AuthStore store, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) =>
{
    var form = await ctx.Request.ReadFormAsync(ct);
    if (form["csrf"] != AuthStore.SetupCsrf) return Results.BadRequest("Invalid request.");
    var email = form["email"].ToString().Trim(); var password = form["password"].ToString();
    if (!ValidEmail(email) || password.Length is < 15 or > 256) return Html(ctx, "Setup needs attention", "<p>Enter a valid email and a password with at least 15 characters.</p><p><a href='/'>Try again</a></p>", 400);
    var user = new AppUser(Guid.NewGuid(), email, email.ToUpperInvariant(), "administrator");
    var hash = hasher.HashPassword(user, password);
    if (!await store.CreateFirstAdministratorAsync(user, hash, ct)) return Results.NotFound();
    var session = await store.CreateSessionAsync(user.Id, ct);
    AuthStore.SetCookie(ctx, session.Token);
    return Results.Redirect("/dashboard");
}).RequireRateLimiting("login");

app.MapGet("/login", (HttpContext ctx) => Html(ctx, "Sign in", "<form method='post' action='/login'><input type='hidden' name='csrf' value='" + AuthStore.SetupCsrf + "'><label>Email <input name='email' type='email' maxlength='254' required autocomplete='username'></label><label>Password <input name='password' type='password' maxlength='256' required autocomplete='current-password'></label><button>Sign in</button></form>"));
app.MapGet("/dashboard", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var body = "<section class='welcome'><p class='eyebrow'>YOUR HOUSEHOLD, IN VIEW</p><h2>A calmer place to keep life in order.</h2><p>Household tasks, calendar, and shared notes will appear here as those tools are added.</p><a class='primary' href='/account'>Manage your account</a></section><section class='next'><p class='eyebrow'>ON THE WAY</p><h2>Room for what matters</h2><p>Tasks, calendar events, and household notes are not available yet. Your account and household membership are ready.</p></section>";
    return Html(ctx, "Dashboard", body, nav: "dashboard", session: session);
});
app.MapPost("/login", async (HttpContext ctx, AuthStore store, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) =>
{
    var form = await ctx.Request.ReadFormAsync(ct);
    if (form["csrf"] != AuthStore.SetupCsrf) return Results.BadRequest("Invalid request.");
    var email = form["email"].ToString().Trim(); var password = form["password"].ToString();
    var user = await store.FindUserAsync(email.ToUpperInvariant(), ct);
    var candidate = user ?? AuthStore.DummyUser;
    var result = hasher.VerifyHashedPassword(candidate, user?.PasswordHash ?? AuthStore.DummyHash, password);
    if (user is null || result == Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed) return Html(ctx, "Sign in", "<p>Sign in failed. Check your details and try again.</p><p><a href='/login'>Try again</a></p>", 401);
    var session = await store.CreateSessionAsync(user.Id, ct);
    AuthStore.SetCookie(ctx, session.Token);
    return Results.Redirect("/dashboard");
}).RequireRateLimiting("login");

app.MapGet("/account", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var message = $"<p>Signed in as {System.Net.WebUtility.HtmlEncode(session.Email)} ({System.Net.WebUtility.HtmlEncode(session.Role)}).</p>";
    var forms = "<form method='post' action='/account/password'><input type='hidden' name='csrf' value='" + session.Csrf + "'><h2>Change password</h2><label>Current password <input name='currentPassword' type='password' maxlength='256' required autocomplete='current-password'></label><label>New password <input name='newPassword' type='password' minlength='15' maxlength='256' required autocomplete='new-password'></label><button>Change password and sign out other sessions</button></form><form method='post' action='/logout'><input type='hidden' name='csrf' value='" + session.Csrf + "'><button>Sign out</button></form>";
    if (!HouseholdAuthorization.CanManageHousehold(session)) return Html(ctx, "Account", message + "<p>Standard user access.</p>" + forms + "<form method='post' action='/account/revoke-sessions'><input type='hidden' name='csrf' value='"+session.Csrf+"'><button>Sign out all devices</button></form>", nav: "account", session: session);
    return Html(ctx, "Administrator account", message + "<p>Administrator access.</p><p><a href='/admin/accounts'>Manage household accounts</a></p>" + forms + "<form method='post' action='/account/revoke-sessions'><input type='hidden' name='csrf' value='"+session.Csrf+"'><button>Sign out all devices</button></form>", nav: "account", session: session);
});

app.MapGet("/admin/accounts", async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{
 var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(!HouseholdAuthorization.CanManageHousehold(s))return Results.NotFound();
 await store.PurgeExpiredAccountsAsync(ct);
 var rows=await store.AccountsAsync(ct);var html="<h2>Invite standard member</h2><form method='post' action='/admin/invite'><input type='hidden' name='csrf' value='"+s!.Csrf+"'><label>Email<input name='email' type='email' required maxlength='254'></label><button>Create seven-day invitation</button></form><h2>Pending invitations</h2><ul>";
 foreach(var i in await store.PendingInvitesAsync(ct))html+="<li>"+System.Net.WebUtility.HtmlEncode(i.Email)+" expires "+i.Expires+" <form style='display:inline' method='post' action='/admin/invites/revoke'><input type='hidden' name='csrf' value='"+s.Csrf+"'><input type='hidden' name='hash' value='"+i.Hash+"'><button>Revoke</button></form></li>";
 html+="</ul><h2>Accounts</h2><ul>";
 foreach(var u in rows){html+="<li>"+System.Net.WebUtility.HtmlEncode(u.Email)+" — "+u.Role+(u.Removed is null?" <form style='display:inline' method='post' action='/admin/remove'><input type='hidden' name='csrf' value='"+s.Csrf+"'><input type='hidden' name='id' value='"+u.Id+"'><input name='password' type='password' placeholder='Confirm password' required><label class='check-label'><input type='checkbox' name='confirm' value='yes' required> <span>Remove account</span></label><button>Remove</button></form>":" removed "+u.Removed.Value.UtcDateTime.ToString("u")+"; recovery until "+u.Purge!.Value.UtcDateTime.ToString("u")+" <form style='display:inline' method='post' action='/admin/restore'><input type='hidden' name='csrf' value='"+s.Csrf+"'><input type='hidden' name='id' value='"+u.Id+"'><button>Restore</button></form>")+"</li>";}
 var recoveryDays=await store.RecoveryDaysAsync(ct);
 return Html(ctx,"Household accounts",html+"</ul><p>Recovery window: "+recoveryDays+(recoveryDays==1?" day.":" days.")+"</p><form method='post' action='/admin/recovery-window'><input type='hidden' name='csrf' value='"+s.Csrf+"'><label>Recovery days<input type='number' min='1' max='3650' name='days' value='"+recoveryDays+"' required></label><button>Save recovery window</button></form>", nav: "admin", session: s);
});
app.MapPost("/admin/recovery-window",async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(!HouseholdAuthorization.CanManageHousehold(s))return Results.NotFound();var f=await ctx.Request.ReadFormAsync(ct);if(f["csrf"]!=s!.Csrf||!int.TryParse(f["days"],out var days)||days is <1 or >3650)return Results.BadRequest();await store.SetRecoveryDaysAsync(days,ct);return Results.Redirect("/admin/accounts");});
app.MapPost("/admin/invites/revoke",async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(!HouseholdAuthorization.CanManageHousehold(s))return Results.NotFound();var f=await ctx.Request.ReadFormAsync(ct);var hash=f["hash"].ToString();if(f["csrf"]!=s!.Csrf||hash.Length!=64||!hash.All(Uri.IsHexDigit))return Results.BadRequest();await store.RevokeInviteAsync(hash,ct);return Results.Redirect("/admin/accounts");});
app.MapPost("/admin/invite",async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(!HouseholdAuthorization.CanManageHousehold(s))return Results.NotFound();var f=await ctx.Request.ReadFormAsync(ct);if(f["csrf"]!=s!.Csrf)return Results.BadRequest();var email=f["email"].ToString().Trim();if(!ValidEmail(email))return Results.BadRequest("Invalid email.");var token=await store.InviteAsync(s.UserId,email,ct);return token is null?Html(ctx,"Invitation unavailable","<p>This address already has an account or invitation.</p><a href='/admin/accounts'>Back</a>",409):Html(ctx,"Invitation created","<p>Share this one-time code out of band. It expires in seven days:</p><code>"+token+"</code><p>Enrollment page: <a href='/invite/claim'>/invite/claim</a></p><a href='/admin/accounts'>Back</a>");}).RequireRateLimiting("login");
app.MapGet("/invite/claim",(HttpContext ctx)=>Html(ctx,"Join household","<form method='post'><input type='hidden' name='csrf' value='"+AuthStore.SetupCsrf+"'><label>Invitation code<input name='code' required></label><label>Password<input name='password' type='password' minlength='15' required></label><button>Join</button></form>"));
app.MapPost("/invite/claim",async(HttpContext ctx,AuthStore store,Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher,CancellationToken ct)=>{var f=await ctx.Request.ReadFormAsync(ct);var password=f["password"].ToString();if(f["csrf"]!=AuthStore.SetupCsrf||password.Length is <15 or >256)return Results.BadRequest("Invalid invitation.");var hash=hasher.HashPassword(AuthStore.DummyUser,password);var id=await store.ClaimInviteAsync(f["code"].ToString(),hash,ct);if(id is null)return Results.BadRequest("Invitation is invalid or expired.");var session=await store.CreateSessionAsync(id.Value,ct);AuthStore.SetCookie(ctx,session.Token);return Results.Redirect("/dashboard");}).RequireRateLimiting("login");
app.MapPost("/admin/remove",async(HttpContext ctx,AuthStore store,Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher,CancellationToken ct)=>{var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(!HouseholdAuthorization.CanManageHousehold(s))return Results.NotFound();var f=await ctx.Request.ReadFormAsync(ct);if(f["csrf"]!=s!.Csrf||f["confirm"]!="yes")return Results.BadRequest();var admin=await store.FindUserAsync(s.Email.ToUpperInvariant(),ct);if(admin is null||hasher.VerifyHashedPassword(admin,admin.PasswordHash,f["password"]!)==Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed)return Results.BadRequest("Confirmation failed.");if(!Guid.TryParse(f["id"],out var id)||!await store.RemoveAccountAsync(id,ct))return Results.BadRequest("Account could not be removed.");return Results.Redirect("/admin/accounts");}).RequireRateLimiting("login");
app.MapPost("/admin/restore",async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(!HouseholdAuthorization.CanManageHousehold(s))return Results.NotFound();var f=await ctx.Request.ReadFormAsync(ct);if(f["csrf"]!=s!.Csrf||!Guid.TryParse(f["id"],out var id)||!await store.RestoreAccountAsync(id,ct))return Results.BadRequest();return Results.Redirect("/admin/accounts");});
app.MapPost("/account/revoke-sessions",async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(s is null)return Results.Redirect("/login");var f=await ctx.Request.ReadFormAsync(ct);if(f["csrf"]!=s.Csrf)return Results.BadRequest();await store.RevokeAllSessionsAsync(s.UserId,ct);AuthStore.ClearCookie(ctx);return Results.Redirect("/login");});

app.MapPost("/account/password", async (HttpContext ctx, AuthStore store, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var form = await ctx.Request.ReadFormAsync(ct);
    var csrf = form["csrf"].ToString();
    if (csrf.Length != session.Csrf.Length || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(session.Csrf), System.Text.Encoding.UTF8.GetBytes(csrf))) return Results.BadRequest("Invalid request.");
    var user = await store.FindUserAsync(session.Email.ToUpperInvariant(), ct);
    var currentPassword = form["currentPassword"].ToString(); var newPassword = form["newPassword"].ToString();
    if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword) == Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed)
        return Html(ctx, "Password not changed", "<p>Current password was not accepted.</p><p><a href='/account'>Return to account</a></p>", 400);
    if (newPassword.Length is < 15 or > 256 || newPassword == currentPassword) return Html(ctx, "Password not changed", "<p>Choose a different password with at least 15 characters.</p><p><a href='/account'>Return to account</a></p>", 400);
    var newHash = hasher.HashPassword(user, newPassword);
    await store.UpdatePasswordAndRevokeSessionsAsync(user.Id, newHash, ct);
    var renewed = await store.CreateSessionAsync(user.Id, ct);
    AuthStore.SetCookie(ctx, renewed.Token);
    return Results.Redirect("/account");
}).RequireRateLimiting("login");

app.MapPost("/logout", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    var form = await ctx.Request.ReadFormAsync(ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    if (!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(session.Csrf), System.Text.Encoding.UTF8.GetBytes(form["csrf"].ToString()))) return Results.BadRequest("Invalid request.");
    await store.RevokeSessionAsync(session.TokenHash, ct);
    AuthStore.ClearCookie(ctx);
    return Results.Redirect("/login");
});

app.Run();

static IResult Html(HttpContext context, string title, string body, int status = 200, string? nav = null, AuthSession? session = null)
{
    var safeTitle = System.Net.WebUtility.HtmlEncode(title);
    var nonce = context.Items["CspNonce"];
    var shell = session is null ? "" : $"<a class='skip' href='#main'>Skip to content</a><aside class='sidebar'><a class='brand' href='/dashboard'>HOUSEHOLD<span>HUB</span></a><nav aria-label='Main navigation'>{NavLink("/dashboard", "Dashboard", nav == "dashboard")}{NavLink("/account", "Account", nav == "account")}{(HouseholdAuthorization.CanManageHousehold(session) ? NavLink("/admin/accounts", "Household accounts", nav == "admin") : "")}</nav><div class='side-foot'>A little more in order.</div></aside><header class='mobile-head'><a class='brand' href='/dashboard'>HOUSEHOLD<span>HUB</span></a><a href='/account'>Your account</a></header>";
    var mobileNav = session is null ? "" : $"<nav class='mobile-nav' aria-label='Main navigation'>{NavLink("/dashboard", "Home", nav == "dashboard")}{NavLink("/account", "Account", nav == "account")}{(HouseholdAuthorization.CanManageHousehold(session) ? NavLink("/admin/accounts", "Members", nav == "admin") : "")}</nav>";
    var logout = session is null ? "" : $"<form class='logout' method='post' action='/logout'><input type='hidden' name='csrf' value='{session.Csrf}'><button>Sign out</button></form>";
    var mainClass = session is null ? "public" : "app-main";
    var page = $"<!doctype html><html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width, initial-scale=1, viewport-fit=cover'><meta name='theme-color' content='#183d36'><link rel='manifest' href='/manifest.webmanifest'><link rel='icon' href='/icon.svg' type='image/svg+xml'><link rel='stylesheet' href='/app.css'><title>{safeTitle} · Household Hub</title></head><body>{shell}<div class='{mainClass}'><header class='topbar'><span>HOUSEHOLD HUB <span class='slash'>/</span> {safeTitle}</span>{logout}</header><main id='main' tabindex='-1'><h1>{safeTitle}</h1>{body}</main></div>{mobileNav}</body></html>";
    return Results.Content(page, "text/html; charset=utf-8", statusCode: status);
}

static string NavLink(string href, string label, bool active) => $"<a href='{href}'{(active ? " aria-current='page'" : "")}>{label}</a>";

static bool ValidEmail(string email) => email.Length is > 3 and <= 254 && System.Net.Mail.MailAddress.TryCreate(email, out var parsed) && parsed.Address == email;

static async Task<string?> GetConnectionStringAsync(IConfiguration configuration, bool requirePasswordFile, CancellationToken cancellationToken)
{
    var baseConnection = configuration.GetConnectionString("Default"); var passwordFile = Environment.GetEnvironmentVariable("DB_PASSWORD_FILE");
    if (requirePasswordFile && string.IsNullOrWhiteSpace(baseConnection)) throw new InvalidOperationException("Production requires ConnectionStrings:Default to be configured.");
    if (requirePasswordFile && string.IsNullOrWhiteSpace(passwordFile)) throw new InvalidOperationException("Production requires DB_PASSWORD_FILE to point to the database password secret.");
    if (string.IsNullOrWhiteSpace(passwordFile)) return baseConnection;
    if (!File.Exists(passwordFile)) { if (requirePasswordFile) throw new InvalidOperationException("The configured DB_PASSWORD_FILE does not exist."); return baseConnection; }
    var password = (await File.ReadAllTextAsync(passwordFile, cancellationToken)).Trim();
    if (string.IsNullOrWhiteSpace(password)) { if (requirePasswordFile) throw new InvalidOperationException("The configured DB_PASSWORD_FILE is empty."); return baseConnection; }
    if (string.IsNullOrWhiteSpace(baseConnection)) return null;
    var connectionBuilder = new NpgsqlConnectionStringBuilder(baseConnection) { Password = password };
    return connectionBuilder.ConnectionString;
}
