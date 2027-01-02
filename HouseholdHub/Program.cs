using System.Security.Cryptography;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;
using System.Globalization;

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
{
    throw new InvalidOperationException("Production requires TRUSTED_PROXY_IPS or TRUSTED_PROXY_CIDRS to trust forwarded client addresses from the reverse proxy.");
}

var configuredConnection = await GetConnectionStringAsync(builder.Configuration, builder.Environment.IsProduction(), CancellationToken.None);
builder.Services.AddSingleton(new AuthStore(configuredConnection));
builder.Services.AddSingleton(new KnowledgeStore(configuredConnection));
builder.Services.AddSingleton(new SimpleListStore(configuredConnection));
builder.Services.AddSingleton(new CalendarStore(configuredConnection));
builder.Services.AddSingleton(new RoutineStore(configuredConnection, HouseholdTimeZone(builder.Configuration)));
builder.Services.AddSingleton(new ReminderStore(configuredConnection, HouseholdTimeZone(builder.Configuration)));
builder.Services.AddSingleton(services => new WebPushSender(PushKey.Load(builder.Configuration["PushKeyFile"], services.GetRequiredService<ILogger<WebPushSender>>()), WebPushSender.CreateClient()));
builder.Services.AddSingleton(new NtfySender(WebPushSender.CreateClient()));
var pageFilesPath = builder.Configuration["PageFilesPath"];
if (string.IsNullOrWhiteSpace(pageFilesPath))
{
    if (builder.Environment.IsProduction())
    {
        throw new InvalidOperationException("Production requires PageFilesPath to point to the page files folder.");
    }

    pageFilesPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "page-files");
}
builder.Services.AddSingleton(services => new PageFileStore(configuredConnection, pageFilesPath, services.GetRequiredService<ILogger<PageFileStore>>()));
builder.Services.AddSingleton(services => new AuditLog(configuredConnection, services.GetRequiredService<ILogger<AuditLog>>()));
builder.Services.AddSingleton<SetupCode>();
builder.Services.AddSingleton(new Stylesheet(Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "app.css")));
builder.Services.AddHostedService<AccountPurgeService>();
builder.Services.AddHostedService<AuditCleanupService>();
builder.Services.AddHostedService<OccurrenceGenerationService>();
builder.Services.AddHostedService<ReminderService>();
builder.Services.Configure<ForwardedHeadersOptions>(options => trustedProxies.Configure(options));
builder.Services.AddSingleton<Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser>>(_ =>
    new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>(Microsoft.Extensions.Options.Options.Create(
        new Microsoft.AspNetCore.Identity.PasswordHasherOptions { IterationCount = 600_000 })));
builder.Services.AddRequestLimits();

var app = builder.Build();
app.UseForwardedHeaders();
app.Use((context, next) => { RequestGuards.ApplySecurityHeaders(context); return next(context); });
app.UseSafeErrors(Html);
app.UseRateLimiter();
app.Use(async (context, next) =>
{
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
app.Use(RequestGuards.CheckInput);

app.MapGet("/health/live", () => Results.Ok(new { status = "ok" })).DisableRateLimiting();
app.MapGet("/health/ready", async (AuthStore store, CancellationToken ct) =>
{
    try { await store.CheckAsync(ct); return Results.Ok(new { status = "ok", database = "connected" }); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
    catch { return Results.Json(new { status = "degraded", database = "unavailable" }, statusCode: 503); }
}).DisableRateLimiting();

const string RememberBox = "<label class='check-label'><input type='checkbox' name='remember' value='yes' checked><span>Keep me signed in on this device</span></label>";

var routes = app.MapGroup("").AddEndpointFilter(RequestGuards.KeepErrorMessage);
routes.MapGet("/app.css", (HttpContext ctx, Stylesheet stylesheet) =>
{
    ctx.Response.Headers.CacheControl = stylesheet.CacheControlFor(ctx.Request.Query["v"]);
    return Results.File(stylesheet.FilePath, "text/css; charset=utf-8");
});
routes.MapGet("/manifest.webmanifest", (HttpContext ctx) => StaticFile(ctx, app.Environment.ContentRootPath, "manifest.webmanifest", "application/manifest+json"));
var serviceWorker = ServiceWorkerScript(app.Environment.ContentRootPath);
routes.MapGet("/sw.js", (HttpContext ctx) => { ctx.Response.Headers.CacheControl = "no-cache"; return Results.Text(serviceWorker, "text/javascript; charset=utf-8"); });
routes.MapGet("/icon.svg", (HttpContext ctx) => StaticFile(ctx, app.Environment.ContentRootPath, "icon.svg", "image/svg+xml"));
routes.MapGet("/icon-192.png", (HttpContext ctx) => StaticFile(ctx, app.Environment.ContentRootPath, "icon-192.png", "image/png"));
routes.MapGet("/icon-512.png", (HttpContext ctx) => StaticFile(ctx, app.Environment.ContentRootPath, "icon-512.png", "image/png"));

routes.MapGet("/", async (HttpContext ctx, AuthStore store, SetupCode setupCode, CancellationToken ct) =>
{
    if (!await store.SchemaReadyAsync(ct))
    {
        return Html(ctx, "Setup required", "Authentication schema is not initialized. The operator must run scripts/Initialize-AuthSchema.ps1.");
    }

    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    var setup = await store.HasAdministratorAsync(ct);
    if (session is not null)
    {
        return Results.Redirect("/dashboard");
    }

    if (!setup)
    {
        setupCode.Announce();
    }

    return setup ? Html(ctx, "Welcome to Household Hub", "<p>Sign in to continue.</p><p><a href='/login'>Sign in</a></p>") : Html(ctx, "Set up Household Hub", "<p>Create the first administrator account. Setup closes permanently after this account is created.</p><p>The setup code is in the server log. On the server, run <code>docker compose logs app</code> and look for the newest <strong>Setup code</strong>.</p><form method='post' action='/setup'><input type='hidden' name='csrf' value='" + AuthStore.SetupCsrf + "'><label>Setup code <input name='code' maxlength='40' required autocomplete='off' autocapitalize='characters' spellcheck='false'></label><label>Email <input name='email' type='email' maxlength='254' required></label><label>Password <input name='password' type='password' minlength='12' maxlength='256' required autocomplete='new-password'></label>" + RememberBox + "<button>Create administrator</button></form>");
});

routes.MapGet("/setup", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    if (!await store.SchemaReadyAsync(ct))
    {
        return Html(ctx, "Setup unavailable", "Authentication schema is not initialized.");
    }

    if (await store.HasAdministratorAsync(ct))
    {
        return Results.NotFound();
    }

    return Results.Redirect("/");
});

routes.MapPost("/setup", async (HttpContext ctx, AuthStore store, SetupCode setupCode, AuditLog audit, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) =>
{
    var form = await ctx.Request.ReadFormAsync(ct);
    if (form["csrf"] != AuthStore.SetupCsrf)
    {
        return Results.BadRequest("Invalid request.");
    }

    if (await store.HasAdministratorAsync(ct))
    {
        return Results.NotFound();
    }

    if (!setupCode.Matches(form["code"]))
    {
        await audit.WriteAsync(ctx, AuditLog.SetupCodeFailed, null);
        return Html(ctx, "Setup needs attention", "<p>That setup code was not accepted. Copy the newest one from the server log. It changes when the app restarts.</p><p><a href='/'>Try again</a></p>", 400);
    }
    var email = form["email"].ToString().Trim(); var password = form["password"].ToString();
    var problem = ValidEmail(email) ? PasswordPolicy.Problem(password, email) : "Enter a valid email address.";
    if (problem is not null)
    {
        return Html(ctx, "Setup needs attention", $"<p>{E(problem)}</p><p><a href='/'>Try again</a></p>", 400);
    }

    var user = new AppUser(Guid.NewGuid(), email, email.ToUpperInvariant(), "administrator");
    var hash = hasher.HashPassword(user, password);
    if (!await store.CreateFirstAdministratorAsync(user, hash, ct))
    {
        return Results.NotFound();
    }

    setupCode.Replace();
    await audit.WriteAsync(ctx, AuditLog.SetupCompleted, user.Id);
    var remember = Remember(form);
    var session = await store.CreateSessionAsync(user.Id, remember, ct);
    AuthStore.SetCookie(ctx, session.Token, remember);
    return Results.Redirect("/dashboard");
}).RequireRateLimiting(RequestGuards.SignInPolicy);

routes.MapGet("/login", (HttpContext ctx) => Html(ctx, "Sign in", "<form method='post' action='/login'><input type='hidden' name='csrf' value='" + AuthStore.SetupCsrf + "'>" + (Guid.TryParse(ctx.Request.Query["reminder"], out var reminder) ? $"<input type='hidden' name='reminder' value='{reminder}'>" : "") + "<label>Email <input name='email' type='email' maxlength='254' required autocomplete='username'></label><label>Password <input name='password' type='password' maxlength='256' required autocomplete='current-password'></label>" + RememberBox + "<button>Sign in</button></form>"));
routes.MapGet("/dashboard", async (HttpContext ctx, AuthStore store, CalendarStore calendar, RoutineStore routines, ReminderStore reminders, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var zone = HouseholdTimeZone(app.Configuration);
    var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
    var lists = await store.ListsAsync(session, ct);
    var tasks = await store.DashboardTasksAsync(session, today, zone, ct);
    var sections = "";
    if (tasks.Count > 0)
    {
        sections += "<section class='task-section'><h2>Tasks due</h2><ul class='task-list'>";
        foreach (var task in tasks)
        {
            sections += TaskCard(task, session, zone, referrer: "/dashboard");
        }

        sections += "</ul></section>";
    }

    sections += await NotificationPages.DashboardSectionAsync(reminders, session, zone, ct);
    sections += await CalendarPages.DashboardSectionAsync(calendar, session, zone, today, ct);
    sections += RoutinePages.DashboardSection(await routines.ListAsync(session, ct));
    if (sections.Length == 0)
    {
        sections = "<p class='all-clear'>Nothing due today.</p>";
    }

    var date = $"<p class='today-date'>{today.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)}</p>";
    var taskLists = lists.Where(list => !list.IsSimple).ToList();
    var addTask = taskLists.Count switch
    {
        0 => "<a href='/lists/new'>+ Task</a>",
        1 => $"<a href='/lists/{taskLists[0].Id}/tasks/new'>+ Task</a>",
        // A task belongs to a list, so with several lists the member picks one first.
        _ => "<details><summary>+ Task</summary><ul>" + string.Concat(taskLists.Select(list => $"<li><a href='/lists/{list.Id}/tasks/new'>{E(list.Name)}</a></li>")) + "</ul></details>",
    };
    var quickAdd = $"<nav class='quick-add' aria-label='Add something new'>{addTask}<a href='/calendar/new?date={today:yyyy-MM-dd}'>+ Event</a><a href='/pages/new'>+ Page</a><a href='/routines/new'>+ Routine</a></nav>";
    return Html(ctx, "Dashboard", date + quickAdd + sections, nav: "dashboard", session: session);
});

routes.MapGet("/lists", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var lists = await store.ListsAsync(session, ct);
    var body = "<p><a class='primary' href='/lists/new'>Create a list</a></p>";
    if (lists.Count == 0)
    {
        body += "<section class='next'><h2>No lists yet</h2><p>Create a personal list or share a list with your household.</p></section>";
    }
    else
    {
        body += "<ul class='cards'>";
        foreach (var list in lists)
        {
            body += $"<li><a href='/lists/{list.Id}'><strong>{E(list.Name)}</strong></a><p>{(list.IsSimple ? "Simple list · " : "")}{(list.IsShared ? "Shared with household" : "Personal list")}</p>{(string.IsNullOrEmpty(list.Description) ? "" : $"<p>{E(list.Description)}</p>")}</li>";
        }

        body += "</ul>";
    }
    return Html(ctx, "Lists", body, nav: "lists", session: session);
});

routes.MapGet("/lists/new", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    return Html(ctx, "Create a list", ListForm(session, HouseholdTimeZone(app.Configuration)), nav: "lists", session: session, parents: []);
});

