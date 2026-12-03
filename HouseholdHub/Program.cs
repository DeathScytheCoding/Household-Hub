using System.Security.Cryptography;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;
using System.Threading.RateLimiting;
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
    throw new InvalidOperationException("Production requires TRUSTED_PROXY_IPS or TRUSTED_PROXY_CIDRS to trust forwarded client addresses from the reverse proxy.");
var configuredConnection = await GetConnectionStringAsync(builder.Configuration, builder.Environment.IsProduction(), CancellationToken.None);
builder.Services.AddSingleton(new AuthStore(configuredConnection));
builder.Services.AddHostedService<AccountPurgeService>();
builder.Services.AddHostedService<OccurrenceGenerationService>();
builder.Services.AddHttpClient<WebPushSender>(client => client.Timeout=TimeSpan.FromSeconds(20)).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false});
builder.Services.AddHostedService<ReminderPushDeliveryService>();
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
    context.Response.Headers["Content-Security-Policy"] = $"default-src 'none'; script-src 'nonce-{nonce}' 'self'; style-src 'self' 'nonce-{nonce}'; img-src 'self' data:; manifest-src 'self'; worker-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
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
app.MapGet("/app.css", (HttpContext ctx) => RevalidatingStaticFile(ctx,"app.css","text/css; charset=utf-8"));
app.MapGet("/manifest.webmanifest", (HttpContext ctx) => RevalidatingStaticFile(ctx,"manifest.webmanifest","application/manifest+json"));
app.MapGet("/sw.js", (HttpContext ctx) => RevalidatingStaticFile(ctx,"sw.js","text/javascript; charset=utf-8"));
app.MapGet("/icon.svg", (HttpContext ctx) => RevalidatingStaticFile(ctx,"icon.svg","image/svg+xml"));
app.MapGet("/icon-192.png", (HttpContext ctx) => RevalidatingStaticFile(ctx,"icon-192.png","image/png"));
app.MapGet("/icon-512.png", (HttpContext ctx) => RevalidatingStaticFile(ctx,"icon-512.png","image/png"));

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
    var zone = HouseholdTimeZone(app.Configuration);
    var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
    var lists = await store.ListsAsync(session, ct);
    var tasks = await store.DashboardTasksAsync(session, today, zone, ct);
    var reminders=await store.DueRemindersAsync(session,ct);
    var body = "<section class='welcome'><p class='eyebrow'>YOUR HOUSEHOLD, IN VIEW</p><h2>Tasks that need attention.</h2><p>Keep the next step clear for everyone in your household.</p><a class='primary' href='/lists'>Open your lists</a></section>";
    if(reminders.Count>0)body+="<section class='task-section'><h2>Reminders</h2><ul>"+string.Join("",reminders.Select(r=>$"<li>{(r.Read?"<s>":"")}{System.Net.WebUtility.HtmlEncode(r.Title)} — {System.Net.WebUtility.HtmlEncode(r.ListName)}{(r.Read?"</s>":"")} <a href='/lists/{r.ListId}/tasks/{r.TaskId}'>Open task</a>"+(r.Read?"":"<form method='post' action='/reminders/read'><input type='hidden' name='csrf' value='"+session.Csrf+"'><input type='hidden' name='id' value='"+r.Id+"'><button>Mark read</button></form>")+"</li>"))+"</ul></section>";
    if (lists.Count == 0) body += $"<section class='next'><h2>Start with a list</h2><p>Create a personal list for yourself or a shared list for the household.</p><a class='primary' href='/lists/new'>Create a list</a></section>";
    if (tasks.Count > 0)
    {
        body += "<section class='task-section'><h2>Tasks due</h2><ul class='task-list'>";
        foreach (var task in tasks) body += TaskCard(task, session, zone, referrer: "/dashboard");
        body += "</ul></section>";
    }
    else if (lists.Count > 0) body += "<section class='next'><h2>Nothing due today</h2><p>Tasks due today or overdue with notifications enabled will appear here.</p><a href='/lists'>Review your lists</a></section>";
    return Html(ctx, "Dashboard", body, nav: "dashboard", session: session);
});

app.MapGet("/lists", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var lists = await store.ListsAsync(session, ct);
    var body = "<p><a class='primary' href='/lists/new'>Create a list</a></p>";
    if (lists.Count == 0) body += "<section class='next'><h2>No lists yet</h2><p>Create a personal list or share a list with your household.</p></section>";
    else
    {
        body += "<ul class='cards'>";
        foreach (var list in lists) body += $"<li><a href='/lists/{list.Id}'><strong>{E(list.Name)}</strong></a><p>{(list.IsShared ? "Shared with household" : "Personal list")}</p>{(string.IsNullOrEmpty(list.Description) ? "" : $"<p>{E(list.Description)}</p>")}</li>";
        body += "</ul>";
    }
    return Html(ctx, "Task lists", body, nav: "lists", session: session);
});

app.MapGet("/lists/new", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    return Html(ctx, "Create a list", ListForm(session, HouseholdTimeZone(app.Configuration)), nav: "lists", session: session);
});

app.MapGet("/lists/{id:guid}/tasks/new", async (Guid id, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var list = await store.ListAsync(session, id, ct);
    if (list is null) return Results.NotFound();
    var members = list.IsShared ? await store.ActiveMembersAsync(ct) : [];
    return Html(ctx, "New task", TaskForm(id, session, members, HouseholdTimeZone(app.Configuration)), nav: "lists", session: session);
});

app.MapPost("/lists", async (HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) return Results.Redirect("/login");
    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session) || !TryText(form["name"].ToString(), 100, out var name) || !TryOptionalText(form["description"].ToString(), 1000, out var description)) return Results.BadRequest("Invalid list details.");
    var shared = form["shared"] == "yes";
    await store.CreateListAsync(session, name, description, shared, ct);
    return Results.Redirect("/lists");
});

