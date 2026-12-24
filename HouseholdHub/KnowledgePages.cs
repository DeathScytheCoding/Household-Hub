using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Mvc;

public delegate IResult PageRenderer(HttpContext context, string title, string body, int status = 200, string? nav = null, AuthSession? session = null);

public static class KnowledgePages
{
    private const int MaxBody = 50_000;
    // Form encoding can use nine bytes for one character, so page saves need more than the app-wide 16 KB limit.
    private const long MaxPageRequest = 512 * 1024;
    private sealed record Draft(string Title, string Category, string Body, bool Shared, int Version = 0);

    public static void MapKnowledgePages(this IEndpointRouteBuilder app, PageRenderer html, Func<IFormCollection, AuthSession, bool> validCsrf, TimeZoneInfo zone)
    {
        app.MapGet("/pages", async (HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null) return SignIn(ctx);
            var query = Clip(ctx.Request.Query["q"].ToString(), 200); var category = Clip(ctx.Request.Query["category"].ToString(), 60);
            var pages = await store.SearchAsync(session, query, category, ct);
            var categories = await store.CategoriesAsync(session, ct);
            return html(ctx, "Pages", Index(pages, categories, query, category, zone), nav: "pages", session: session);
        });

        app.MapGet("/pages/new", async (HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null) return SignIn(ctx);
            return html(ctx, "New page", Editor(ctx, session, null, new("", Clip(ctx.Request.Query["category"].ToString(), 60), "", false), true, await store.CategoriesAsync(session, ct)), nav: "pages", session: session);
        });

        app.MapPost("/pages", async (HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null) return SignIn(ctx);
            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session)) return Results.BadRequest("Invalid request.");
            var draft = ReadDraft(form); var problem = Problem(draft);
            if (form["action"] == "preview" || problem is not null)
                return html(ctx, "New page", Editor(ctx, session, null, draft, true, await store.CategoriesAsync(session, ct), problem, form["action"] == "preview"), problem is null ? 200 : 400, "pages", session);
            var id = await store.CreateAsync(session, draft.Title, draft.Category, draft.Body, draft.Shared, ct);
            return id is null ? Results.NotFound() : Results.Redirect($"/pages/{id}");
        }).WithMetadata(new RequestSizeLimitAttribute(MaxPageRequest));

        app.MapGet("/pages/{id:guid}", async (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null) return SignIn(ctx);
            var page = await store.PageAsync(session, id, ct);
            if (page is null) return Results.NotFound();
            var body = $"<div class='page-meta'><p>{Visibility(page.IsShared)}{(page.Category.Length == 0 ? "" : $" · <a href='{CategoryUrl(page.Category)}'>{E(page.Category)}</a>")} · Updated {E(Local(page.UpdatedAt, zone))}{(page.UpdatedBy is null ? "" : $" by {E(page.UpdatedBy)}")}</p><a class='button-link' href='/pages/{id}/edit'>Edit page</a></div>";
            body += page.Body.Length == 0 ? "<p>This page is empty. Edit it to add details.</p>" : $"<article class='page-body'>{PageMarkup.ToHtml(page.Body)}</article>";
            body += LinkSection("Related pages", $"/pages/{id}/links", session, page.IsShared, await store.LinkedFromPageAsync(session, id, ct), await store.PickerPagesAsync(session, id, ct));
            var backlinks = await store.LinkingToPageAsync(session, id, ct); var tasks = await store.TasksForPageAsync(session, id, ct);
            if (backlinks.Count + tasks.Count > 0)
                body += "<section class='page-links'><h2>Used in</h2><ul>" + string.Concat(tasks.Select(t => $"<li><a href='/lists/{t.ListId}/tasks/{t.Id}'>{E(t.Title)}</a> <span>Task in {E(t.ListName)}</span></li>")) + string.Concat(backlinks.Select(p => $"<li><a href='/pages/{p.Id}'>{E(p.Title)}</a> <span>Page</span></li>")) + "</ul></section>";
            // The content security policy blocks inline confirm() handlers, so deletion uses a required checkbox.
            body += $"<details class='list-settings'><summary>Delete this page</summary><form method='post' action='/pages/{id}/delete'><input type='hidden' name='csrf' value='{session.Csrf}'><p>{(page.IsShared ? "This removes the page for everyone in the household." : "This removes your personal page.")} It cannot be undone.</p><label class='check-label'><input type='checkbox' name='confirm' value='yes' required><span>Yes, delete this page</span></label><button class='danger'>Delete page</button></form></details>";
            return html(ctx, page.Title, body, nav: "pages", session: session);
        });

        app.MapGet("/pages/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null) return SignIn(ctx);
            var page = await store.PageAsync(session, id, ct);
            if (page is null) return Results.NotFound();
            return html(ctx, "Edit page", Editor(ctx, session, id, new(page.Title, page.Category, page.Body, page.IsShared, page.Version), page.OwnerId == session.UserId, await store.CategoriesAsync(session, ct)), nav: "pages", session: session);
        });

        app.MapPost("/pages/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null) return SignIn(ctx);
            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session) || !int.TryParse(form["version"], NumberStyles.None, CultureInfo.InvariantCulture, out var version)) return Results.BadRequest("Invalid request.");
            var page = await store.PageAsync(session, id, ct);
            if (page is null) return Results.NotFound();
            var isOwner = page.OwnerId == session.UserId;
            var draft = ReadDraft(form) with { Version = version }; var problem = Problem(draft); var preview = form["action"] == "preview"; var status = problem is null ? 200 : 400;
            if (!preview && problem is null)
            {
                var result = await store.UpdateAsync(session, id, version, draft.Title, draft.Category, draft.Body, draft.Shared, ct);
                if (result == PageSaveResult.Saved) return Results.Redirect($"/pages/{id}");
                if (result == PageSaveResult.NotFound || await store.PageAsync(session, id, ct) is not { } latest) return Results.NotFound();
                problem = "This page changed while you were editing, so your version below is not saved yet. Open the page in another tab to compare. Saving again replaces the newer version.";
                draft = draft with { Version = latest.Version }; status = 409;
            }
            return html(ctx, "Edit page", Editor(ctx, session, id, draft, isOwner, await store.CategoriesAsync(session, ct), problem, preview), status, "pages", session);
        }).WithMetadata(new RequestSizeLimitAttribute(MaxPageRequest));

        app.MapPost("/pages/{id:guid}/delete", async (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null) return SignIn(ctx);
            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session) || form["confirm"] != "yes") return Results.BadRequest("Invalid request.");
            return await store.DeleteAsync(session, id, ct) ? Results.Redirect("/pages") : Results.NotFound();
        });

        app.MapPost("/pages/{id:guid}/links", (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
            AddLinkAsync(ctx, auth, store, html, validCsrf, $"/pages/{id}", $"/pages/{id}/links", (s, target, share) => store.LinkPageAsync(s, id, target, share, ct), ct));
        app.MapPost("/pages/{id:guid}/links/remove", (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
            RemoveLinkAsync(ctx, auth, validCsrf, $"/pages/{id}", (s, target) => store.UnlinkPageAsync(s, id, target, ct), ct));
        app.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/pages", (Guid listId, Guid taskId, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
            AddLinkAsync(ctx, auth, store, html, validCsrf, $"/lists/{listId}/tasks/{taskId}", $"/lists/{listId}/tasks/{taskId}/pages", (s, target, share) => store.LinkTaskAsync(s, listId, taskId, target, share, ct), ct));
        app.MapPost("/lists/{listId:guid}/tasks/{taskId:guid}/pages/remove", (Guid listId, Guid taskId, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
            RemoveLinkAsync(ctx, auth, validCsrf, $"/lists/{listId}/tasks/{taskId}", (s, target) => store.UnlinkTaskAsync(s, listId, taskId, target, ct), ct));
    }

    /// <summary>The linked pages and picker shown on a task or page. Callers pass only pages the member can open.</summary>
    public static string LinkSection(string heading, string action, AuthSession session, bool sourceShared, IReadOnlyList<LinkedPage> linked, IReadOnlyList<LinkedPage> available)
    {
        var linkedIds = linked.Select(p => p.Id).ToHashSet(); var choices = available.Where(p => !linkedIds.Contains(p.Id)).ToList();
        var csrf = $"<input type='hidden' name='csrf' value='{session.Csrf}'>";
        var body = $"<section class='page-links'><h2>{E(heading)}</h2>";
        if (linked.Count > 0)
            body += "<ul>" + string.Concat(linked.Select(p => $"<li><a href='/pages/{p.Id}'>{E(p.Title)}</a>{(sourceShared && !p.IsShared ? " <span class='private-note'>Private page. Other members cannot see this link.</span>" : "")}<form method='post' action='{action}/remove'>{csrf}<input type='hidden' name='page' value='{p.Id}'><button class='secondary' aria-label='Remove link to {E(p.Title)}'>Remove</button></form></li>")) + "</ul>";
        if (choices.Count > 0)
            body += $"<form class='link-picker' method='post' action='{action}'>{csrf}<label>Link a page<select name='page' required><option value=''>Choose a page</option>{string.Concat(choices.Select(p => $"<option value='{p.Id}'>{E(p.Title)}{(p.IsShared ? "" : " (personal)")}</option>"))}</select></label><button class='secondary'>Link page</button></form>";
        else if (linked.Count == 0) body += "<p>No other pages to link yet. <a href='/pages/new'>Create a page</a></p>";
        return body + "</section>";
    }

    private static async Task<IResult> AddLinkAsync(HttpContext ctx, AuthStore auth, KnowledgeStore store, PageRenderer html, Func<IFormCollection, AuthSession, bool> validCsrf, string returnTo, string action, Func<AuthSession, Guid, bool, Task<PageLinkResult>> link, CancellationToken ct)
    {
        var session = await SessionAsync(ctx, auth, ct);
        if (session is null) return SignIn(ctx);
        var form = await ctx.Request.ReadFormAsync(ct);
        if (!validCsrf(form, session) || !Guid.TryParse(form["page"], out var target)) return Results.BadRequest("Choose a page to link.");
        var result = await link(session, target, form["share"] == "yes");
        if (result == PageLinkResult.Linked) return Results.Redirect(returnTo);
        if (result == PageLinkResult.NotFound || await store.PageAsync(session, target, ct) is not { } page) return Results.NotFound();
        var body = $"<section class='next'><h2>{E(page.Title)} is private</h2><p>Only you can open this page. You are linking it from something the whole household can see, so others could not follow the link.</p><p>Sharing lets every household member read and edit the page.</p><form method='post' action='{action}'><input type='hidden' name='csrf' value='{session.Csrf}'><input type='hidden' name='page' value='{target}'><input type='hidden' name='share' value='yes'><div class='form-actions'><button>Share page and link it</button><a class='button-link secondary' href='{returnTo}'>Cancel</a></div></form></section>";
        return html(ctx, "Share this page?", body, 409, returnTo.StartsWith("/pages", StringComparison.Ordinal) ? "pages" : "lists", session);
    }

    private static async Task<IResult> RemoveLinkAsync(HttpContext ctx, AuthStore auth, Func<IFormCollection, AuthSession, bool> validCsrf, string returnTo, Func<AuthSession, Guid, Task<bool>> unlink, CancellationToken ct)
    {
        var session = await SessionAsync(ctx, auth, ct);
        if (session is null) return SignIn(ctx);
        var form = await ctx.Request.ReadFormAsync(ct);
        if (!validCsrf(form, session) || !Guid.TryParse(form["page"], out var target)) return Results.BadRequest("Invalid request.");
        return await unlink(session, target) ? Results.Redirect(returnTo) : Results.NotFound();
    }

    private static string Index(IReadOnlyList<KnowledgePageSummary> pages, IReadOnlyList<string> categories, string query, string category, TimeZoneInfo zone)
    {
        var filtered = query.Length > 0 || category.Length > 0;
        var body = $"<div class='page-meta'><p>Instructions, references, and notes for your household.</p><a class='button-link' href='/pages/new{(category.Length == 0 ? "" : $"?category={Uri.EscapeDataString(category)}")}'>New page</a></div>";
        if (pages.Count > 0 || filtered)
        {
            body += $"<form class='page-search' method='get' action='/pages' role='search'><label>Search pages<input type='search' name='q' value='{E(query)}' maxlength='200'></label>";
            if (categories.Count > 0) body += $"<label>Category<select name='category'><option value=''>All categories</option>{string.Concat(categories.Select(c => $"<option value='{E(c)}'{(string.Equals(c, category, StringComparison.OrdinalIgnoreCase) ? " selected" : "")}>{E(c)}</option>"))}</select></label>";
            body += $"<button>Search</button>{(filtered ? "<a href='/pages'>Clear</a>" : "")}</form>";
        }
        if (pages.Count == 0)
            return body + (filtered ? "<section class='next'><h2>No matching pages</h2><p>Try fewer words or another category.</p></section>" : "<section class='next'><h2>No pages yet</h2><p>Write down something your household looks up often, such as the Wi-Fi details or how to change the furnace filter.</p></section>");
        return body + "<ul class='cards'>" + string.Concat(pages.Select(p => $"<li><a href='/pages/{p.Id}'><strong>{E(p.Title)}</strong></a><p>{Visibility(p.IsShared)}{(p.Category.Length == 0 ? "" : $" · {E(p.Category)}")} · Updated {E(Local(p.UpdatedAt, zone))}</p>{Excerpt(p.Excerpt)}</li>")) + "</ul>";
    }

    private static string Editor(HttpContext ctx, AuthSession session, Guid? id, Draft draft, bool isOwner, IReadOnlyList<string> categories, string? problem = null, bool preview = false)
    {
        var action = id is null ? "/pages" : $"/pages/{id}/edit"; var cancel = id is null ? "/pages" : $"/pages/{id}";
        var body = problem is null ? "" : $"<p class='form-problem' role='alert'>{E(problem)}</p>";
        if (preview) body += $"<section class='page-preview' aria-label='Preview'><p class='eyebrow'>PREVIEW, NOT SAVED</p><article class='page-body'>{PageMarkup.ToHtml(draft.Body)}</article></section>";
        body += $"<form class='page-editor' method='post' action='{action}'><input type='hidden' name='csrf' value='{session.Csrf}'><input type='hidden' name='version' value='{draft.Version}'><label>Title<input name='title' value='{E(draft.Title)}' maxlength='200' required></label>";
        body += $"<label>Category (optional)<input name='category' value='{E(draft.Category)}' maxlength='60' list='page-categories' autocomplete='off'></label><datalist id='page-categories'>{string.Concat(categories.Select(c => $"<option value='{E(c)}'></option>"))}</datalist>";
        body += "<label for='page-text'>Page text</label><div class='format-bar' role='toolbar' aria-label='Formatting' aria-controls='page-text' hidden><button type='button' data-wrap='**'>Bold</button><button type='button' data-wrap='*'>Italic</button><button type='button' data-line='## '>Heading</button><button type='button' data-line='- '>Bullets</button><button type='button' data-line='1. '>Numbers</button><button type='button' data-link>Web link</button></div>";
        // The HTML parser drops one newline straight after the opening tag, so write one to keep the page's own.
        body += $"<textarea id='page-text' name='body' maxlength='{MaxBody}' rows='16'>\n{E(draft.Body)}</textarea>";
        body += "<details class='format-help'><summary>Formatting help</summary><p><code>**bold**</code>, <code>*italic*</code>, <code>`code`</code>, <code>[label](https://example.com)</code>. Start a line with <code># </code> for a heading, <code>- </code> for a bullet, <code>1. </code> for a number, or <code>&gt; </code> for a quote. Put <code>```</code> on the lines before and after a block of code.</p></details>";
        body += isOwner ? $"<label class='check-label'><input type='checkbox' name='shared' value='yes'{(draft.Shared ? " checked" : "")}><span>Share with household (everyone can read and edit)</span></label>" : "<p>Shared with household. Only the member who created this page can make it personal.</p>";
        body += $"<div class='form-actions'><button>Save page</button><button class='secondary' name='action' value='preview'>Preview</button><a class='button-link secondary' href='{cancel}'>Cancel</a></div></form>";
        return body + $"<script nonce='{ctx.Items["CspNonce"]}'>{EditorScript}</script>";
    }

    private const string EditorScript = """
        (function(){
          const text=document.getElementById('page-text'),bar=document.querySelector('.format-bar');bar.hidden=false;
          function put(from,to,value,selectFrom,selectTo){
            if(text.value.length-(to-from)+value.length>text.maxLength)return;
            text.focus();text.setSelectionRange(from,to);
            if(!document.execCommand('insertText',false,value))text.setRangeText(value,from,to,'end');
            text.setSelectionRange(selectFrom,selectTo);
          }
          bar.addEventListener('click',function(e){
            const b=e.target.closest('button');if(!b)return;
            const from=text.selectionStart,to=text.selectionEnd,picked=text.value.slice(from,to);
            if(b.dataset.wrap){const m=b.dataset.wrap,v=picked||'text';put(from,to,m+v+m,from+m.length,from+m.length+v.length);}
            else if(b.dataset.line){
              const start=text.value.lastIndexOf('\n',from-1)+1;let end=text.value.indexOf('\n',to);if(end<0)end=text.value.length;
              const mark=b.dataset.line,v=text.value.slice(start,end).split('\n').map((l,i)=>(mark==='1. '?(i+1)+'. ':mark)+l).join('\n');
              put(start,end,v,start+v.length,start+v.length);
            }
            else{const label=picked||'label',url='https://';put(from,to,'['+label+']('+url+')',from+label.length+3,from+label.length+3+url.length);}
          });
        })();
        """;

    private static Draft ReadDraft(IFormCollection form) => new(form["title"].ToString().Trim(), form["category"].ToString().Trim(), form["body"].ToString().Replace("\r\n", "\n").TrimEnd(), form["shared"] == "yes");

    private static string? Problem(Draft draft)
    {
        if (draft.Title.Length is 0 or > 200) return "Enter a title of up to 200 characters.";
        if (draft.Category.Length > 60) return "Use a category of up to 60 characters.";
        if (draft.Body.Length > MaxBody) return "Shorten the page text to 50,000 characters or fewer.";
        return RequestGuards.IsSingleLine(draft.Title + draft.Category) && !draft.Body.Contains('\0') ? null : "Remove unsupported characters from the page.";
    }

    private static string Excerpt(string body)
    {
        // Show the start of the page as plain text, without formatting marks.
        var text = string.Join(' ', System.Text.RegularExpressions.Regex.Replace(body, @"\[([^\[\]]+)\]\([^()\s]*\)?", "$1").Replace("*", "").Replace("`", "").Split('\n').Select(line => line.Trim().TrimStart('#', '>', '-').Trim()).Where(line => line.Length > 0));
        return text.Length == 0 ? "" : $"<p>{E(text.Length > 160 ? text[..160].TrimEnd() + "…" : text)}</p>";
    }

    private static async Task<AuthSession?> SessionAsync(HttpContext ctx, AuthStore auth, CancellationToken ct) => await auth.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    private static IResult SignIn(HttpContext ctx) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    private static string Clip(string value, int max) { value = value.Replace("\0", "").Trim(); return value.Length > max ? value[..max] : value; }
    private static string CategoryUrl(string category) => E("/pages?category=" + Uri.EscapeDataString(category));
    private static string Visibility(bool shared) => shared ? "Shared with household" : "Personal page";
    private static string Local(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
    private static string E(string value) => WebUtility.HtmlEncode(value);
}