routes.MapGet("/lists/{id:guid}/tasks/new", async (Guid id, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var list = await store.ListAsync(session, id, ct);
    if (list is null || list.IsSimple)
    {
        return Results.NotFound();
    }

    var members = list.IsShared ? await store.ActiveMembersAsync(ct) : [];
    return Html(ctx, "New task", TaskForm(id, session, members, HouseholdTimeZone(app.Configuration)), nav: "lists", session: session, parents: [new(list.Name, $"/lists/{id}")]);
});

routes.MapPost("/lists", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session) || !TryText(form["name"].ToString(), 100, out var name) || !TryOptionalText(form["description"].ToString(), 1000, out var description))
    {
        return Results.BadRequest("Invalid list details.");
    }

    var shared = form["shared"] == "yes";
    await store.CreateListAsync(session, name, description, shared, form["kind"] == "simple", ct);
    return Results.Redirect("/lists");
});

routes.MapGet("/lists/{id:guid}", async (Guid id, HttpContext ctx, AuthStore store, SimpleListStore simpleLists, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var list = await store.ListAsync(session, id, ct);
    if (list is null)
    {
        return Results.NotFound();
    }

    var settingsSaved = SettingsForms.WasSaved(ctx, "list-settings");
    if (list.IsSimple)
    {
        var items = await simpleLists.ItemsAsync(session, id, ct);
        var simpleBody = SimpleListPages.Body(session, list, items, ctx.Request.Query.ContainsKey("added"), ctx.Items["CspNonce"]);
        return Html(ctx, list.Name, simpleBody + ListSettings(session, list, settingsSaved), nav: "lists", session: session, parents: []);
    }

    var zone = HouseholdTimeZone(app.Configuration);
    var tasks = await store.ListTasksAsync(session, id, zone, ct);
    var members = list.IsShared ? await store.ActiveMembersAsync(ct) : [];
    var taskForm = TaskForm(id, session, members, HouseholdTimeZone(app.Configuration));
    var showTaskComposer = ctx.Request.Query.ContainsKey("newTask");
    var body = $"<header class='list-heading'><div><p>{(list.IsShared ? "Shared with household" : "Personal list")}</p>{(string.IsNullOrEmpty(list.Description) ? "" : $"<p>{E(list.Description)}</p>")}</div><div class='list-actions'><a class='button-link mobile-add-task' href='/lists/{id}/tasks/new'>Add task</a><a class='button-link desktop-add-task' href='/lists/{id}?newTask=1'>Add task</a></div></header><div class='list-layout'><section class='list-content' aria-label='Tasks'>";
    if (tasks.Count > 0) { body += "<ul class='task-list'>"; foreach (var task in tasks) { body += TaskCard(task, session, zone, showCompleted: true, editable: true, shared: list.IsShared, members: members); } body += "</ul>"; }
    else
    {
        body += "<p>No tasks yet.</p>";
    }

    body += $"</section><aside id='task-composer' class='task-composer' {(showTaskComposer ? "" : "hidden")}><h2>New task</h2>{taskForm}</aside></div>";
    body += ListSettings(session, list, settingsSaved);
    return Html(ctx, list.Name, body, nav: "lists", session: session, parents: []);
});

routes.MapGet("/lists/{listId:guid}/tasks/{taskId:guid}", async (Guid listId, Guid taskId, HttpContext ctx, AuthStore store, KnowledgeStore knowledge, CalendarStore calendar, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (session is null)
    {
        return Results.Redirect("/login");
    }

    await store.GenerateOccurrencesAsync(ct);
    var task = await store.TaskAsync(session, listId, taskId, ct); if (task is null)
    {
        return Results.NotFound();
    }

    var list = await store.ListAsync(session, listId, ct); if (list is null)
    {
        return Results.NotFound();
    }

    var linkedPages = KnowledgePages.LinkSection("Linked pages", $"/lists/{listId}/tasks/{taskId}/pages", session, list.IsShared, await knowledge.LinkedFromTaskAsync(session, taskId, ct), await knowledge.PickerPagesAsync(session, Guid.Empty, ct));
    var zone = HouseholdTimeZone(app.Configuration); linkedPages += await CalendarPages.TaskSectionAsync(calendar, session, taskId, zone, ct); var body = TaskDetail(task, session, zone, linkedPages);
    return Html(ctx, task.Title, body, nav: "lists", session: session, parents: [new(list.Name, $"/lists/{listId}")]);
});

routes.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/occurrences/{occurrenceId:guid}/complete", async (Guid listId, Guid taskId, Guid occurrenceId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct); if (!ValidCsrf(form, session))
    {
        return Results.BadRequest("Invalid request.");
    }

    if (!await store.SetOccurrenceCompletedAsync(session, listId, taskId, occurrenceId, true, ct))
    {
        return Results.NotFound();
    }

    // A task row says which screen it is on. The task page's own buttons send nothing and stay there.
    var returnTo = form["returnTo"].ToString();
    return Results.Redirect(returnTo == "/dashboard" || returnTo == $"/lists/{listId}" ? returnTo : $"/lists/{listId}/tasks/{taskId}");
});

routes.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/occurrences/{occurrenceId:guid}/reopen", async (Guid listId, Guid taskId, Guid occurrenceId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct); if (!ValidCsrf(form, session))
    {
        return Results.BadRequest("Invalid request.");
    }

    if (!await store.SetOccurrenceCompletedAsync(session, listId, taskId, occurrenceId, false, ct))
    {
        return Results.NotFound();
    }

    return Results.Redirect($"/lists/{listId}/tasks/{taskId}");
});