app.MapGet("/lists/{id:guid}", async (Guid id, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var list = await store.ListAsync(session, id, ct);
    if (list is null) return Results.NotFound();
    var tasks = await store.ListTasksAsync(session, id, ct);
    var zone = HouseholdTimeZone(app.Configuration);
    var members = list.IsShared ? await store.ActiveMembersAsync(ct) : [];
    var taskForm = TaskForm(id, session, members, HouseholdTimeZone(app.Configuration));
    var showTaskComposer = ctx.Request.Query.ContainsKey("newTask");
    var body = $"<header class='list-heading'><div><p>{(list.IsShared ? "Shared with household" : "Personal list")}</p>{(string.IsNullOrEmpty(list.Description) ? "" : $"<p>{E(list.Description)}</p>")}</div><div class='list-actions'><a class='button-link mobile-add-task' href='/lists/{id}/tasks/new'>Add task</a><a class='button-link desktop-add-task' href='/lists/{id}?newTask=1'>Add task</a></div></header><div class='list-layout'><section class='list-content' aria-label='Tasks'>";
    if (tasks.Count > 0) { body += "<ul class='task-list'>"; foreach (var task in tasks) body += TaskCard(task, session, zone, showCompleted: true, editable: true, shared: list.IsShared, members: members); body += "</ul>"; }
    else body += "<p>No tasks yet.</p>";
    body += $"</section><aside id='task-composer' class='task-composer' {(showTaskComposer ? "" : "hidden")}><h2>New task</h2>{taskForm}</aside></div><details id='list-settings' class='list-settings'><summary>Settings</summary><form method='post' action='/lists/{id}/edit'><input type='hidden' name='csrf' value='{session.Csrf}'><label>Name<input name='name' value='{E(list.Name)}' maxlength='100' required></label><label>Description<textarea name='description' maxlength='1000'>{E(list.Description)}</textarea></label><button>Save</button></form><form method='post' action='/lists/{id}/delete' onsubmit=\"return confirm('Delete this list and all its tasks?')\"><input type='hidden' name='csrf' value='{session.Csrf}'><button class='danger'>Delete list and its tasks</button></form></details>";
    return Html(ctx, list.Name, body, nav: "lists", session: session);
});

app.MapGet("/lists/{listId:guid}/tasks/{taskId:guid}", async (Guid listId,Guid taskId,HttpContext ctx,AuthStore store,CancellationToken ct)=>
{
    var session=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(session is null)return Results.Redirect("/login");
    await store.GenerateOccurrencesAsync(ct);
    var task=await store.TaskAsync(session,listId,taskId,ct);if(task is null)return Results.NotFound();
    var zone=HouseholdTimeZone(app.Configuration);var body=TaskDetail(task,session,zone);
    return Html(ctx,"Task details",body,nav:"lists",session:session);
});

app.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/occurrences/{occurrenceId:guid}/complete",async(Guid listId,Guid taskId,Guid occurrenceId,HttpContext ctx,AuthStore store,CancellationToken ct)=>
{
    var session=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(session is null)return Results.Redirect("/login");
    var form=await ctx.Request.ReadFormAsync(ct);if(!ValidCsrf(form,session))return Results.BadRequest("Invalid request.");
    if(!await store.SetOccurrenceCompletedAsync(session,listId,taskId,occurrenceId,true,ct))return Results.NotFound();return Results.Redirect($"/lists/{listId}/tasks/{taskId}");
});

app.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/occurrences/{occurrenceId:guid}/reopen",async(Guid listId,Guid taskId,Guid occurrenceId,HttpContext ctx,AuthStore store,CancellationToken ct)=>
{
    var session=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(session is null)return Results.Redirect("/login");
    var form=await ctx.Request.ReadFormAsync(ct);if(!ValidCsrf(form,session))return Results.BadRequest("Invalid request.");
    if(!await store.SetOccurrenceCompletedAsync(session,listId,taskId,occurrenceId,false,ct))return Results.NotFound();return Results.Redirect($"/lists/{listId}/tasks/{taskId}");
});

app.MapPost("/lists/{id:guid}/tasks", async (Guid id, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) return Results.Redirect("/login");
    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session) || !TryText(form["title"].ToString(), 200, out var title) || !TryOptionalText(form["description"].ToString(), 4000, out var description) || !int.TryParse(form["priority"], out var priority) || priority is < 1 or > 3) return Results.BadRequest("Invalid task details.");
    DateTimeOffset? dueAt;
    try { dueAt = ParseDue(form["dueDate"].ToString(), form["dueTime"].ToString(), HouseholdTimeZone(app.Configuration)); }
    catch (ArgumentException) { return Results.BadRequest("Invalid due date or time."); }
    var schedule=ParseRecurrence(form,HouseholdTimeZone(app.Configuration),dueAt);if(schedule.Error is not null)return Results.BadRequest(schedule.Error);
    if(!TryReminderOffset(form["reminderOffset"].ToString(),out var reminderOffset))return Results.BadRequest("Choose a supported reminder time.");
    if(!TryReminderLocalTime(form["reminderLocalTime"].ToString(),out var reminderLocalTime))return Results.BadRequest("Choose a valid local reminder time.");
    Guid? assignee = null;
    if (!string.IsNullOrWhiteSpace(form["assignee"]))
    {
        if (!Guid.TryParse(form["assignee"], out var parsed)) return Results.BadRequest("Invalid assignee.");
        assignee = parsed;
    }
    var taskId = await store.CreateTaskAsync(session, id, title, description, dueAt, priority, assignee, form["notifications"] == "yes", reminderOffset, reminderLocalTime, ct);
    if(taskId is null)return Results.NotFound();
    if(schedule.Rule is not null&&!await store.SetRecurrenceAsync(session,id,taskId.Value,schedule.Rule,ct))return Results.BadRequest("Could not save recurrence.");
    if(schedule.Rule is null)await store.SeedOneTimeOccurrenceAsync(session,id,taskId.Value,dueAt,HouseholdTimeZone(app.Configuration),ct);
    return Results.Redirect($"/lists/{id}");
});

app.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/complete", async (Guid listId, Guid taskId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) return Results.Redirect("/login");
    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session)) return Results.BadRequest("Invalid request.");
    if (!await store.SetTaskCompletedAsync(session, listId, taskId, true, ct)) return Results.NotFound();
    return Results.Redirect(form["returnTo"] == "/dashboard" ? "/dashboard" : $"/lists/{listId}");
});