routes.MapPost("/lists/{id:guid}/tasks", async (Guid id, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session) || !TryText(form["title"].ToString(), 200, out var title) || !TryOptionalText(form["description"].ToString(), 4000, out var description) || !int.TryParse(form["priority"], out var priority) || priority is < 1 or > 3)
    {
        return Results.BadRequest("Invalid task details.");
    }

    DateTimeOffset? dueAt;
    try { dueAt = ParseDue(form["dueDate"].ToString(), form["dueTime"].ToString(), HouseholdTimeZone(app.Configuration)); }
    catch (ArgumentException) { return Results.BadRequest("Invalid due date or time."); }
    var schedule = ParseRecurrence(form, HouseholdTimeZone(app.Configuration), dueAt); if (schedule.Error is not null)
    {
        return Results.BadRequest(schedule.Error);
    }

    Guid? assignee = null;
    if (!string.IsNullOrWhiteSpace(form["assignee"]))
    {
        if (!Guid.TryParse(form["assignee"], out var parsed))
        {
            return Results.BadRequest("Invalid assignee.");
        }

        assignee = parsed;
    }
    if (!ReminderTiming.TryOffset(form["reminderOffset"].ToString(), out var reminderOffset) || !ReminderTiming.TryTime(form["reminderTime"].ToString(), out var reminderTime))
    {
        return Results.BadRequest("Choose a valid reminder time.");
    }

    if (await store.ListAsync(session, id, ct) is { IsSimple: true })
    {
        return Results.NotFound();
    }

    var taskId = await store.CreateTaskAsync(session, id, title, description, dueAt, priority, assignee, form["notifications"] == "yes", reminderOffset, reminderTime, ct);
    if (taskId is null)
    {
        return Results.NotFound();
    }

    if (schedule.Rule is not null && !await store.SetRecurrenceAsync(session, id, taskId.Value, schedule.Rule, ct))
    {
        return Results.BadRequest("Could not save recurrence.");
    }

    if (schedule.Rule is null)
    {
        await store.SeedOneTimeOccurrenceAsync(session, id, taskId.Value, dueAt, HouseholdTimeZone(app.Configuration), ct);
    }

    return Results.Redirect($"/lists/{id}");
});

routes.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/complete", async (Guid listId, Guid taskId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session))
    {
        return Results.BadRequest("Invalid request.");
    }

    if (!await store.SetTaskCompletedAsync(session, listId, taskId, true, ct))
    {
        return Results.NotFound();
    }

    return Results.Redirect(form["returnTo"] == "/dashboard" ? "/dashboard" : $"/lists/{listId}");
});

routes.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/edit", async (Guid listId, Guid taskId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session) || !TryText(form["title"].ToString(), 200, out var title) || !TryOptionalText(form["description"].ToString(), 4000, out var description) || !int.TryParse(form["priority"], out var priority) || priority is < 1 or > 3)
    {
        return Results.BadRequest("Invalid task details.");
    }

    Guid? assignee = null;
    if (!string.IsNullOrWhiteSpace(form["assignee"]))
    {
        if (!Guid.TryParse(form["assignee"], out var parsed))
        {
            return Results.BadRequest("Invalid assignee.");
        }

        assignee = parsed;
    }
    var task = await store.TaskAsync(session, listId, taskId, ct); if (task is null)
    {
        return Results.NotFound();
    }

    var editZone = task.Recurrence is { Enabled: true } ? TimeZoneInfo.FindSystemTimeZoneById(task.Recurrence.TimeZoneId) : HouseholdTimeZone(app.Configuration);
    var scope = task.Recurrence is { Enabled: true } ? form["scheduleScope"].ToString() : "future";
    if (task.Recurrence is { Enabled: true } && scope is not ("occurrence" or "future"))
    {
        return Results.BadRequest("Choose whether the date/time change applies to this occurrence or future occurrences.");
    }

    DateTimeOffset? dueAt;
    try { dueAt = ParseDue(form["dueDate"].ToString(), form["dueTime"].ToString(), editZone); }
    catch (ArgumentException) { return Results.BadRequest("Invalid due date or time."); }
    var dateTimeChanged = dueAt != task.DueAt;
    if (task.Recurrence is { Enabled: true } && scope == "occurrence" && dueAt is null)
    {
        return Results.BadRequest("A recurring occurrence must have a due date.");
    }

    var resetAnchor = task.Recurrence is { Enabled: false } || (task.Recurrence is { Enabled: true } && scope == "future" && dateTimeChanged);
    var schedule = ParseRecurrence(form, editZone, dueAt, task.Recurrence, resetAnchor);
    if (schedule.Error is not null)
    {
        return Results.BadRequest(schedule.Error);
    }

    if (task.Recurrence is { Enabled: true } && scope == "occurrence" && dateTimeChanged && schedule.Rule is not null && !schedule.Rule.Equals(task.Recurrence))
    {
        return Results.BadRequest("To change the recurrence schedule along with the date/time, choose this and future occurrences.");
    }

    if (!ReminderTiming.TryOffset(form["reminderOffset"].ToString(), out var reminderOffset) || !ReminderTiming.TryTime(form["reminderTime"].ToString(), out var reminderTime))
    {
        return Results.BadRequest("Choose a valid reminder time.");
    }

    var updateOneOccurrence = task.Recurrence is { Enabled: true } && scope == "occurrence" && dateTimeChanged;
    if (!await store.UpdateTaskAsync(session, listId, taskId, title, description, dueAt, priority, form["notifications"] == "yes", reminderOffset, reminderTime, assignee, updateOneOccurrence, editZone, ct))
    {
        return Results.NotFound();
    }

    if (task.Recurrence is null && schedule.Rule is not null)
    {
        if (!await store.SetRecurrenceAsync(session, listId, taskId, schedule.Rule, ct))
        {
            return Results.BadRequest("Could not save recurrence.");
        }
    }
    else if (task.Recurrence is not null && schedule.Rule is null && !await store.StopRecurrenceAsync(session, listId, taskId, dueAt, ct))
    {
        return Results.BadRequest("Could not stop recurrence.");
    }
    else if (task.Recurrence is not null && schedule.Rule is not null && !schedule.Rule.Equals(task.Recurrence) && !await store.SetRecurrenceAsync(session, listId, taskId, schedule.Rule, ct, resetAnchor))
    {
        return Results.BadRequest("Could not save recurrence.");
    }
    // A task that stopped repeating keeps its next date, which needs an occurrence to be reminded about.
    if (task.Recurrence is not null && schedule.Rule is null)
    {
        await store.SeedOneTimeOccurrenceAsync(session, listId, taskId, dueAt, editZone, ct);
    }

    return Results.Redirect($"/lists/{listId}");
});

routes.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/reopen", async (Guid listId, Guid taskId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session))
    {
        return Results.BadRequest("Invalid request.");
    }

    if (!await store.SetTaskCompletedAsync(session, listId, taskId, false, ct))
    {
        return Results.NotFound();
    }

    return Results.Redirect($"/lists/{listId}");
});

routes.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/delete", async (Guid listId, Guid taskId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session))
    {
        return Results.BadRequest("Invalid request.");
    }

    if (!await store.DeleteTaskAsync(session, listId, taskId, ct))
    {
        return Results.NotFound();
    }

    return Results.Redirect($"/lists/{listId}");
});

routes.MapPost("/lists/{id:guid}/delete", async (Guid id, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session) || form["confirm"] != "yes")
    {
        return Results.BadRequest("Invalid request.");
    }

    if (!await store.DeleteListAsync(session, id, ct))
    {
        return Results.NotFound();
    }

    return Results.Redirect("/lists");
});

routes.MapPost("/lists/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null)
    {
        return Results.Redirect("/login");
    }

    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session) || !TryText(form["name"].ToString(), 100, out var name) || !TryOptionalText(form["description"].ToString(), 1000, out var description))
    {
        return Results.BadRequest("Invalid list details.");
    }

    if (!await store.UpdateListAsync(session, id, name, description, ct))
    {
        return Results.NotFound();
    }

    return Results.Redirect(SettingsForms.SavedAddress($"/lists/{id}", "list-settings"));
});
routes.MapPost("/login", async (HttpContext ctx, AuthStore store, AuditLog audit, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) =>
{
    var form = await ctx.Request.ReadFormAsync(ct);
    if (form["csrf"] != AuthStore.SetupCsrf)
    {
        return Results.BadRequest("Invalid request.");
    }

    var email = form["email"].ToString().Trim(); var password = form["password"].ToString();
    if (email.Length > 254 || password.Length > 256)
    {
        return Results.BadRequest("Sign in failed. Check your details and try again.");
    }

    var user = await store.FindUserAsync(email.ToUpperInvariant(), ct);
    var candidate = user ?? AuthStore.DummyUser;
    var result = hasher.VerifyHashedPassword(candidate, user?.PasswordHash ?? AuthStore.DummyHash, password);
    if (user is null || result == Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed)
    {
        await audit.WriteAsync(ctx, AuditLog.SignInFailed, user?.Id);
        return Html(ctx, "Sign in", "<p>Sign in failed. Check your details and try again.</p><p><a href='/login" + (Guid.TryParse(form["reminder"], out var pending) ? $"?reminder={pending}" : "") + "'>Try again</a></p>", 401);
    }
    var remember = Remember(form);
    var session = await store.CreateSessionAsync(user.Id, remember, ct);
    await audit.WriteAsync(ctx, AuditLog.SignedIn, user.Id);
    AuthStore.SetCookie(ctx, session.Token, remember);
    // A tapped notification continues to its item after signing in.
    return Results.Redirect(Guid.TryParse(form["reminder"], out var reminder) ? $"/notifications/{reminder}/open" : "/dashboard");
}).RequireRateLimiting(RequestGuards.SignInPolicy);