app.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/edit", async (Guid listId, Guid taskId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) return Results.Redirect("/login");
    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session) || !TryText(form["title"].ToString(), 200, out var title) || !TryOptionalText(form["description"].ToString(), 4000, out var description) || !int.TryParse(form["priority"], out var priority) || priority is < 1 or > 3) return Results.BadRequest("Invalid task details.");
    Guid? assignee = null;
    if (!string.IsNullOrWhiteSpace(form["assignee"]))
    {
        if (!Guid.TryParse(form["assignee"], out var parsed)) return Results.BadRequest("Invalid assignee.");
        assignee = parsed;
    }
    var task=await store.TaskAsync(session,listId,taskId,ct);if(task is null)return Results.NotFound();
    var editZone=task.Recurrence is {Enabled:true}?TimeZoneInfo.FindSystemTimeZoneById(task.Recurrence.TimeZoneId):HouseholdTimeZone(app.Configuration);
    var scope=task.Recurrence is {Enabled:true}?form["scheduleScope"].ToString():"future";
    if(task.Recurrence is {Enabled:true}&&scope is not ("occurrence" or "future"))return Results.BadRequest("Choose whether the date/time change applies to this occurrence or future occurrences.");
    DateTimeOffset? dueAt;
    try { dueAt = ParseDue(form["dueDate"].ToString(), form["dueTime"].ToString(), editZone); }
    catch (ArgumentException) { return Results.BadRequest("Invalid due date or time."); }
    var dateTimeChanged=dueAt!=task.DueAt;
    if(task.Recurrence is {Enabled:true}&&scope=="occurrence"&&dueAt is null)return Results.BadRequest("A recurring occurrence must have a due date.");
    var resetAnchor=task.Recurrence is {Enabled:false}||(task.Recurrence is {Enabled:true}&&scope=="future"&&dateTimeChanged);
    var schedule=ParseRecurrence(form,editZone,dueAt,task.Recurrence,resetAnchor);
    if(schedule.Error is not null)return Results.BadRequest(schedule.Error);
    if(!TryReminderOffset(form["reminderOffset"].ToString(),out var reminderOffset))return Results.BadRequest("Choose a supported reminder time.");
    if(!TryReminderLocalTime(form["reminderLocalTime"].ToString(),out var reminderLocalTime))return Results.BadRequest("Choose a valid local reminder time.");
    if(task.Recurrence is {Enabled:true}&&scope=="occurrence"&&dateTimeChanged&&schedule.Rule is not null&&!schedule.Rule.Equals(task.Recurrence))return Results.BadRequest("To change the recurrence schedule along with the date/time, choose this and future occurrences.");
    var updateOneOccurrence=task.Recurrence is {Enabled:true}&&scope=="occurrence"&&dateTimeChanged;
    if (!await store.UpdateTaskAsync(session, listId, taskId, title, description, dueAt, priority, form["notifications"] == "yes", reminderOffset, reminderLocalTime, assignee, updateOneOccurrence, editZone, ct)) return Results.NotFound();
    if(task.Recurrence is null&&schedule.Rule is not null){if(!await store.SetRecurrenceAsync(session,listId,taskId,schedule.Rule,ct))return Results.BadRequest("Could not save recurrence.");}
    else if(task.Recurrence is not null&&schedule.Rule is null&&!await store.StopRecurrenceAsync(session,listId,taskId,dueAt,ct))return Results.BadRequest("Could not stop recurrence.");
    else if(task.Recurrence is not null&&schedule.Rule is not null&&!schedule.Rule.Equals(task.Recurrence)&&!await store.SetRecurrenceAsync(session,listId,taskId,schedule.Rule,ct,resetAnchor))return Results.BadRequest("Could not save recurrence.");

    return Results.Redirect($"/lists/{listId}");
});

app.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/reopen", async (Guid listId, Guid taskId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) return Results.Redirect("/login");
    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session)) return Results.BadRequest("Invalid request.");
    if (!await store.SetTaskCompletedAsync(session, listId, taskId, false, ct)) return Results.NotFound();
    return Results.Redirect($"/lists/{listId}");
});

app.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/delete", async (Guid listId, Guid taskId, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) return Results.Redirect("/login");
    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session)) return Results.BadRequest("Invalid request.");
    if (!await store.DeleteTaskAsync(session, listId, taskId, ct)) return Results.NotFound();
    return Results.Redirect($"/lists/{listId}");
});

app.MapPost("/lists/{id:guid}/delete", async (Guid id, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) return Results.Redirect("/login");
    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session)) return Results.BadRequest("Invalid request.");
    if (!await store.DeleteListAsync(session, id, ct)) return Results.NotFound();
    return Results.Redirect("/lists");
});

app.MapPost("/lists/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore store, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) return Results.Redirect("/login");
    var form = await ctx.Request.ReadFormAsync(ct);
    if (!ValidCsrf(form, session) || !TryText(form["name"].ToString(), 100, out var name) || !TryOptionalText(form["description"].ToString(), 1000, out var description)) return Results.BadRequest("Invalid list details.");
    if (!await store.UpdateListAsync(session, id, name, description, ct)) return Results.NotFound();
    return Results.Redirect($"/lists/{id}");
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

app.MapGet("/account", async (HttpContext ctx, AuthStore store, WebPushSender pushSender, CancellationToken ct) =>
{
    var session = await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    if (session is null) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    var message = $"<p>Signed in as {System.Net.WebUtility.HtmlEncode(session.Email)} ({System.Net.WebUtility.HtmlEncode(session.Role)}).</p>";
    var reminders=await store.DueRemindersAsync(session,ct);
    var reminderHtml="<section><h2>Task reminders</h2><ul>"+string.Join("",reminders.Select(r=>$"<li>{System.Net.WebUtility.HtmlEncode(r.Title)} — {System.Net.WebUtility.HtmlEncode(r.ListName)} <a href='/lists/{r.ListId}/tasks/{r.TaskId}'>Open task</a></li>"))+"</ul></section>";
    var devices=await store.PushDevicesAsync(session.UserId,ct);
    var quietHours=await store.QuietHoursAsync(session.UserId,ct);
    var vapidKey=builder.Configuration["VapidPublicKey"]??"";
    var pushConfigured=pushSender.IsConfigured&&ValidPushKey(vapidKey,65,true);
    var vapidKeyJs=System.Text.Json.JsonSerializer.Serialize(vapidKey);
    var deviceHtml="<section><h2>Push devices</h2><p id='push-state' aria-live='polite'>"+System.Net.WebUtility.HtmlEncode(devices.Count+" device(s) registered")+"</p><p id='local-permission'>Notification permission on this device: checking…</p>"+(pushConfigured?"":"<p>Push delivery is not configured on this server.</p>")+"<button type='button' id='enable-push' "+(!pushConfigured?"disabled":"")+">Enable on this device</button><ul>"+string.Join("",devices.Select(d=>$"<li><strong>{System.Net.WebUtility.HtmlEncode(d.Status)}</strong>; registered {d.Created:u}; last push attempt {(d.LastAttempt is null?"never":d.LastAttempt.Value.ToString("u",CultureInfo.InvariantCulture))}{(string.IsNullOrWhiteSpace(d.Error)?"":$"; {System.Net.WebUtility.HtmlEncode(d.Error)}")}<form method='post' action='/account/push/remove'><input type='hidden' name='csrf' value='{session.Csrf}'><input type='hidden' name='id' value='{d.Id}'><button>Remove device</button></form></li>"))+"</ul><p>“Push service accepted” means the provider accepted the message; it does not confirm that this device displayed it.</p></section>";
    var forms = "<form method='post' action='/account/quiet-hours'><input type='hidden' name='csrf' value='" + session.Csrf + "'><h2>Quiet hours</h2><p>Times use the household timezone.</p><label>Start<input type='time' name='start' value='"+(quietHours.Start?.ToString("HH:mm",CultureInfo.InvariantCulture)??"")+"'></label><label>End<input type='time' name='end' value='"+(quietHours.End?.ToString("HH:mm",CultureInfo.InvariantCulture)??"")+"'></label><button>Save quiet hours</button></form><form method='post' action='/account/password'><input type='hidden' name='csrf' value='" + session.Csrf + "'><h2>Change password</h2><label>Current password <input name='currentPassword' type='password' maxlength='256' required autocomplete='current-password'></label><label>New password <input name='newPassword' type='password' minlength='15' maxlength='256' required autocomplete='new-password'></label><button>Change password and sign out other sessions</button></form><form method='post' action='/logout'><input type='hidden' name='csrf' value='" + session.Csrf + "'><button>Sign out</button></form>";
    var pushScript="<script nonce='"+ctx.Items["CspNonce"]+"'>const b=document.getElementById('enable-push'),m=document.getElementById('push-state'),perm=document.getElementById('local-permission');if(perm)perm.textContent='Notification permission on this device: '+('Notification'in window?Notification.permission:'unavailable');if(b&&!b.disabled)b.addEventListener('click',async()=>{try{if(!isSecureContext||!('serviceWorker'in navigator)||!('PushManager'in window))throw Error('Push is unavailable in this browser or context.');const permission=await Notification.requestPermission();if(permission!=='granted')throw Error('Notification permission was not granted.');const s=await navigator.serviceWorker.register('/sw.js');const key=Uint8Array.from(atob("+vapidKeyJs+".replace(/-/g,'+').replace(/_/g,'/')),c=>c.charCodeAt(0));const p=await s.pushManager.subscribe({userVisibleOnly:true,applicationServerKey:key});const r=await fetch('/account/push/subscribe',{method:'POST',headers:{'Content-Type':'application/json','X-CSRF-Token':'"+session.Csrf+"'},body:JSON.stringify(p)});if(!r.ok)throw Error('Server could not save this subscription.');m.textContent='Permission granted; this device subscription was saved.';if(perm)perm.textContent='Notification permission on this device: '+Notification.permission;}catch(e){m.textContent=e.message;}});</script>";
    if (!HouseholdAuthorization.CanManageHousehold(session)) return Html(ctx, "Account", message + "<p>Standard user access.</p>" + reminderHtml + deviceHtml + forms + pushScript + "<form method='post' action='/account/revoke-sessions'><input type='hidden' name='csrf' value='"+session.Csrf+"'><button>Sign out all devices</button></form>", nav: "account", session: session);
    return Html(ctx, "Administrator account", message + "<p>Administrator access.</p><p><a href='/admin/accounts'>Manage household accounts</a></p>" + reminderHtml + deviceHtml + forms + pushScript + "<form method='post' action='/account/revoke-sessions'><input type='hidden' name='csrf' value='"+session.Csrf+"'><button>Sign out all devices</button></form>", nav: "account", session: session);
});

app.MapPost("/account/push/subscribe",async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{
 var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(s is null)return Results.Unauthorized();
 if(ctx.Request.Headers["X-CSRF-Token"]!=s.Csrf)return Results.BadRequest("Invalid request.");
 using var doc=await System.Text.Json.JsonDocument.ParseAsync(ctx.Request.Body,cancellationToken:ct);var root=doc.RootElement;
 if(!root.TryGetProperty("endpoint",out var ep)||!Uri.TryCreate(ep.GetString(),UriKind.Absolute,out var endpoint)||!IsAllowedPushEndpoint(endpoint)||!root.TryGetProperty("keys",out var keys)||!keys.TryGetProperty("p256dh",out var p)||!keys.TryGetProperty("auth",out var a))return Results.BadRequest("Invalid subscription.");
 if(!ValidPushKey(p.GetString(),65,true)||!ValidPushKey(a.GetString(),16,false))return Results.BadRequest("Invalid subscription keys.");
 if(await store.SavePushDeviceAsync(s.UserId,endpoint.ToString(),p.GetString()!,a.GetString()!,ct) is null)return Results.Conflict("This push endpoint is already registered to another account.");return Results.Ok();
});
app.MapPost("/account/push/remove",async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(s is null)return Results.Redirect("/login");var f=await ctx.Request.ReadFormAsync(ct);if(f["csrf"]!=s.Csrf||!Guid.TryParse(f["id"],out var id))return Results.BadRequest();await store.RemovePushDeviceAsync(s.UserId,id,ct);return Results.Redirect("/account");});