routes.MapGet("/account", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var message = $"<p>Signed in as {System.Net.WebUtility.HtmlEncode(session.Email)} ({System.Net.WebUtility.HtmlEncode(session.Role)}).</p><p><a href='/notifications'>Notifications and quiet hours</a></p>";
    var forms = "<form method='post' action='/account/password'><input type='hidden' name='csrf' value='" + session.Csrf + "'><h2>Change password</h2><label>Current password <input name='currentPassword' type='password' maxlength='256' required autocomplete='current-password'></label><label>New password <input name='newPassword' type='password' minlength='12' maxlength='256' required autocomplete='new-password'></label><button>Change password and sign out other sessions</button></form><form method='post' action='/logout'><input type='hidden' name='csrf' value='" + session.Csrf + "'><button>Sign out</button></form>";
    if (!HouseholdAuthorization.CanManageHousehold(session))
    {
        return Html(ctx, "Account", message + "<p>Standard user access.</p>" + forms + "<form method='post' action='/account/revoke-sessions'><input type='hidden' name='csrf' value='" + session.Csrf + "'><button>Sign out all devices</button></form>" + OfflinePages.Setting(ctx.Items["CspNonce"]), nav: "account", session: session);
    }

    return Html(ctx, "Administrator account", message + "<p>Administrator access.</p><p><a href='/admin/accounts'>Manage household accounts</a></p>" + forms + "<form method='post' action='/account/revoke-sessions'><input type='hidden' name='csrf' value='" + session.Csrf + "'><button>Sign out all devices</button></form>" + OfflinePages.Setting(ctx.Items["CspNonce"]), nav: "account", session: session);
});

routes.MapGet("/admin/accounts", async (HttpContext ctx, AuthStore store, AuditLog audit, CancellationToken ct) =>
{
    var s = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (!HouseholdAuthorization.CanManageHousehold(s))
    {
        return await audit.DenyAdminAsync(ctx, s);
    }

    await store.PurgeExpiredAccountsAsync(ct);
    var rows = await store.AccountsAsync(ct); var html = "<p><a href='/admin/activity'>View sign-in and administrator activity</a></p><p><a href='/admin/ntfy'>Set up notifications through ntfy</a></p><h2>Invite standard member</h2><form method='post' action='/admin/invite'><input type='hidden' name='csrf' value='" + s!.Csrf + "'><label>Email<input name='email' type='email' required maxlength='254'></label><label>Your password<input name='password' type='password' maxlength='256' required autocomplete='current-password'></label><button>Create seven-day invitation</button></form><h2>Pending invitations</h2><ul>";
    foreach (var i in await store.PendingInvitesAsync(ct))
    {
        html += "<li>" + System.Net.WebUtility.HtmlEncode(i.Email) + " expires " + i.Expires + " <form style='display:inline' method='post' action='/admin/invites/revoke'><input type='hidden' name='csrf' value='" + s.Csrf + "'><input type='hidden' name='hash' value='" + i.Hash + "'><button>Revoke</button></form></li>";
    }

    html += "</ul><h2>Accounts</h2><ul>";
    foreach (var u in rows) { html += "<li>" + System.Net.WebUtility.HtmlEncode(u.Email) + " — " + u.Role + (u.Removed is null ? " <form style='display:inline' method='post' action='/admin/remove'><input type='hidden' name='csrf' value='" + s.Csrf + "'><input type='hidden' name='id' value='" + u.Id + "'><input name='password' type='password' placeholder='Confirm password' required><label class='check-label'><input type='checkbox' name='confirm' value='yes' required> <span>Remove account</span></label><button>Remove</button></form>" : " removed " + u.Removed.Value.UtcDateTime.ToString("u") + "; recovery until " + u.Purge!.Value.UtcDateTime.ToString("u") + " <form style='display:inline' method='post' action='/admin/restore'><input type='hidden' name='csrf' value='" + s.Csrf + "'><input type='hidden' name='id' value='" + u.Id + "'><input name='password' type='password' placeholder='Confirm password' maxlength='256' required autocomplete='current-password'><button>Restore</button></form>") + "</li>"; }
    var recoveryDays = await store.RecoveryDaysAsync(ct);
    return Html(ctx, "Household accounts", html + "</ul><p>Recovery window: " + recoveryDays + (recoveryDays == 1 ? " day." : " days.") + "</p><form data-settings id='recovery' method='post' action='/admin/recovery-window'><input type='hidden' name='csrf' value='" + s.Csrf + "'><label>Recovery days<input type='number' min='1' max='3650' name='days' value='" + recoveryDays + "' required></label>" + SettingsForms.SaveRow("Save recovery window", SettingsForms.WasSaved(ctx, "recovery")) + "</form>", nav: "admin", session: s);
});
routes.MapGet("/admin/activity", async (HttpContext ctx, AuthStore store, AuditLog audit, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (!HouseholdAuthorization.CanManageHousehold(session))
    {
        return await audit.DenyAdminAsync(ctx, session);
    }

    long? before = long.TryParse(ctx.Request.Query["before"], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    return Html(ctx, "Household activity", AuditLog.Page(await audit.RecentAsync(before, ct), await audit.RetentionDaysAsync(ct), session!, HouseholdTimeZone(app.Configuration), SettingsForms.WasSaved(ctx, "retention")), nav: "admin", session: session, parents: []);
});
routes.MapPost("/admin/activity/retention", async (HttpContext ctx, AuthStore store, AuditLog audit, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (!HouseholdAuthorization.CanManageHousehold(session))
    {
        return await audit.DenyAdminAsync(ctx, session);
    }

    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session!))
    {
        return Results.BadRequest("Invalid request.");
    }

    if (!int.TryParse(form["days"], NumberStyles.None, CultureInfo.InvariantCulture, out var days) || days is < AuditLog.MinRetentionDays or > AuditLog.MaxRetentionDays)
    {
        return Results.BadRequest($"Keep activity for {AuditLog.MinRetentionDays} to {AuditLog.MaxRetentionDays} days.");
    }

    var previous = await audit.RetentionDaysAsync(ct);
    await audit.SetRetentionDaysAsync(days, ct);
    if (days != previous)
    {
        await audit.WriteAsync(ctx, AuditLog.RetentionChanged, session!.UserId, detail: $"{previous} to {days} days");
    }

    return Results.Redirect(SettingsForms.SavedAddress("/admin/activity", "retention"));
});
routes.MapPost("/admin/recovery-window", async (HttpContext ctx, AuthStore store, AuditLog audit, CancellationToken ct) => { var s = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (!HouseholdAuthorization.CanManageHousehold(s)) { return await audit.DenyAdminAsync(ctx, s); } var f = await ctx.Request.ReadFormAsync(ct); if (!ValidCsrf(f, s!) || !int.TryParse(f["days"], out var days) || days is < 1 or > 3650) { return Results.BadRequest("Enter a recovery window from 1 to 3650 days."); } var previous = await store.RecoveryDaysAsync(ct); await store.SetRecoveryDaysAsync(days, ct); if (days != previous) { await audit.WriteAsync(ctx, AuditLog.RecoveryChanged, s!.UserId, detail: $"{previous} to {days} days"); } return Results.Redirect(SettingsForms.SavedAddress("/admin/accounts", "recovery")); });
routes.MapPost("/admin/invites/revoke", async (HttpContext ctx, AuthStore store, AuditLog audit, CancellationToken ct) => { var s = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (!HouseholdAuthorization.CanManageHousehold(s)) { return await audit.DenyAdminAsync(ctx, s); } var f = await ctx.Request.ReadFormAsync(ct); var hash = f["hash"].ToString(); if (!ValidCsrf(f, s!) || hash.Length != 64 || !hash.All(Uri.IsHexDigit)) { return Results.BadRequest(); } if (await store.RevokeInviteAsync(hash, ct)) { await audit.WriteAsync(ctx, AuditLog.InviteRevoked, s!.UserId); } return Results.Redirect("/admin/accounts"); });
routes.MapPost("/admin/invite", async (HttpContext ctx, AuthStore store, AuditLog audit, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) => { var s = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (!HouseholdAuthorization.CanManageHousehold(s)) { return await audit.DenyAdminAsync(ctx, s); } var f = await ctx.Request.ReadFormAsync(ct); if (!ValidCsrf(f, s!)) { return Results.BadRequest(); } if (!await ConfirmedPasswordAsync(store, hasher, s!, f["password"].ToString(), ct)) { await audit.WriteAsync(ctx, AuditLog.AdminConfirmFailed, s!.UserId); return Results.BadRequest("Confirmation failed."); } var email = f["email"].ToString().Trim(); if (!ValidEmail(email)) { return Results.BadRequest("Invalid email."); } var token = await store.InviteAsync(s!.UserId, email, ct); if (token is not null) { await audit.WriteAsync(ctx, AuditLog.InviteCreated, s.UserId); } return token is null ? Html(ctx, "Invitation unavailable", "<p>This address already has an account or invitation.</p><a href='/admin/accounts'>Back</a>", 409) : Html(ctx, "Invitation created", "<p>Share this one-time code out of band. It expires in seven days:</p><code>" + token + "</code><p>Enrollment page: <a href='/invite/claim'>/invite/claim</a></p><a href='/admin/accounts'>Back</a>"); }).RequireRateLimiting(RequestGuards.SignInPolicy);
routes.MapGet("/invite/claim", (HttpContext ctx) => Html(ctx, "Join household", "<form method='post'><input type='hidden' name='csrf' value='" + AuthStore.SetupCsrf + "'><label>Invitation code<input name='code' maxlength='64' required autocomplete='off'></label><label>Password<input name='password' type='password' minlength='12' maxlength='256' required autocomplete='new-password'></label>" + RememberBox + "<button>Join</button></form>"));
routes.MapPost("/invite/claim", async (HttpContext ctx, AuthStore store, AuditLog audit, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) => { var f = await ctx.Request.ReadFormAsync(ct); var password = f["password"].ToString(); if (f["csrf"] != AuthStore.SetupCsrf) { return Results.BadRequest("Invalid invitation."); } var code = f["code"].ToString().Trim(); if (code.Length != 64 || !code.All(Uri.IsHexDigit)) { return Results.BadRequest("Invitation is invalid or expired."); } if (PasswordPolicy.Problem(password, await store.InviteEmailAsync(code, ct)) is { } problem) { return Results.BadRequest(problem); } var hash = hasher.HashPassword(AuthStore.DummyUser, password); var id = await store.ClaimInviteAsync(code, hash, ct); if (id is null) { await audit.WriteAsync(ctx, AuditLog.InviteFailed, null); return Results.BadRequest("Invitation is invalid or expired."); } await audit.WriteAsync(ctx, AuditLog.InviteClaimed, id); var remember = Remember(f); var session = await store.CreateSessionAsync(id.Value, remember, ct); AuthStore.SetCookie(ctx, session.Token, remember); return Results.Redirect("/dashboard"); }).RequireRateLimiting(RequestGuards.SignInPolicy);
routes.MapPost("/admin/remove", async (HttpContext ctx, AuthStore store, AuditLog audit, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) => { var s = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (!HouseholdAuthorization.CanManageHousehold(s)) { return await audit.DenyAdminAsync(ctx, s); } var f = await ctx.Request.ReadFormAsync(ct); if (!ValidCsrf(f, s!) || f["confirm"] != "yes") { return Results.BadRequest(); } var admin = await store.FindUserAsync(s!.Email.ToUpperInvariant(), ct); if (admin is null || hasher.VerifyHashedPassword(admin, admin.PasswordHash, f["password"]!) == Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed) { await audit.WriteAsync(ctx, AuditLog.AccountRemoveFailed, s!.UserId); return Results.BadRequest("Confirmation failed."); } if (!Guid.TryParse(f["id"], out var id) || !await store.RemoveAccountAsync(id, ct)) { return Results.BadRequest("Account could not be removed."); } await audit.WriteAsync(ctx, AuditLog.AccountRemoved, s!.UserId, id); return Results.Redirect("/admin/accounts"); }).RequireRateLimiting(RequestGuards.SignInPolicy);
routes.MapPost("/admin/restore", async (HttpContext ctx, AuthStore store, AuditLog audit, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) => { var s = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (!HouseholdAuthorization.CanManageHousehold(s)) { return await audit.DenyAdminAsync(ctx, s); } var f = await ctx.Request.ReadFormAsync(ct); if (!ValidCsrf(f, s!)) { return Results.BadRequest(); } if (!await ConfirmedPasswordAsync(store, hasher, s!, f["password"].ToString(), ct)) { await audit.WriteAsync(ctx, AuditLog.AdminConfirmFailed, s!.UserId); return Results.BadRequest("Confirmation failed."); } if (!Guid.TryParse(f["id"], out var id) || !await store.RestoreAccountAsync(id, ct)) { return Results.BadRequest("Account could not be restored."); } await audit.WriteAsync(ctx, AuditLog.AccountRestored, s!.UserId, id); return Results.Redirect("/admin/accounts"); }).RequireRateLimiting(RequestGuards.SignInPolicy);
routes.MapPost("/account/revoke-sessions", async (HttpContext ctx, AuthStore store, AuditLog audit, CancellationToken ct) => { var s = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct); if (s is null) { return Results.Redirect("/login"); } var f = await ctx.Request.ReadFormAsync(ct); if (!ValidCsrf(f, s)) { return Results.BadRequest(); } await store.RevokeAllSessionsAsync(s.UserId, ct); await audit.WriteAsync(ctx, AuditLog.SessionsRevoked, s.UserId); AuthStore.SignOut(ctx); return Results.Redirect("/login"); });