app.MapPost("/account/quiet-hours",async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{
 var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(s is null)return Results.Redirect("/login");
 var f=await ctx.Request.ReadFormAsync(ct);if(f["csrf"]!=s.Csrf)return Results.BadRequest();
 TimeOnly? start=TimeOnly.TryParse(f["start"],out var a)?a:null;TimeOnly? end=TimeOnly.TryParse(f["end"],out var b)?b:null;
 if(start.HasValue!=end.HasValue)return Results.BadRequest("Provide both quiet-hours times or leave both blank.");
 if(start.HasValue&&start==end)return Results.BadRequest("Quiet-hours start and end must be different.");
 var quietZone=HouseholdTimeZone(app.Configuration);var quietZoneId=TimeZoneInfo.TryConvertWindowsIdToIanaId(quietZone.Id,out var ianaZone)?ianaZone:quietZone.Id;
 await store.SetQuietHoursAsync(s.UserId,start,end,quietZoneId,ct);return Results.Redirect("/account");
});
app.MapPost("/reminders/read",async(HttpContext ctx,AuthStore store,CancellationToken ct)=>{
 var s=await store.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName],ct);if(s is null)return Results.Redirect("/login");
 var f=await ctx.Request.ReadFormAsync(ct);if(f["csrf"]!=s.Csrf||!Guid.TryParse(f["id"],out var id))return Results.BadRequest();
 await store.MarkReminderReadAsync(s.UserId,id,ct);return Results.Redirect(ctx.Request.Headers.Referer.ToString().StartsWith("/account",StringComparison.Ordinal)?"/account":"/dashboard");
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
    if(session is not null)context.Response.Headers.CacheControl="no-store";
    var safeTitle = System.Net.WebUtility.HtmlEncode(title);
    var nonce = context.Items["CspNonce"];
    var shell = session is null ? "" : $"<a class='skip' href='#main'>Skip to content</a><aside class='sidebar'><a class='brand' href='/dashboard'>HOUSEHOLD<span>HUB</span></a><nav aria-label='Main navigation'>{NavLink("/dashboard", "Dashboard", nav == "dashboard")}{NavLink("/lists", "Lists", nav == "lists")}{NavLink("/account", "Account", nav == "account")}{(HouseholdAuthorization.CanManageHousehold(session) ? NavLink("/admin/accounts", "Household accounts", nav == "admin") : "")}</nav><div class='side-foot'>A little more in order.</div></aside><header class='mobile-head'><a class='brand' href='/dashboard'>HOUSEHOLD<span>HUB</span></a><a href='/account'>Your account</a></header>";
    var mobileNav = session is null ? "" : $"<nav class='mobile-nav' aria-label='Main navigation'>{NavLink("/dashboard", "Home", nav == "dashboard")}{NavLink("/lists", "Lists", nav == "lists")}{NavLink("/account", "Account", nav == "account")}{(HouseholdAuthorization.CanManageHousehold(session) ? NavLink("/admin/accounts", "Members", nav == "admin") : "")}</nav>";
    var logout = session is null ? "" : $"<form class='logout' method='post' action='/logout'><input type='hidden' name='csrf' value='{session.Csrf}'><button>Sign out</button></form>";
    var mainClass = session is null ? "public" : "app-main";
    var updateUi=session is null?"":"<div id='app-update' role='status' hidden><span>Update available</span> <button type='button' id='app-reload'>Reload</button></div>";
    var updateScript=session is null?"":$"<script nonce='{nonce}'>if('serviceWorker'in navigator){{let waiting=null;const banner=document.getElementById('app-update');function show(w){{waiting=w;banner.hidden=false;}}navigator.serviceWorker.register('/sw.js',{{updateViaCache:'none'}}).then(r=>{{if(r.waiting)show(r.waiting);r.addEventListener('updatefound',()=>{{const w=r.installing;w.addEventListener('statechange',()=>{{if(w.state==='installed'&&navigator.serviceWorker.controller)show(w);}});}});const check=()=>r.update().catch(()=>{{}});document.addEventListener('visibilitychange',()=>{{if(!document.hidden)check();}});setInterval(check,3600000);}});document.getElementById('app-reload').addEventListener('click',()=>{{if(waiting){{waiting.postMessage('ACTIVATE');navigator.serviceWorker.addEventListener('controllerchange',()=>location.reload(),{{once:true}});}}else location.reload();}});}};</script>";
    var page = $"<!doctype html><html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width, initial-scale=1, viewport-fit=cover'><meta name='theme-color' content='#183d36'><link rel='manifest' href='/manifest.webmanifest'><link rel='icon' href='/icon.svg' type='image/svg+xml'><link rel='stylesheet' href='/app.css'><title>{safeTitle} · Household Hub</title></head><body>{shell}{updateUi}<div class='{mainClass}'><header class='topbar'><span>HOUSEHOLD HUB <span class='slash'>/</span> {safeTitle}</span>{logout}</header><main id='main' tabindex='-1'><h1>{safeTitle}</h1>{body}</main></div>{mobileNav}<script nonce='{nonce}'>document.addEventListener('change',function(e){{if(e.target.matches('select[name=recurrence]')){{var field=e.target.closest('fieldset').querySelector('[data-interval-field]');if(field)field.hidden=!e.target.value.startsWith('custom-');}}if(e.target.matches('input[name=notifications]')){{var reminderFields=e.target.form.querySelector('[data-reminder-fields]');if(reminderFields)reminderFields.hidden=!e.target.checked;}}}});</script>{updateScript}</body></html>";
    return Results.Content(page, "text/html; charset=utf-8", statusCode: status);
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
    return value.Length > 0 && value.Length <= max;
}

static bool TryOptionalText(string input, int max, out string value)
{
    value = input.Trim();
    return value.Length <= max;
}

static string E(string value) => System.Net.WebUtility.HtmlEncode(value);
static IResult RevalidatingStaticFile(HttpContext ctx,string name,string contentType){ctx.Response.Headers.CacheControl="no-cache";return Results.File(Path.Combine(ctx.RequestServices.GetRequiredService<IWebHostEnvironment>().ContentRootPath,"wwwroot",name),contentType);}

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
        if (!string.IsNullOrWhiteSpace(timeText)) throw new ArgumentException("A time requires a date.");
        return null;
    }
    if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) throw new ArgumentException("Invalid date.");
    var time = TimeOnly.MinValue;
    if (!string.IsNullOrWhiteSpace(timeText) && !TimeOnly.TryParseExact(timeText, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) throw new ArgumentException("Invalid time.");
    var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
    if (zone.IsInvalidTime(local)) throw new ArgumentException("This time does not exist because of a clock change.");
    if (zone.IsAmbiguousTime(local)) throw new ArgumentException("This time occurs twice because of a clock change. Choose another time.");
    return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
}

static bool TryReminderOffset(string value,out int offset)
{
    offset=value switch{"0"=>0,"15"=>15,"60"=>60,"1440"=>1440,_=>-1};
    return offset>=0;
}