routes.MapPost("/account/password", async (HttpContext ctx, AuthStore store, AuditLog audit, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var form = await ctx.Request.ReadFormAsync(ct);
    var csrf = form["csrf"].ToString();
    if (csrf.Length != session.Csrf.Length || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(session.Csrf), System.Text.Encoding.UTF8.GetBytes(csrf)))
    {
        return Results.BadRequest("Invalid request.");
    }

    var user = await store.FindUserAsync(session.Email.ToUpperInvariant(), ct);
    var currentPassword = form["currentPassword"].ToString(); var newPassword = form["newPassword"].ToString();
    if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword) == Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed)
    {
        await audit.WriteAsync(ctx, AuditLog.PasswordChangeFailed, session.UserId);
        return Html(ctx, "Password not changed", "<p>Current password was not accepted.</p><p><a href='/account'>Return to account</a></p>", 400);
    }
    var problem = newPassword == currentPassword ? "Choose a password that differs from the current one." : PasswordPolicy.Problem(newPassword, user.Email);
    if (problem is not null)
    {
        return Html(ctx, "Password not changed", $"<p>{E(problem)}</p><p><a href='/account'>Return to account</a></p>", 400);
    }

    var newHash = hasher.HashPassword(user, newPassword);
    await store.UpdatePasswordAndRevokeSessionsAsync(user.Id, newHash, ct);
    await audit.WriteAsync(ctx, AuditLog.PasswordChanged, user.Id);
    var renewed = await store.CreateSessionAsync(user.Id, session.Remembered, ct);
    AuthStore.SetCookie(ctx, renewed.Token, session.Remembered);
    return Results.Redirect("/account");
}).RequireRateLimiting(RequestGuards.SignInPolicy);

routes.MapPost("/logout", async (HttpContext ctx, AuthStore store, AuditLog audit, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    var form = await ctx.Request.ReadFormAsync(ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    if (!ValidCsrf(form, session))
    {
        return Results.BadRequest("Invalid request.");
    }

    await store.RevokeSessionAsync(session.TokenHash, ct);
    await audit.WriteAsync(ctx, AuditLog.SignedOut, session.UserId);
    AuthStore.SignOut(ctx);
    return Results.Redirect("/login");
});

routes.MapSimpleLists(ValidCsrf);
routes.MapOfflinePages(HouseholdTimeZone(app.Configuration));
routes.MapKnowledgePages(Html, ValidCsrf, HouseholdTimeZone(app.Configuration));
routes.MapCalendarPages(Html, ValidCsrf, HouseholdTimeZone(app.Configuration), RecurrenceFields);
routes.MapNotificationPages(Html, ValidCsrf, HouseholdTimeZone(app.Configuration));
routes.MapRoutinePages(Html, ValidCsrf, HouseholdTimeZone(app.Configuration));

app.Run();

static IResult Html(HttpContext context, string title, string body, int status = 200, string? nav = null, AuthSession? session = null, IReadOnlyList<Crumb>? parents = null)
{
    var safeTitle = System.Net.WebUtility.HtmlEncode(title);
    var nonce = context.Items["CspNonce"];
    var shell = session is null ? "" : $"<a class='skip' href='#main'>Skip to content</a><aside class='sidebar'><a class='brand' href='/dashboard'>HOUSEHOLD<span>HUB</span></a><nav aria-label='Main navigation'>{NavLink("/dashboard", "Dashboard", nav == "dashboard")}{NavLink("/lists", "Lists", nav == "lists")}{NavLink("/calendar", "Calendar", nav == "calendar")}{NavLink("/pages", "Pages", nav == "pages")}{NavLink("/routines", "Routines", nav == "routines")}{NavLink("/notifications", "Notifications", nav == "notifications")}{NavLink("/account", "Account", nav == "account")}{(HouseholdAuthorization.CanManageHousehold(session) ? NavLink("/admin/accounts", "Household accounts", nav == "admin") : "")}</nav><div class='side-foot'>A little more in order.</div></aside><header class='mobile-head'><a class='brand' href='/dashboard'>HOUSEHOLD<span>HUB</span></a><a href='/account'>Your account</a></header>";
    // The phone bar holds five items at most. Account is in the phone header, and the account page links to household accounts.
    var mobileNav = session is null ? "" : $"<nav class='mobile-nav' aria-label='Main navigation'>{NavLink("/dashboard", "Home", nav == "dashboard")}{NavLink("/lists", "Lists", nav == "lists")}{NavLink("/calendar", "Calendar", nav == "calendar")}{NavLink("/pages", "Pages", nav == "pages")}{NavLink("/routines", "Routines", nav == "routines")}</nav>";
    var breadcrumbs = session is null ? "" : PageTrail.Breadcrumbs(nav, title, parents);
    var back = session is null ? "" : PageTrail.BackButton(nav, parents);
    var logout = session is null ? "" : $"<form class='logout' method='post' action='/logout'><input type='hidden' name='csrf' value='{session.Csrf}'><button>Sign out</button></form>";
    var mainClass = session is null ? "public" : "app-main";
    // A new version waits until the member asks for it, so a half-filled form is never reloaded.
    var updateBanner = session is null ? "" : "<div id='app-update' class='app-update' role='status' hidden><span>Update available</span><button type='button'>Reload</button></div>";
    var updateScript = session is null ? "" : $"<script nonce='{nonce}'>{UpdateScript}</script><script nonce='{nonce}'>{SettingsForms.Script}</script><script nonce='{nonce}'>{KeepPlace.Script}</script><script nonce='{nonce}'>{KeepPlace.ReturnScript}</script><script nonce='{nonce}'>{OfflinePages.RefreshScript}</script>";
    var offline = session is null ? "" : OfflinePages.Banner(nonce);
    var stylesheet = context.RequestServices.GetRequiredService<Stylesheet>().Href;
    var page = $"<!doctype html><html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width, initial-scale=1, viewport-fit=cover'><meta name='theme-color' content='#183d36'><link rel='manifest' href='/manifest.webmanifest'><link rel='icon' href='/icon.svg' type='image/svg+xml'><link rel='stylesheet' href='{stylesheet}'><title>{safeTitle} · Household Hub</title></head><body>{shell}{updateBanner}<div class='{mainClass}'>{offline}<header class='topbar'>{breadcrumbs}{logout}</header><main id='main' tabindex='-1'{(context.Request.Method == "GET" ? " data-reload='yes'" : "")}>{back}<h1>{safeTitle}</h1>{body}</main></div>{mobileNav}<script nonce='{nonce}'>document.addEventListener('change',function(e){{if(e.target.matches('select[name=recurrence]')){{var field=e.target.closest('fieldset').querySelector('[data-interval-field]');if(field)field.hidden=!e.target.value.startsWith('custom-');}}if(e.target.matches('input[name=notifications]'))e.target.closest('fieldset').querySelector('[data-reminder-fields]').hidden=!e.target.checked;}});</script>{updateScript}</body></html>";
    return Results.Content(page, "text/html; charset=utf-8", statusCode: status);
}

// An icon or the manifest changes rarely, but a browser must still ask whether it did.
static IResult StaticFile(HttpContext context, string contentRoot, string name, string contentType)
{
    context.Response.Headers.CacheControl = "no-cache";
    return Results.File(Path.Combine(contentRoot, "wwwroot", name), contentType);
}

// Ticked by default, so that an installed app rarely asks again. Untick it on a borrowed computer.
static bool Remember(IFormCollection form) => form["remember"] == "yes";

static async Task<bool> ConfirmedPasswordAsync(AuthStore store, Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser> hasher, AuthSession session, string password, CancellationToken ct)
{
    var user = await store.FindUserAsync(session.Email.ToUpperInvariant(), ct);
    return user is not null && password.Length is > 0 and <= PasswordPolicy.MaxLength
        && hasher.VerifyHashedPassword(user, user.PasswordHash, password) != Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed;
}

static string NavLink(string href, string label, bool active) => $"<a href='{href}'{(active ? " aria-current='page'" : "")}>{label}</a>";

static bool ValidCsrf(IFormCollection form, AuthSession session)
{
    var token = form["csrf"].ToString();
    return token.Length == session.Csrf.Length && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(token), System.Text.Encoding.UTF8.GetBytes(session.Csrf));
}