static bool TryReminderLocalTime(string value,out TimeOnly? time)
{
    time=null;if(string.IsNullOrWhiteSpace(value))return true;
    if(!TimeOnly.TryParseExact(value,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var parsed))return false;
    time=parsed;return true;
}

static bool IsAllowedPushEndpoint(Uri endpoint)
{
    var host=endpoint.DnsSafeHost.ToLowerInvariant();
    return endpoint.Scheme==Uri.UriSchemeHttps&&endpoint.Port==443&&!endpoint.UserInfo.Any()&&
        (host=="fcm.googleapis.com"||host=="web.push.apple.com"||host.EndsWith(".push.apple.com",StringComparison.Ordinal)||host=="push.services.mozilla.com"||host.EndsWith(".push.services.mozilla.com",StringComparison.Ordinal));
}

static bool ValidPushKey(string? value,int expectedLength,bool publicKey)
{
    if(string.IsNullOrWhiteSpace(value))return false;
    try{var bytes=Convert.FromBase64String(value.Replace('-','+').Replace('_','/')+new string('=',(4-value.Length%4)%4));return bytes.Length==expectedLength&&(!publicKey||bytes[0]==4);}
    catch(FormatException){return false;}
}

static string ListForm(AuthSession session, TimeZoneInfo zone) => $"<p>Due times use {E(zone.Id)}. Create a personal list or make it available to everyone in the household.</p><form method='post' action='/lists'><input type='hidden' name='csrf' value='{session.Csrf}'><label>Name<input name='name' maxlength='100' required></label><label>Description<textarea name='description' maxlength='1000'></textarea></label><label class='check-label'><input type='checkbox' name='shared' value='yes'><span>Share with household</span></label><button>Create list</button></form>";

static string ReminderOffsetField(int value) => $"<label>Remind me<select name='reminderOffset'><option value='0' {Sel(value.ToString(CultureInfo.InvariantCulture),"0")}>At due time</option><option value='15' {Sel(value.ToString(CultureInfo.InvariantCulture),"15")}>15 minutes before</option><option value='60' {Sel(value.ToString(CultureInfo.InvariantCulture),"60")}>1 hour before</option><option value='1440' {Sel(value.ToString(CultureInfo.InvariantCulture),"1440")}>1 day before</option></select></label>";
static string ReminderLocalTimeField(TimeOnly? value) => $"<label>Date-only reminder time<input type='time' name='reminderLocalTime' value='{(value?.ToString("HH:mm",CultureInfo.InvariantCulture)??"")}'><small>Defaults to 9:00 AM in the task schedule timezone.</small></label>";
static string ReminderFields(bool enabled,int offset,TimeOnly? localTime) => $"<div data-reminder-fields {(enabled?"":"hidden")}>{ReminderOffsetField(offset)}{ReminderLocalTimeField(localTime)}</div>";

static string TaskForm(Guid listId, AuthSession session, IReadOnlyList<(Guid Id, string Email)> members, TimeZoneInfo zone) => $"<form method='post' action='/lists/{listId}/tasks'><input type='hidden' name='csrf' value='{session.Csrf}'><label>Title<input name='title' maxlength='200' required autofocus></label><label>Description<textarea name='description' maxlength='4000'></textarea></label><label>Due date<input type='date' name='dueDate'></label><label>Due time<input type='time' name='dueTime'></label>{RecurrenceFields(null,zone)}<label>Priority<select name='priority'><option value='1'>High</option><option value='2' selected>Normal</option><option value='3'>Low</option></select></label><label class='check-label'><input type='checkbox' name='notifications' value='yes'><span>Enable reminder</span></label>{ReminderFields(false,0,null)}{(members.Count > 0 ? $"<label>Assign to<select name='assignee'><option value=''>Unassigned</option>{string.Join("", members.Select(m => $"<option value='{m.Id}'>{E(m.Email)}</option>"))}</select></label>" : "")}<div class='form-actions'><button>Add task</button><a class='button-link secondary' href='/lists/{listId}'>Cancel</a></div></form>";

static string RecurrenceFields(RecurrenceRule? rule,TimeZoneInfo zone)
{
    var freq=rule is {Enabled:true}?rule.Frequency:"none";var interval=rule?.Interval??1;
    return $"<fieldset class='recurrence'><legend>Repeat</legend><label>Schedule<select name='recurrence'><option value='none' {Sel(freq,"none")}>Does not repeat</option><option value='daily' {Sel(freq,"daily")}>Daily</option><option value='weekly' {Sel(freq,"weekly")}>Weekly</option><option value='monthly' {Sel(freq,"monthly")}>Monthly</option><option value='yearly' {Sel(freq,"yearly")}>Yearly</option><option value='custom-days' {Sel(freq,"custom-days")}>Every N days</option><option value='custom-weeks' {Sel(freq,"custom-weeks")}>Every N weeks</option><option value='custom-months' {Sel(freq,"custom-months")}>Every N months</option><option value='custom-years' {Sel(freq,"custom-years")}>Every N years</option></select></label><label data-interval-field{(freq.StartsWith("custom-")?"":" hidden")}>Interval<input name='interval' type='number' min='1' max='999' value='{interval}'></label><label>Stop after (optional)<input name='untilDate' type='date' value='{(rule?.UntilDate is null?"":rule.UntilDate.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))}'></label><p>Uses {E(zone.Id)} calendar time. Monthly dates clamp to that month’s last day.</p></fieldset>";
}
static string Sel(string value,string option)=>value==option?"selected":"";
static (RecurrenceRule? Rule,string? Error) ParseRecurrence(IFormCollection form,TimeZoneInfo zone,DateTimeOffset? due,RecurrenceRule? previous=null,bool resetAnchor=false)
{
    if(previous is {Enabled:false})previous=null;
    var frequency=form["recurrence"].ToString();if(string.IsNullOrEmpty(frequency))frequency=previous is null?"none":previous.Frequency;
    if(frequency=="none")return (null,null);
    var interval=1;if(frequency.StartsWith("custom-")&&!int.TryParse(form["interval"],NumberStyles.None,CultureInfo.InvariantCulture,out interval))return(null,"Enter a valid repeat interval.");
    DateOnly? anchor=null;if(previous is not null&&!resetAnchor)anchor=previous.AnchorDate;else if(due is not null)anchor=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(due.Value,zone).DateTime);
    TimeOnly? time=null;if(previous is not null&&!resetAnchor)time=previous.AnchorTime;else if(due is not null){var dt=TimeZoneInfo.ConvertTime(due.Value,zone).DateTime;var tm=TimeOnly.FromDateTime(dt);time=tm==TimeOnly.MinValue?null:tm;}
    DateOnly? until=null;var raw=form["untilDate"].ToString();if(raw.Length>0){if(!DateOnly.TryParseExact(raw,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d))return(null,"Invalid recurrence end date.");until=d;}else if(previous is not null&&!form.ContainsKey("untilDate"))until=previous.UntilDate;
    var error=Recurrence.Validate(frequency,interval,anchor,time,until);if(error.Length>0)return(null,error);
    return(new RecurrenceRule(frequency,interval,anchor!.Value,time,zone.Id,until),null);
}

static string TaskDetail(TaskItem task,AuthSession session,TimeZoneInfo displayZone)
{
    var body=$"<p><a href='/lists/{task.ListId}'>Back to {E(task.ListName)}</a></p><section class='task-detail'><h2>{E(task.Title)}</h2><p>{(task.Description.Length==0?"":E(task.Description))}</p><p>{PriorityBadge(task.Priority)}{(task.AssigneeEmail is null?"":$" · Assigned to {E(task.AssigneeEmail)}")}</p><p>Schedule: {(task.Recurrence is null?E(Recurrence.Describe(null)):task.Recurrence.Enabled?E(Recurrence.Describe(task.Recurrence)):"Stopped")}{(task.Recurrence is null?"":$" · {E(task.Recurrence.TimeZoneId)}")}</p>";
    var now=DateTimeOffset.UtcNow;var outstanding=task.Occurrences.Where(o=>o.State=="pending"&&o.DueAt<=now).OrderBy(o=>o.DueAt).ToList();
    var nextToComplete=task.Occurrences.Where(o=>o.State=="pending").OrderBy(o=>o.DueAt).FirstOrDefault();
    if(outstanding.Count>0)body+=$"<p class='overdue'>Overdue by {E(Overdue(outstanding[0].DueAt,now,displayZone))}; {outstanding.Count} missed occurrence{(outstanding.Count==1?"":"s")}.</p>";
    if(task.Occurrences.Count>0)
    {
        body+="<h3>Occurrence history</h3><ol class='occurrence-history'>";
        foreach(var occurrence in task.Occurrences.OrderByDescending(o=>o.DueAt))
        {
            var local=TimeZoneInfo.ConvertTime(occurrence.DueAt,TimeZoneInfo.FindSystemTimeZoneById(occurrence.TimeZoneId));var late=occurrence.CompletedAt is not null&&occurrence.CompletedAt>occurrence.DueAt;
            var action=occurrence.State=="completed"?$"<form method='post' action='/lists/{task.ListId}/tasks/{task.Id}/occurrences/{occurrence.Id}/reopen'><input type='hidden' name='csrf' value='{session.Csrf}'><button>Reopen this occurrence</button></form>":nextToComplete?.Id==occurrence.Id?$"<form method='post' action='/lists/{task.ListId}/tasks/{task.Id}/occurrences/{occurrence.Id}/complete'><input type='hidden' name='csrf' value='{session.Csrf}'><button>Complete this occurrence</button></form>":"<span>Pending</span>";
            var events=string.Join(" · ",occurrence.Events.OrderBy(e=>e.OccurredAt).Select(e=>$"{(e.EventType=="completed"?"Completed":"Reopened")} {TimeZoneInfo.ConvertTime(e.OccurredAt,displayZone).ToString("g",CultureInfo.InvariantCulture)}{(e.EventType=="completed"?$" by {E(e.Actor??"Former member")}":"")}"));
            body+=$"<li class='{(occurrence.State=="pending"&&occurrence.DueAt<=now?"overdue":"")}'><strong>{E(occurrence.ScheduledDate.ToString("ddd, MMM d yyyy",CultureInfo.InvariantCulture))}{(occurrence.ScheduledTime is null?"":$" · {E(occurrence.ScheduledTime.Value.ToString("h:mm tt",CultureInfo.InvariantCulture))}")}</strong><p>Due in {E(occurrence.TimeZoneId)} · {E(local.ToString("g",CultureInfo.InvariantCulture))} · {(occurrence.State=="completed"?$"Completed {TimeZoneInfo.ConvertTime(occurrence.CompletedAt!.Value,displayZone).ToString("g",CultureInfo.InvariantCulture)} by {E(occurrence.CompletedBy??"Former member")}{(late?" · Late":"")}":"Pending")}</p>{(events.Length==0?"":$"<p>{events}</p>")}{action}</li>";
        }
        body+="</ol>";
    }
    else if(task.DueAt is not null)body+=$"<p>Due {E(TimeZoneInfo.ConvertTime(task.DueAt.Value,displayZone).ToString("g",CultureInfo.InvariantCulture))}</p>";
    var priorCompletions=task.Completions.Where(c=>!task.Occurrences.Any(o=>o.CompletedAt==c.CompletedAt&&o.CompletedBy==c.CompletedBy)).ToList();
    if(priorCompletions.Count>0){body+="<h3>Completion history</h3><ol class='occurrence-history'>";foreach(var completion in priorCompletions)body+=$"<li><strong>Completed {TimeZoneInfo.ConvertTime(completion.CompletedAt,displayZone).ToString("g",CultureInfo.InvariantCulture)}</strong><p>By {E(completion.CompletedBy)}{(completion.ReopenedAt is null?"":$" · Reopened {TimeZoneInfo.ConvertTime(completion.ReopenedAt.Value,displayZone).ToString("g",CultureInfo.InvariantCulture)}")}</p></li>";body+="</ol>";}
    return body+="</section>";
}

static string Overdue(DateTimeOffset from,DateTimeOffset to,TimeZoneInfo zone)
{var elapsed=to-from;if(elapsed.TotalDays>=1)return $"{(int)elapsed.TotalDays} day{(elapsed.TotalDays>=2?"s":"")}";if(elapsed.TotalHours>=1)return $"{(int)elapsed.TotalHours} hour{(elapsed.TotalHours>=2?"s":"")}";return $"{Math.Max(1,(int)elapsed.TotalMinutes)} minute(s)";}