static bool TryText(string input, int max, out string value)
{
    value = input.Trim();
    return value.Length > 0 && value.Length <= max && RequestGuards.IsSingleLine(value);
}

static bool TryOptionalText(string input, int max, out string value)
{
    value = input.Trim();
    return value.Length <= max;
}

// A comment with the build's fingerprint makes each new version of the app a new service worker, which is what shows the update banner.
static string ServiceWorkerScript(string contentRoot)
{
    var script = File.ReadAllText(Path.Combine(contentRoot, "wwwroot", "sw.js"));
    var build = SHA256.HashData([.. typeof(AuthStore).Assembly.ManifestModule.ModuleVersionId.ToByteArray(), .. File.ReadAllBytes(Path.Combine(contentRoot, "wwwroot", "app.css"))]);
    return $"// Build {Convert.ToHexStringLower(build)[..16]}\n{script}";
}

static string E(string value) => System.Net.WebUtility.HtmlEncode(value);

static TimeZoneInfo HouseholdTimeZone(IConfiguration configuration)
{
    var zoneName = configuration["HouseholdTimeZone"] ?? "America/Indianapolis";
    try { return TimeZoneInfo.FindSystemTimeZoneById(zoneName); }
    catch (TimeZoneNotFoundException) when (OperatingSystem.IsWindows() && zoneName == "America/Indianapolis") { return TimeZoneInfo.FindSystemTimeZoneById("US Eastern Standard Time"); }
}

static DateTimeOffset? ParseDue(string dateText, string timeText, TimeZoneInfo zone)
{
    if (string.IsNullOrWhiteSpace(dateText))
    {
        if (!string.IsNullOrWhiteSpace(timeText))
        {
            throw new ArgumentException("A time requires a date.");
        }

        return null;
    }
    if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
    {
        throw new ArgumentException("Invalid date.");
    }
    // A repeating task creates an occurrence for every missed date, so a very old start would flood its history.
    if (date.Year is < 2000 or > 2199)
    {
        throw new ArgumentException("Date is out of range.");
    }

    var time = TimeOnly.MinValue;
    if (!string.IsNullOrWhiteSpace(timeText) && !TimeOnly.TryParseExact(timeText, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
    {
        throw new ArgumentException("Invalid time.");
    }

    var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
    if (zone.IsInvalidTime(local))
    {
        throw new ArgumentException("This time does not exist because of a clock change.");
    }

    if (zone.IsAmbiguousTime(local))
    {
        throw new ArgumentException("This time occurs twice because of a clock change. Choose another time.");
    }

    return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
}

static string ListForm(AuthSession session, TimeZoneInfo zone) => $"<p>Due times use {E(zone.Id)}. Create a personal list or make it available to everyone in the household.</p><form method='post' action='/lists'><input type='hidden' name='csrf' value='{session.Csrf}'><label>Name<input name='name' maxlength='100' required></label><fieldset class='kind-choice'><legend>Kind of list</legend><label class='check-label'><input type='radio' name='kind' value='tasks' checked><span>Tasks, with due dates and reminders</span></label><label class='check-label'><input type='radio' name='kind' value='simple'><span>Simple, such as groceries</span></label></fieldset><label>Description<textarea name='description' maxlength='1000'></textarea></label><label class='check-label'><input type='checkbox' name='shared' value='yes'><span>Share with household</span></label><button>Create list</button></form>";

// The content security policy blocks inline confirm() handlers, so deletion uses a required checkbox, as on pages.
static string ListSettings(AuthSession session, TaskList list, bool saved)
{
    var contents = list.IsSimple ? "items" : "tasks";
    var effect = list.IsShared
        ? $"This removes the list and all its {contents} for everyone in the household."
        : $"This removes your personal list and all its {contents}.";
    return $"<details id='list-settings' class='list-settings'{(saved ? " open" : "")}><summary>Settings</summary>"
        + $"<form data-settings method='post' action='/lists/{list.Id}/edit'><input type='hidden' name='csrf' value='{session.Csrf}'>"
        + $"<label>Name<input name='name' value='{E(list.Name)}' maxlength='100' required></label>"
        + $"<label>Description<textarea name='description' maxlength='1000'>{E(list.Description)}</textarea></label>"
        + $"{SettingsForms.SaveRow("Save", saved)}</form></details>"
        + $"<details class='list-settings'><summary>Delete this list</summary><form method='post' action='/lists/{list.Id}/delete'>"
        + $"<input type='hidden' name='csrf' value='{session.Csrf}'><p>{effect} It cannot be undone.</p>"
        + "<label class='check-label'><input type='checkbox' name='confirm' value='yes' required>"
        + $"<span>Yes, delete this list</span></label><button class='danger'>Delete list and its {contents}</button></form></details>";
}

static string TaskForm(Guid listId, AuthSession session, IReadOnlyList<(Guid Id, string Email)> members, TimeZoneInfo zone) => $"<form method='post' action='/lists/{listId}/tasks'><input type='hidden' name='csrf' value='{session.Csrf}'><label>Title<input name='title' maxlength='200' required autofocus></label><label>Description<textarea name='description' maxlength='4000'></textarea></label><label>Due date<input type='date' name='dueDate'></label><label>Due time<input type='time' name='dueTime'></label>{RecurrenceFields(null, zone)}<label>Priority<select name='priority'><option value='1'>High</option><option value='2' selected>Normal</option><option value='3'>Low</option></select></label>{TaskReminderFields(false, 0, null, members.Count > 0)}{(members.Count > 0 ? $"<label>Assign to<select name='assignee'><option value=''>Unassigned</option>{string.Join("", members.Select(m => $"<option value='{m.Id}'>{E(m.Email)}</option>"))}</select></label>" : "")}<div class='form-actions'><button>Add task</button><a class='button-link secondary' href='/lists/{listId}'>Cancel</a></div></form>";

static string TaskReminderFields(bool on, int offset, TimeOnly? time, bool shared) => $"<fieldset class='recurrence'><legend>Reminder</legend><label class='check-label'><input type='checkbox' name='notifications' value='yes'{(on ? " checked" : "")}><span>Remind about this task when it is due</span></label><div data-reminder-fields{(on ? "" : " hidden")}>{NotificationPages.TimingFields(offset, time, week: false)}{(shared ? "<p>Reminds the assigned member. If nobody is assigned, it reminds whoever added the task.</p>" : "")}</div></fieldset>";

static string RecurrenceFields(RecurrenceRule? rule, TimeZoneInfo zone)
{
    var freq = rule is { Enabled: true } ? rule.Frequency : "none"; var interval = rule?.Interval ?? 1;
    return $"<fieldset class='recurrence'><legend>Repeat</legend><label>Schedule<select name='recurrence'><option value='none' {Sel(freq, "none")}>Does not repeat</option><option value='daily' {Sel(freq, "daily")}>Daily</option><option value='weekly' {Sel(freq, "weekly")}>Weekly</option><option value='monthly' {Sel(freq, "monthly")}>Monthly</option><option value='yearly' {Sel(freq, "yearly")}>Yearly</option><option value='custom-days' {Sel(freq, "custom-days")}>Every N days</option><option value='custom-weeks' {Sel(freq, "custom-weeks")}>Every N weeks</option><option value='custom-months' {Sel(freq, "custom-months")}>Every N months</option><option value='custom-years' {Sel(freq, "custom-years")}>Every N years</option></select></label><label data-interval-field{(freq.StartsWith("custom-") ? "" : " hidden")}>Interval<input name='interval' type='number' min='1' max='999' value='{interval}'></label><label>Stop after (optional)<input name='untilDate' type='date' value='{(rule?.UntilDate is null ? "" : rule.UntilDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}'></label><p>Uses {E(zone.Id)} calendar time. Monthly dates clamp to that month’s last day.</p></fieldset>";
}
static string Sel(string value, string option) => value == option ? "selected" : "";
static (RecurrenceRule? Rule, string? Error) ParseRecurrence(IFormCollection form, TimeZoneInfo zone, DateTimeOffset? due, RecurrenceRule? previous = null, bool resetAnchor = false)
{
    if (previous is { Enabled: false })
    {
        previous = null;
    }

    var frequency = form["recurrence"].ToString(); if (string.IsNullOrEmpty(frequency))
    {
        frequency = previous is null ? "none" : previous.Frequency;
    }

    if (frequency == "none")
    {
        return (null, null);
    }

    var interval = 1; if (frequency.StartsWith("custom-") && !int.TryParse(form["interval"], NumberStyles.None, CultureInfo.InvariantCulture, out interval))
    {
        return (null, "Enter a valid repeat interval.");
    }

    DateOnly? anchor = null; if (previous is not null && !resetAnchor)
    {
        anchor = previous.AnchorDate;
    }
    else if (due is not null)
    {
        anchor = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(due.Value, zone).DateTime);
    }

    TimeOnly? time = null; if (previous is not null && !resetAnchor) { time = previous.AnchorTime; } else if (due is not null) { var dt = TimeZoneInfo.ConvertTime(due.Value, zone).DateTime; var tm = TimeOnly.FromDateTime(dt); time = tm == TimeOnly.MinValue ? null : tm; }
    DateOnly? until = null; var raw = form["untilDate"].ToString(); if (raw.Length > 0) { if (!DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) { return (null, "Invalid recurrence end date."); } until = d; }
    else if (previous is not null && !form.ContainsKey("untilDate"))
    {
        until = previous.UntilDate;
    }

    var error = Recurrence.Validate(frequency, interval, anchor, time, until); if (error.Length > 0)
    {
        return (null, error);
    }

    return (new RecurrenceRule(frequency, interval, anchor!.Value, time, zone.Id, until), null);
}

static string TaskDetail(TaskItem task, AuthSession session, TimeZoneInfo displayZone, string linkedPages)
{
    var body = $"<section class='task-detail'><p>{(task.Description.Length == 0 ? "" : E(task.Description))}</p><p>{PriorityBadge(task.Priority)}{(task.AssigneeEmail is null ? "" : $" · Assigned to {E(task.AssigneeEmail)}")}</p><p>Schedule: {(task.Recurrence is null ? E(Recurrence.Describe(null)) : task.Recurrence.Enabled ? E(Recurrence.Describe(task.Recurrence)) : "Stopped")}{(task.Recurrence is null ? "" : $" · {E(task.Recurrence.TimeZoneId)}")}</p>{(task.NotificationsEnabled ? $"<p>Reminder: {E(ReminderTiming.Describe(task.ReminderOffset, task.Occurrences.Where(o => o.State == "pending").OrderBy(o => o.DueAt).FirstOrDefault()?.ScheduledTime is not null, task.ReminderTime))}</p>" : "")}{linkedPages}";
    var now = DateTimeOffset.UtcNow; var outstanding = task.Occurrences.Where(o => o.State == "pending" && o.LateAfter <= now).OrderBy(o => o.DueAt).ToList();
    var nextToComplete = task.Occurrences.Where(o => o.State == "pending").OrderBy(o => o.DueAt).FirstOrDefault();
    if (outstanding.Count > 0)
    {
        body += $"<p class='overdue'>Missed {Plural(outstanding.Count, "time")} · {E(outstanding[0].ScheduledTime is null ? DaysLate(outstanding[0], now) : Overdue(outstanding[0].DueAt, now, displayZone))} ago</p>";
    }

    if (task.Occurrences.Count > 0)
    {
        body += "<h3>Occurrence history</h3><ol class='occurrence-history'>";
        foreach (var occurrence in task.Occurrences.OrderByDescending(o => o.DueAt))
        {
            var local = TimeZoneInfo.ConvertTime(occurrence.DueAt, TimeZoneInfo.FindSystemTimeZoneById(occurrence.TimeZoneId)); var late = occurrence.CompletedAt is not null && occurrence.CompletedAt > occurrence.LateAfter;
            var action = occurrence.State == "completed" ? $"<form method='post' action='/lists/{task.ListId}/tasks/{task.Id}/occurrences/{occurrence.Id}/reopen'><input type='hidden' name='csrf' value='{session.Csrf}'><button>Reopen this occurrence</button></form>" : nextToComplete?.Id == occurrence.Id ? $"<form method='post' action='/lists/{task.ListId}/tasks/{task.Id}/occurrences/{occurrence.Id}/complete'><input type='hidden' name='csrf' value='{session.Csrf}'><button>Complete this occurrence</button></form>" : "<span>Pending</span>";
            var events = string.Join(" · ", occurrence.Events.OrderBy(e => e.OccurredAt).Select(e => $"{(e.EventType == "completed" ? "Completed" : "Reopened")} {TimeZoneInfo.ConvertTime(e.OccurredAt, displayZone).ToString("g", CultureInfo.InvariantCulture)}{(e.EventType == "completed" ? $" by {E(e.Actor ?? "Former member")}" : "")}"));
            body += $"<li class='{(occurrence.State == "pending" && occurrence.LateAfter <= now ? "overdue" : "")}'><strong>{E(occurrence.ScheduledDate.ToString("ddd, MMM d yyyy", CultureInfo.InvariantCulture))}{(occurrence.ScheduledTime is null ? "" : $" · {E(occurrence.ScheduledTime.Value.ToString("h:mm tt", CultureInfo.InvariantCulture))}")}</strong><p>{(occurrence.ScheduledTime is null ? "" : $"Due in {E(occurrence.TimeZoneId)} · {E(local.ToString("g", CultureInfo.InvariantCulture))} · ")}{(occurrence.State == "completed" ? $"Completed {TimeZoneInfo.ConvertTime(occurrence.CompletedAt!.Value, displayZone).ToString("g", CultureInfo.InvariantCulture)} by {E(occurrence.CompletedBy ?? "Former member")}{(late ? " · Late" : "")}" : "Pending")}</p>{(events.Length == 0 ? "" : $"<p>{events}</p>")}{action}</li>";
        }
        body += "</ol>";
    }
    else if (task.DueAt is not null)
    {
        var due = TimeZoneInfo.ConvertTime(task.DueAt.Value, displayZone);
        body += $"<p>Due {E(due.ToString(due.TimeOfDay == TimeSpan.Zero ? "d" : "g", CultureInfo.InvariantCulture))}</p>";
    }

    var priorCompletions = task.Completions.Where(c => !task.Occurrences.Any(o => o.CompletedAt == c.CompletedAt && o.CompletedBy == c.CompletedBy)).ToList();
    if (priorCompletions.Count > 0) { body += "<h3>Completion history</h3><ol class='occurrence-history'>"; foreach (var completion in priorCompletions) { body += $"<li><strong>Completed {TimeZoneInfo.ConvertTime(completion.CompletedAt, displayZone).ToString("g", CultureInfo.InvariantCulture)}</strong><p>By {E(completion.CompletedBy)}{(completion.ReopenedAt is null ? "" : $" · Reopened {TimeZoneInfo.ConvertTime(completion.ReopenedAt.Value, displayZone).ToString("g", CultureInfo.InvariantCulture)}")}</p></li>"; } body += "</ol>"; }
    return body += "</section>";
}

static string Plural(int count, string unit) => $"{count} {unit}{(count == 1 ? "" : "s")}";

static string Overdue(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone)
{ var elapsed = to - from; if (elapsed.TotalDays >= 1) { return Plural((int)elapsed.TotalDays, "day"); } if (elapsed.TotalHours >= 1) { return Plural((int)elapsed.TotalHours, "hour"); } return Plural(Math.Max(1, (int)elapsed.TotalMinutes), "minute"); }

static string DaysLate(TaskOccurrenceSummary occurrence, DateTimeOffset now)
{
    var today = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(occurrence.TimeZoneId)).Date;
    return Plural(DateOnly.FromDateTime(today).DayNumber - occurrence.ScheduledDate.DayNumber, "day");
}