static string TaskCard(TaskItem task, AuthSession session, TimeZoneInfo zone, bool showCompleted = false, string? referrer = null, bool editable = false, bool shared = false, IReadOnlyList<(Guid Id, string Email)>? members = null)
{
    var now=DateTimeOffset.UtcNow;var pending=task.Occurrences.Where(o=>o.State=="pending").OrderBy(o=>o.DueAt).ToList();var overdue=pending.Where(o=>o.DueAt<=now).ToList();var completed=task.Recurrence is null?task.CompletedAt is not null:pending.Count==0;
    var due = task.DueAt is null ? "No due date" : $"<span class='task-due'>{E(TimeZoneInfo.ConvertTime(task.DueAt.Value, zone).ToString("ddd, MMM d", CultureInfo.InvariantCulture))} · <span class='task-time'>{E(TimeZoneInfo.ConvertTime(task.DueAt.Value, zone).ToString("h:mm tt", CultureInfo.InvariantCulture))}</span></span>";
    var form = task.Recurrence is not null
        ? pending.Count==0?"":$"<form method='post' action='/lists/{task.ListId}/tasks/{task.Id}/occurrences/{pending[0].Id}/complete'><input type='hidden' name='csrf' value='{session.Csrf}'><input type='hidden' name='returnTo' value='{referrer??""}'><button>Complete</button></form>"
        : completed
        ? $"<form method='post' action='/lists/{task.ListId}/tasks/{task.Id}/reopen'><input type='hidden' name='csrf' value='{session.Csrf}'><button>Reopen</button></form>"
        : $"<form method='post' action='/lists/{task.ListId}/tasks/{task.Id}/complete' class='inline'><input type='hidden' name='csrf' value='{session.Csrf}'><input type='hidden' name='returnTo' value='{referrer ?? ""}'><button>Complete</button></form>";
    if (!showCompleted && completed) return "";
    var editZone=task.Recurrence is {Enabled:true}?TimeZoneInfo.FindSystemTimeZoneById(task.Recurrence.TimeZoneId):zone;
    var scopeFields=task.Recurrence is {Enabled:true}?"<fieldset class='recurrence'><legend>Apply date/time change to</legend><label class='check-label'><input type='radio' name='scheduleScope' value='occurrence' checked><span>This occurrence only</span></label><label class='check-label'><input type='radio' name='scheduleScope' value='future'><span>This and future occurrences</span></label></fieldset>":"";
    var edit = editable ? $"<details class='task-edit'><summary class='secondary-button'>Edit</summary><form method='post' action='/lists/{task.ListId}/tasks/{task.Id}/edit'><input type='hidden' name='csrf' value='{session.Csrf}'><label>Title<input name='title' value='{E(task.Title)}' maxlength='200' required></label><label>Description<textarea name='description' maxlength='4000'>{E(task.Description)}</textarea></label><label>Due date<input type='date' name='dueDate' value='{(task.DueAt is null ? "" : TimeZoneInfo.ConvertTime(task.DueAt.Value, editZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}'></label><label>Due time<input type='time' name='dueTime' value='{(task.DueAt is null ? "" : TimeZoneInfo.ConvertTime(task.DueAt.Value, editZone).ToString("HH:mm", CultureInfo.InvariantCulture))}'></label>{scopeFields}{RecurrenceFields(task.Recurrence,editZone)}<label>Priority<select name='priority'><option value='1' {(task.Priority == 1 ? "selected" : "")}>High</option><option value='2' {(task.Priority == 2 ? "selected" : "")}>Normal</option><option value='3' {(task.Priority == 3 ? "selected" : "")}>Low</option></select></label><label class='check-label'><input type='checkbox' name='notifications' value='yes' {(task.NotificationsEnabled ? "checked" : "")}><span>Enable reminder</span></label>{ReminderFields(task.NotificationsEnabled,task.ReminderOffsetMinutes,task.ReminderLocalTime)}{(shared ? $"<label>Assign to<select name='assignee'><option value=''>Unassigned</option>{string.Join("", (members ?? []).Select(m => $"<option value='{m.Id}' {(task.AssigneeId == m.Id ? "selected" : "")}>{E(m.Email)}</option>"))}</select></label>" : "")}<button>Save task</button></form></details>" : "";
    var displayDue=task.Recurrence is null?task.DueAt:pending.FirstOrDefault()?.DueAt??task.DueAt;
    var date = displayDue is null ? "No due date" : E(TimeZoneInfo.ConvertTime(displayDue.Value, zone).ToString("ddd, MMM d", CultureInfo.InvariantCulture));
    var time = displayDue is null ? "" : E(TimeZoneInfo.ConvertTime(displayDue.Value, zone).ToString("h:mm tt", CultureInfo.InvariantCulture));
    var count=overdue.Count;var overdueDisplay=count>0?$"<p class='overdue' aria-label='Overdue'>{count} missed occurrence{(count==1?"":"s")} · overdue {Overdue(overdue[0].DueAt,now,zone)}</p>":"";
    var recurrence=task.Recurrence is null?"":$"<p>{(task.Recurrence.Enabled?E(Recurrence.Describe(task.Recurrence)):"Recurrence stopped")}{(pending.Count>0&&pending[0].DueAt>now?$" · Next {TimeZoneInfo.ConvertTime(pending[0].DueAt,zone).ToString("ddd, MMM d",CultureInfo.InvariantCulture)}":"")}</p>";
    return $"<li class='task-row {(completed ? "completed" : "")} {(count>0?"overdue-row":"")}'><div class='task-summary'><strong><a href='/lists/{task.ListId}/tasks/{task.Id}'>{E(task.Title)}</a></strong><p class='task-date'>{date}</p><p class='task-time-line'>{(time.Length == 0 ? "" : $"<span class='task-time'>{time}</span> · ")}{PriorityBadge(task.Priority)}{(task.AssigneeEmail is null ? "" : $" · {E(task.AssigneeEmail)}")}</p>{recurrence}{overdueDisplay}{(task.Description.Length == 0 ? "" : $"<p>{E(task.Description)}</p>")}{(completed ? $"<p>Completed {TimeZoneInfo.ConvertTime(task.CompletedAt!.Value, zone).ToString("g", CultureInfo.InvariantCulture)}</p>" : "")}</div><div class='task-actions'>{form}{edit}</div></li>";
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