static string TaskCard(TaskItem task, AuthSession session, TimeZoneInfo zone, bool showCompleted = false, string? referrer = null, bool editable = false, bool shared = false, IReadOnlyList<(Guid Id, string Email)>? members = null)
{
    var now = DateTimeOffset.UtcNow; var pending = task.Occurrences.Where(o => o.State == "pending").OrderBy(o => o.DueAt).ToList(); var overdue = pending.Where(o => o.LateAfter <= now).ToList(); var completed = task.Recurrence is null ? task.CompletedAt is not null : pending.Count == 0;
    var form = task.Recurrence is not null
        ? pending.Count == 0 ? "" : $"<form method='post' data-keep-place action='/lists/{task.ListId}/tasks/{task.Id}/occurrences/{pending[0].Id}/complete'><input type='hidden' name='csrf' value='{session.Csrf}'><input type='hidden' name='returnTo' value='{referrer ?? $"/lists/{task.ListId}"}'><button>Complete</button></form>"
        : completed
        ? $"<form method='post' data-keep-place action='/lists/{task.ListId}/tasks/{task.Id}/reopen'><input type='hidden' name='csrf' value='{session.Csrf}'><button>Reopen</button></form>"
        : $"<form method='post' data-keep-place action='/lists/{task.ListId}/tasks/{task.Id}/complete' class='inline'><input type='hidden' name='csrf' value='{session.Csrf}'><input type='hidden' name='returnTo' value='{referrer ?? $"/lists/{task.ListId}"}'><button>Complete</button></form>";
    if (!showCompleted && completed)
    {
        return "";
    }

    var editZone = task.Recurrence is { Enabled: true } ? TimeZoneInfo.FindSystemTimeZoneById(task.Recurrence.TimeZoneId) : zone;
    var scopeFields = task.Recurrence is { Enabled: true } ? "<fieldset class='recurrence'><legend>Apply date/time change to</legend><label class='check-label'><input type='radio' name='scheduleScope' value='occurrence' checked><span>This occurrence only</span></label><label class='check-label'><input type='radio' name='scheduleScope' value='future'><span>This and future occurrences</span></label></fieldset>" : "";
    var edit = editable ? $"<details class='task-edit'><summary class='secondary-button'>Edit</summary><form method='post' action='/lists/{task.ListId}/tasks/{task.Id}/edit'><input type='hidden' name='csrf' value='{session.Csrf}'><label>Title<input name='title' value='{E(task.Title)}' maxlength='200' required></label><label>Description<textarea name='description' maxlength='4000'>{E(task.Description)}</textarea></label><label>Due date<input type='date' name='dueDate' value='{(task.DueAt is null ? "" : TimeZoneInfo.ConvertTime(task.DueAt.Value, editZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}'></label><label>Due time<input type='time' name='dueTime' value='{(task.DueAt is null || TimeZoneInfo.ConvertTime(task.DueAt.Value, editZone).TimeOfDay == TimeSpan.Zero ? "" : TimeZoneInfo.ConvertTime(task.DueAt.Value, editZone).ToString("HH:mm", CultureInfo.InvariantCulture))}'></label>{scopeFields}{RecurrenceFields(task.Recurrence, editZone)}<label>Priority<select name='priority'><option value='1' {(task.Priority == 1 ? "selected" : "")}>High</option><option value='2' {(task.Priority == 2 ? "selected" : "")}>Normal</option><option value='3' {(task.Priority == 3 ? "selected" : "")}>Low</option></select></label>{TaskReminderFields(task.NotificationsEnabled, task.ReminderOffset, task.ReminderTime, shared)}{(shared ? $"<label>Assign to<select name='assignee'><option value=''>Unassigned</option>{string.Join("", (members ?? []).Select(m => $"<option value='{m.Id}' {(task.AssigneeId == m.Id ? "selected" : "")}>{E(m.Email)}</option>"))}</select></label>" : "")}<button>Save task</button></form></details>" : "";
    var displayDue = task.Recurrence is null ? task.DueAt : pending.FirstOrDefault()?.DueAt ?? task.DueAt;
    // Midnight means that the task has a date and no time.
    var local = displayDue is { } moment ? TimeZoneInfo.ConvertTime(moment, pending.Count > 0 ? TimeZoneInfo.FindSystemTimeZoneById(pending[0].TimeZoneId) : zone) : (DateTimeOffset?)null;
    var today = local is null ? default : TimeZoneInfo.ConvertTime(now, pending.Count > 0 ? TimeZoneInfo.FindSystemTimeZoneById(pending[0].TimeZoneId) : zone).Date;
    var date = local is not { } day ? "No due date" : !completed && day.Date == today ? "Due today" : E(day.ToString("ddd, MMM d", CultureInfo.InvariantCulture));
    var time = local is not { } at || at.TimeOfDay == TimeSpan.Zero ? "" : E(at.ToString("h:mm tt", CultureInfo.InvariantCulture));
    var count = overdue.Count;
    // A date without a time is counted in days, because it was never due at a particular hour.
    var late = count == 0 ? "" : overdue[0].ScheduledTime is null ? DaysLate(overdue[0], now) : Overdue(overdue[0].DueAt, now, zone);
    var overdueDisplay = count > 0 ? $"<p class='overdue' aria-label='Overdue'>Missed {Plural(count, "time")} · {late} ago</p>" : "";
    var recurrence = task.Recurrence is null ? "" : $"<p>{(task.Recurrence.Enabled ? E(Recurrence.Describe(task.Recurrence)) : "Recurrence stopped")}{(pending.Count > 0 && pending[0].DueAt > now ? $" · Next {TimeZoneInfo.ConvertTime(pending[0].DueAt, zone).ToString("ddd, MMM d", CultureInfo.InvariantCulture)}" : "")}</p>";
    return $"<li class='task-row {(completed ? "completed" : "")} {(count > 0 ? "overdue-row" : "")}'><div class='task-summary'><strong><a href='/lists/{task.ListId}/tasks/{task.Id}'>{E(task.Title)}</a></strong><p class='task-date'>{date}</p><p class='task-time-line'>{(time.Length == 0 ? "" : $"<span class='task-time'>{time}</span> · ")}{PriorityBadge(task.Priority)}{(task.AssigneeEmail is null ? "" : $" · {E(task.AssigneeEmail)}")}</p>{recurrence}{overdueDisplay}{(task.Description.Length == 0 ? "" : $"<p>{E(task.Description)}</p>")}{(completed ? $"<p>Completed {TimeZoneInfo.ConvertTime(task.CompletedAt!.Value, zone).ToString("g", CultureInfo.InvariantCulture)}</p>" : "")}</div><div class='task-actions'>{form}{edit}</div></li>";
}

static string PriorityBadge(int priority) => priority switch
{
    1 => "<span class='priority-badge priority-high' aria-label='Priority: High'>High</span>",
    2 => "<span class='priority-badge priority-normal' aria-label='Priority: Normal'>Normal</span>",
    _ => "<span class='priority-badge priority-low' aria-label='Priority: Low'>Low</span>"
};

static bool ValidEmail(string email) => email.Length is > 3 and <= 254 && System.Net.Mail.MailAddress.TryCreate(email, out var parsed) && parsed.Address == email;

static async Task<string?> GetConnectionStringAsync(IConfiguration configuration, bool requirePasswordFile, CancellationToken cancellationToken)
{
    var baseConnection = configuration.GetConnectionString("Default"); var passwordFile = Environment.GetEnvironmentVariable("DB_PASSWORD_FILE");
    if (requirePasswordFile && string.IsNullOrWhiteSpace(baseConnection))
    {
        throw new InvalidOperationException("Production requires ConnectionStrings:Default to be configured.");
    }

    if (requirePasswordFile && string.IsNullOrWhiteSpace(passwordFile))
    {
        throw new InvalidOperationException("Production requires DB_PASSWORD_FILE to point to the database password secret.");
    }

    if (string.IsNullOrWhiteSpace(passwordFile))
    {
        return baseConnection;
    }

    if (!File.Exists(passwordFile)) { if (requirePasswordFile) { throw new InvalidOperationException("The configured DB_PASSWORD_FILE does not exist."); } return baseConnection; }
    var password = (await File.ReadAllTextAsync(passwordFile, cancellationToken)).Trim();
    if (string.IsNullOrWhiteSpace(password)) { if (requirePasswordFile) { throw new InvalidOperationException("The configured DB_PASSWORD_FILE is empty."); } return baseConnection; }
    if (string.IsNullOrWhiteSpace(baseConnection))
    {
        return null;
    }

    var connectionBuilder = new NpgsqlConnectionStringBuilder(baseConnection) { Password = password };
    return connectionBuilder.ConnectionString;
}

partial class Program
{
    private const string UpdateScript = """
        (function(){
          if(!('serviceWorker' in navigator))return;
          const banner=document.getElementById('app-update');let waiting=null;
          const show=function(worker){waiting=worker;banner.hidden=false;};
          navigator.serviceWorker.register('/sw.js',{updateViaCache:'none'}).then(function(registration){
            if(registration.waiting&&navigator.serviceWorker.controller)show(registration.waiting);
            registration.addEventListener('updatefound',function(){
              const worker=registration.installing;
              worker.addEventListener('statechange',function(){if(worker.state==='installed'&&navigator.serviceWorker.controller)show(worker);});
            });
            document.addEventListener('visibilitychange',function(){if(!document.hidden)registration.update().catch(function(){});});
          }).catch(function(){});
          banner.querySelector('button').addEventListener('click',function(){
            navigator.serviceWorker.addEventListener('controllerchange',function(){location.reload();},{once:true});
            waiting.postMessage('ACTIVATE');
          });
        })();
        """;
}
