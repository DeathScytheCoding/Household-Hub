using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

public delegate IResult PageRenderer(HttpContext context, string title, string body, int status = 200, string? nav = null, AuthSession? session = null, IReadOnlyList<Crumb>? parents = null);

public static class KnowledgePages
{
    private const int MaxBody = 50_000;
    // Form encoding can use nine bytes for one character, so page saves need more than the app-wide 16 KB limit.
    private const long MaxPageRequest = 512 * 1024;
    // Leaves room for the form fields and multipart headers around one file of the largest allowed size.
    private const long MaxFileRequest = PageFileStore.MaxFile + 64 * 1024;
    private sealed record Draft(string Title, string Category, string Body, bool Shared, int Version = 0);

    public static void MapKnowledgePages(this IEndpointRouteBuilder app, PageRenderer html, Func<IFormCollection, AuthSession, bool> validCsrf, TimeZoneInfo zone)
    {
        app.MapGet("/pages", async (HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var query = Clip(ctx.Request.Query["q"].ToString(), 200); var category = Clip(ctx.Request.Query["category"].ToString(), 60);
            var pages = await store.SearchAsync(session, query, category, ct);
            var categories = await store.CategoriesAsync(session, ct);
            return html(ctx, "Pages", Index(pages, categories, query, category, zone), nav: "pages", session: session);
        });

        app.MapGet("/pages/new", async (HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            return html(ctx, "New page", Editor(ctx, session, null, new("", Clip(ctx.Request.Query["category"].ToString(), 60), "", false), true, await store.CategoriesAsync(session, ct)), nav: "pages", session: session, parents: []);
        });

        app.MapPost("/pages", async (HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session))
            {
                return Results.BadRequest("Invalid request.");
            }

            var draft = ReadDraft(form); var problem = Problem(draft);
            if (form["action"] == "preview" || problem is not null)
            {
                return html(ctx, "New page", Editor(ctx, session, null, draft, true, await store.CategoriesAsync(session, ct), problem, form["action"] == "preview"), problem is null ? 200 : 400, "pages", session, []);
            }

            var id = await store.CreateAsync(session, draft.Title, draft.Category, draft.Body, draft.Shared, ct);
            return id is null ? Results.NotFound() : Results.Redirect($"/pages/{id}");
        }).WithMetadata(new RequestSizeLimitAttribute(MaxPageRequest));

        // The page itself shows only what it holds. Adding files, linking pages, and deleting are part of editing it.
        app.MapGet("/pages/{id:guid}", async (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, PageFileStore files, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var page = await store.PageAsync(session, id, ct);
            if (page is null)
            {
                return Results.NotFound();
            }

            var attached = await files.ForPageAsync(session, id, ct);
            var body = $"<div class='page-meta'><p>{Visibility(page.IsShared)}{(page.Category.Length == 0 ? "" : $" · <a href='{CategoryUrl(page.Category)}'>{E(page.Category)}</a>")} · Updated {E(Local(page.UpdatedAt, zone))}{(page.UpdatedBy is null ? "" : $" by {E(page.UpdatedBy)}")}</p><a class='button-link' href='/pages/{id}/edit'>Edit page</a></div>";
            body += page.Body.Length == 0 ? "<p>This page is empty. Edit it to add details.</p>" : $"<article class='page-body'>{PageMarkup.ToHtml(page.Body, ImageUrl(id, attached))}</article>";
            if (attached.Count > 0)
            {
                body += FileSection(session, id, attached, editable: false) + $"<script nonce='{ctx.Items["CspNonce"]}'>{PdfLinkScript}</script>";
            }

            body += RelatedSection(page.IsShared, await store.LinkedFromPageAsync(session, id, ct));
            var backlinks = await store.LinkingToPageAsync(session, id, ct); var tasks = await store.TasksForPageAsync(session, id, ct);
            if (backlinks.Count + tasks.Count > 0)
            {
                body += "<section class='page-links'><h2>Used in</h2><ul>" + string.Concat(tasks.Select(t => $"<li><a href='/lists/{t.ListId}/tasks/{t.Id}'>{E(t.Title)}</a> <span>Task in {E(t.ListName)}</span></li>")) + string.Concat(backlinks.Select(p => $"<li><a href='/pages/{p.Id}'>{E(p.Title)}</a> <span>Page</span></li>")) + "</ul></section>";
            }

            return html(ctx, page.Title, body, 200, "pages", session, []);
        });

        // The editor and, below it, everything else that changes the page.
        async Task<IResult> EditViewAsync(HttpContext ctx, AuthSession session, KnowledgePage page, Draft draft, KnowledgeStore store, PageFileStore files, int status, CancellationToken ct, string? problem = null, bool preview = false, string? fileProblem = null)
        {
            var id = page.Id;
            var attached = await files.ForPageAsync(session, id, ct);
            var body = Editor(ctx, session, id, draft, page.OwnerId == session.UserId, await store.CategoriesAsync(session, ct), problem, preview, attached);
            body += "<div class='page-tools'>" + FileSection(session, id, attached, editable: true) + AddFileDialog(ctx, session, id, fileProblem);
            body += LinkSection("Related pages", $"/pages/{id}/links", session, page.IsShared, await store.LinkedFromPageAsync(session, id, ct), await store.PickerPagesAsync(session, id, ct));
            // The content security policy blocks inline confirm() handlers, so deletion uses a required checkbox.
            body += $"<details class='list-settings'><summary>Delete this page</summary><form method='post' action='/pages/{id}/delete'><input type='hidden' name='csrf' value='{session.Csrf}'><p>{(page.IsShared ? "This removes the page and its files for everyone in the household." : "This removes your personal page and its files.")} It cannot be undone.</p><label class='check-label'><input type='checkbox' name='confirm' value='yes' required><span>Yes, delete this page</span></label><button class='danger'>Delete page</button></form></details></div>";
            body += $"<script nonce='{ctx.Items["CspNonce"]}'>{KeepDraftScript}</script>";
            return html(ctx, "Edit page", body, status, "pages", session, [new(page.Title, $"/pages/{id}")]);
        }

        async Task<IResult> RefusedFileAsync(HttpContext ctx, AuthSession session, Guid id, KnowledgeStore store, PageFileStore files, string problem, int status, CancellationToken ct) =>
            await store.PageAsync(session, id, ct) is { } page
                ? await EditViewAsync(ctx, session, page, new(page.Title, page.Category, page.Body, page.IsShared, page.Version), store, files, status, ct, fileProblem: problem)
                : Results.NotFound();

        app.MapPost("/pages/{id:guid}/files", async (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, PageFileStore files, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            if (await store.PageAsync(session, id, ct) is null)
            {
                return Results.NotFound();
            }

            PageFileResult result;
            try
            {
                // Stream the file straight to its folder. Buffering the form would fill the container's small /tmp.
                if (!MediaTypeHeaderValue.TryParse(ctx.Request.ContentType, out var type) || !type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase) || HeaderUtilities.RemoveQuotes(type.Boundary) is not { Length: > 0 and <= 70 } boundary)
                {
                    return Results.BadRequest("Invalid request.");
                }

                var reader = new MultipartReader(boundary.Value!, ctx.Request.Body) { BodyLengthLimit = 1024 };
                // The token must come before the file, so nothing is stored for a forged request.
                var token = (await reader.ReadNextSectionAsync(ct))?.AsFormDataSection();
                if (token?.Name != "csrf")
                {
                    return Results.BadRequest("Invalid request.");
                }

                if (!validCsrf(new FormCollection(new() { ["csrf"] = await token.GetValueAsync(ct) }), session))
                {
                    return Results.BadRequest("Invalid request.");
                }

                reader.BodyLengthLimit = null;
                var file = (await reader.ReadNextSectionAsync(ct))?.AsFileSection();
                if (file?.Name != "file" || file.FileStream is null)
                {
                    return Results.BadRequest("Invalid request.");
                }

                result = await files.AddAsync(session, id, file.FileName, file.FileStream, ct);
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { result = PageFileResult.TooLarge; }
            catch (InvalidDataException) { return Results.BadRequest("Invalid request."); }
            return result switch
            {
                PageFileResult.Saved => Results.Redirect($"/pages/{id}/edit#files"),
                PageFileResult.NotFound => Results.NotFound(),
                PageFileResult.TooLarge => await RefusedFileAsync(ctx, session, id, store, files, "That file is larger than 10 MB. Choose a smaller one.", 413, ct),
                PageFileResult.StorageFull => await RefusedFileAsync(ctx, session, id, store, files, "The household's 2 GB of file space is full. Remove files you no longer need, then try again.", 507, ct),
                PageFileResult.Empty => await RefusedFileAsync(ctx, session, id, store, files, "Choose a file that is not empty.", 400, ct),
                PageFileResult.Damaged => await RefusedFileAsync(ctx, session, id, store, files, "That image looks damaged, so it was not saved. Open it on your device, save a new copy, then upload the copy.", 400, ct),
                _ => await RefusedFileAsync(ctx, session, id, store, files, "Choose a JPEG, PNG, WebP, or GIF image, or a PDF. Other types are not accepted, even if they are renamed.", 415, ct)
            };
        }).WithMetadata(new RequestSizeLimitAttribute(MaxFileRequest), new FileUploadAttribute()).RequireRateLimiting(RequestGuards.UploadPolicy);

        app.MapGet("/pages/{id:guid}/files/{fileId:guid}", async (Guid id, Guid fileId, HttpContext ctx, AuthStore auth, PageFileStore files, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var file = await files.FileAsync(session, id, fileId, ct);
            if (file is null || !File.Exists(files.PathFor(file.Id)))
            {
                return Results.NotFound();
            }

            var disposition = new ContentDispositionHeaderValue(file.IsImage ? "inline" : "attachment");
            disposition.SetHttpFileName(file.Name);
            ctx.Response.Headers.ContentDisposition = disposition.ToString();
            ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'; sandbox";
            // Browsers may keep a copy but must ask again each time, so access is checked on every view.
            ctx.Response.Headers.CacheControl = "private, no-cache";
            return Results.File(files.PathFor(file.Id), file.ContentType, entityTag: new EntityTagHeaderValue($"\"{file.Id:N}\""), enableRangeProcessing: true);
        });

        // An installed app has no back button, so a bare file in its window would trap the member. This page has one.
        app.MapGet("/pages/{id:guid}/files/{fileId:guid}/view", async (Guid id, Guid fileId, HttpContext ctx, AuthStore auth, KnowledgeStore store, PageFileStore files, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            if (await store.PageAsync(session, id, ct) is not { } page || await files.FileAsync(session, id, fileId, ct) is not { } file)
            {
                return Results.NotFound();
            }

            return html(ctx, file.Name, FileView(ctx, id, file), nav: "pages", session: session, parents: [new(page.Title, $"/pages/{id}")]);
        });

        app.MapPost("/pages/{id:guid}/files/{fileId:guid}/remove", async (Guid id, Guid fileId, HttpContext ctx, AuthStore auth, PageFileStore files, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session) || form["confirm"] != "yes")
            {
                return Results.BadRequest("Invalid request.");
            }

            if (!await files.RemoveAsync(session, id, fileId, ct))
            {
                return Results.NotFound();
            }

            await files.DeleteQueuedAsync(ct);
            return Results.Redirect($"/pages/{id}/edit#files");
        });

        app.MapGet("/pages/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, PageFileStore files, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var page = await store.PageAsync(session, id, ct);
            if (page is null)
            {
                return Results.NotFound();
            }

            return await EditViewAsync(ctx, session, page, new(page.Title, page.Category, page.Body, page.IsShared, page.Version), store, files, 200, ct);
        });

        app.MapPost("/pages/{id:guid}/edit", async (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, PageFileStore files, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session) || !int.TryParse(form["version"], NumberStyles.None, CultureInfo.InvariantCulture, out var version))
            {
                return Results.BadRequest("Invalid request.");
            }

            var page = await store.PageAsync(session, id, ct);
            if (page is null)
            {
                return Results.NotFound();
            }

            var draft = ReadDraft(form) with { Version = version }; var problem = Problem(draft); var preview = form["action"] == "preview"; var status = problem is null ? 200 : 400;
            if (!preview && problem is null)
            {
                var result = await store.UpdateAsync(session, id, version, draft.Title, draft.Category, draft.Body, draft.Shared, ct);
                if (result == PageSaveResult.Saved)
                {
                    return Results.Redirect($"/pages/{id}");
                }

                if (result == PageSaveResult.NotFound || await store.PageAsync(session, id, ct) is not { } latest)
                {
                    return Results.NotFound();
                }

                problem = "This page changed while you were editing, so your version below is not saved yet. Open the page in another tab to compare. Saving again replaces the newer version.";
                draft = draft with { Version = latest.Version }; status = 409;
            }
            return await EditViewAsync(ctx, session, page, draft, store, files, status, ct, problem, preview);
        }).WithMetadata(new RequestSizeLimitAttribute(MaxPageRequest));

        app.MapPost("/pages/{id:guid}/delete", async (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, PageFileStore files, CancellationToken ct) =>
        {
            var session = await SessionAsync(ctx, auth, ct);
            if (session is null)
            {
                return SignIn(ctx);
            }

            var form = await ctx.Request.ReadFormAsync(ct);
            if (!validCsrf(form, session) || form["confirm"] != "yes")
            {
                return Results.BadRequest("Invalid request.");
            }

            if (!await store.DeleteAsync(session, id, ct))
            {
                return Results.NotFound();
            }

            await files.DeleteQueuedAsync(ct);
            return Results.Redirect("/pages");
        });

        app.MapPost("/pages/{id:guid}/links", (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
            AddLinkAsync(ctx, auth, store, html, validCsrf, $"/pages/{id}/edit#links", $"/pages/{id}/links", (s, target, share) => store.LinkPageAsync(s, id, target, share, ct), ct));
        app.MapPost("/pages/{id:guid}/links/remove", (Guid id, HttpContext ctx, AuthStore auth, KnowledgeStore store, CancellationToken ct) =>
            RemoveLinkAsync(ctx, auth, validCsrf, $"/pages/{id}/edit#links", (s, target) => store.UnlinkPageAsync(s, id, target, ct), ct));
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
        var body = $"<section class='page-links' id='links'><h2>{E(heading)}</h2>";
        if (linked.Count > 0)
        {
            body += "<ul>" + string.Concat(linked.Select(p => $"<li><a href='/pages/{p.Id}'>{E(p.Title)}</a>{(sourceShared && !p.IsShared ? " <span class='private-note'>Private page. Other members cannot see this link.</span>" : "")}<form method='post' action='{action}/remove'>{csrf}<input type='hidden' name='page' value='{p.Id}'><button class='secondary' aria-label='Remove link to {E(p.Title)}'>Remove</button></form></li>")) + "</ul>";
        }

        if (choices.Count > 0)
        {
            body += $"<form class='link-picker' method='post' action='{action}'>{csrf}<label>Link a page<select name='page' required><option value=''>Choose a page</option>{string.Concat(choices.Select(p => $"<option value='{p.Id}'>{E(p.Title)}{(p.IsShared ? "" : " (personal)")}</option>"))}</select></label><button class='secondary'>Link page</button></form>";
        }
        else if (linked.Count == 0)
        {
            body += "<p>No other pages to link yet. <a href='/pages/new'>Create a page</a></p>";
        }

        return body + "</section>";
    }

    /// <summary>The pages that a page links to, or nothing, so that a page without links stays clean.</summary>
    private static string RelatedSection(bool sourceShared, IReadOnlyList<LinkedPage> linked) => linked.Count == 0 ? "" :
        "<section class='page-links'><h2>Related pages</h2><ul>" + string.Concat(linked.Select(p =>
            $"<li><a href='/pages/{p.Id}'>{E(p.Title)}</a>{(sourceShared && !p.IsShared ? " <span class='private-note'>Private page. Other members cannot see this link.</span>" : "")}</li>")) + "</ul></section>";

    private static async Task<IResult> AddLinkAsync(HttpContext ctx, AuthStore auth, KnowledgeStore store, PageRenderer html, Func<IFormCollection, AuthSession, bool> validCsrf, string returnTo, string action, Func<AuthSession, Guid, bool, Task<PageLinkResult>> link, CancellationToken ct)
    {
        var session = await SessionAsync(ctx, auth, ct);
        if (session is null)
        {
            return SignIn(ctx);
        }

        var form = await ctx.Request.ReadFormAsync(ct);
        if (!validCsrf(form, session) || !Guid.TryParse(form["page"], out var target))
        {
            return Results.BadRequest("Choose a page to link.");
        }

        var result = await link(session, target, form["share"] == "yes");
        if (result == PageLinkResult.Linked)
        {
            return Results.Redirect(returnTo);
        }

        if (result == PageLinkResult.NotFound || await store.PageAsync(session, target, ct) is not { } page)
        {
            return Results.NotFound();
        }

        var body = $"<section class='next'><h2>{E(page.Title)} is private</h2><p>Only you can open this page. You are linking it from something the whole household can see, so others could not follow the link.</p><p>Sharing lets every household member read and edit the page.</p><form method='post' action='{action}'><input type='hidden' name='csrf' value='{session.Csrf}'><input type='hidden' name='page' value='{target}'><input type='hidden' name='share' value='yes'><div class='form-actions'><button>Share page and link it</button><a class='button-link secondary' href='{returnTo}'>Cancel</a></div></form></section>";
        return html(ctx, "Share this page?", body, 409, returnTo.StartsWith("/pages", StringComparison.Ordinal) ? "pages" : "lists", session, []);
    }

    private static async Task<IResult> RemoveLinkAsync(HttpContext ctx, AuthStore auth, Func<IFormCollection, AuthSession, bool> validCsrf, string returnTo, Func<AuthSession, Guid, Task<bool>> unlink, CancellationToken ct)
    {
        var session = await SessionAsync(ctx, auth, ct);
        if (session is null)
        {
            return SignIn(ctx);
        }

        var form = await ctx.Request.ReadFormAsync(ct);
        if (!validCsrf(form, session) || !Guid.TryParse(form["page"], out var target))
        {
            return Results.BadRequest("Invalid request.");
        }

        return await unlink(session, target) ? Results.Redirect(returnTo) : Results.NotFound();
    }

    private static string Index(IReadOnlyList<KnowledgePageSummary> pages, IReadOnlyList<string> categories, string query, string category, TimeZoneInfo zone)
    {
        var filtered = query.Length > 0 || category.Length > 0;
        var body = $"<div class='page-meta'><p>Instructions, references, and notes for your household.</p><a class='button-link' href='/pages/new{(category.Length == 0 ? "" : $"?category={Uri.EscapeDataString(category)}")}'>New page</a></div>";
        if (pages.Count > 0 || filtered)
        {
            body += $"<form class='page-search' method='get' action='/pages' role='search'><label>Search pages<input type='search' name='q' value='{E(query)}' maxlength='200'></label>";
            if (categories.Count > 0)
            {
                body += $"<label>Category<select name='category'><option value=''>All categories</option>{string.Concat(categories.Select(c => $"<option value='{E(c)}'{(string.Equals(c, category, StringComparison.OrdinalIgnoreCase) ? " selected" : "")}>{E(c)}</option>"))}</select></label>";
            }

            body += $"<button>Search</button>{(filtered ? "<a href='/pages'>Clear</a>" : "")}</form>";
        }
        if (pages.Count == 0)
        {
            return body + (filtered ? "<section class='next'><h2>No matching pages</h2><p>Try fewer words or another category.</p></section>" : "<section class='next'><h2>No pages yet</h2><p>Write down something your household looks up often, such as the Wi-Fi details or how to change the furnace filter.</p></section>");
        }

        return body + "<ul class='cards'>" + string.Concat(pages.Select(p => $"<li><a href='/pages/{p.Id}'><strong>{E(p.Title)}</strong></a><p>{Visibility(p.IsShared)}{(p.Category.Length == 0 ? "" : $" · {E(p.Category)}")} · Updated {E(Local(p.UpdatedAt, zone))}</p>{Excerpt(p.Excerpt)}</li>")) + "</ul>";
    }

    private static string Editor(HttpContext ctx, AuthSession session, Guid? id, Draft draft, bool isOwner, IReadOnlyList<string> categories, string? problem = null, bool preview = false, IReadOnlyList<PageFile>? files = null)
    {
        var action = id is null ? "/pages" : $"/pages/{id}/edit"; var cancel = id is null ? "/pages" : $"/pages/{id}";
        var body = problem is null ? "" : $"<p class='form-problem' role='alert'>{E(problem)}</p>";
        if (preview)
        {
            body += $"<section class='page-preview' aria-label='Preview'><p class='eyebrow'>PREVIEW, NOT SAVED</p><article class='page-body'>{PageMarkup.ToHtml(draft.Body, id is { } pageId ? ImageUrl(pageId, files ?? []) : null)}</article></section>";
        }

        body += $"<form class='page-editor' method='post' action='{action}'><input type='hidden' name='csrf' value='{session.Csrf}'><input type='hidden' name='version' value='{draft.Version}'><label>Title<input name='title' value='{E(draft.Title)}' maxlength='200' required></label>";
        body += $"<label>Category (optional)<input name='category' value='{E(draft.Category)}' maxlength='60' list='page-categories' autocomplete='off'></label><datalist id='page-categories'>{string.Concat(categories.Select(c => $"<option value='{E(c)}'></option>"))}</datalist>";
        body += "<label for='page-text'>Page text</label><div class='format-bar' role='toolbar' aria-label='Formatting' aria-controls='page-text' hidden><button type='button' data-wrap='**'>Bold</button><button type='button' data-wrap='*'>Italic</button><button type='button' data-line='## '>Heading</button><button type='button' data-line='- '>Bullets</button><button type='button' data-line='1. '>Numbers</button><button type='button' data-link>Web link</button>" + ImagePicker(files ?? []) + "</div>";
        if (id is null)
        {
            body += "<p class='field-hint'>Save the page first, then add images and links to it.</p>";
        }
        // The HTML parser drops one newline straight after the opening tag, so write one to keep the page's own.
        body += $"<textarea id='page-text' name='body' maxlength='{MaxBody}' rows='16'>\n{E(draft.Body)}</textarea>";
        body += "<details class='format-help'><summary>Formatting help</summary><p><code>**bold**</code>, <code>*italic*</code>, <code>`code`</code>, <code>[label](https://example.com)</code>. Start a line with <code># </code> for a heading, <code>- </code> for a bullet, <code>1. </code> for a number, or <code>&gt; </code> for a quote. Put <code>```</code> on the lines before and after a block of code. To place an image, add it with <strong>Add images</strong> below, then choose it from <strong>Insert image</strong>.</p></details>";
        body += isOwner ? $"<label class='check-label'><input type='checkbox' name='shared' value='yes'{(draft.Shared ? " checked" : "")}><span>Share with household (everyone can read and edit)</span></label>" : "<p>Shared with household. Only the member who created this page can make it personal.</p>";
        body += $"<div class='form-actions'><button>Save page</button><button class='secondary' name='action' value='preview'>Preview</button><a class='button-link secondary' href='{cancel}'>Cancel</a></div></form>";
        return body + $"<script nonce='{ctx.Items["CspNonce"]}'>{EditorScript}</script>";
    }

    private static Func<Guid, string?> ImageUrl(Guid page, IReadOnlyList<PageFile> files) => file => files.Any(f => f.Id == file && f.IsImage) ? $"/pages/{page}/files/{file}" : null;

    private static string ImagePicker(IReadOnlyList<PageFile> files)
    {
        var images = files.Where(f => f.IsImage).ToList();
        // Brackets would end the image description early.
        return images.Count == 0 ? "" : $"<select aria-label='Insert image'><option value=''>Insert image</option>{string.Concat(images.Select(f => $"<option value='{f.Id}' data-alt='{E(Path.GetFileNameWithoutExtension(f.Name).Replace('[', '(').Replace(']', ')'))}'>{E(f.Name)}</option>"))}</select>";
    }

    /// <summary>
    /// The page's files. While editing, each one can be removed and more can be added. Otherwise the list is only
    /// for opening them.
    /// </summary>
    private static string FileSection(AuthSession session, Guid page, IReadOnlyList<PageFile> files, bool editable)
    {
        var add = editable ? $"<p><a class='button-link secondary' href='/pages/{page}/edit?add=file' id='add-file-open'>Add images</a></p>" : "";
        var csrf = $"<input type='hidden' name='csrf' value='{session.Csrf}'>";
        return "<section class='page-links page-files' id='files'><h2>Images and files</h2>" + add + "<ul>" + string.Concat(files.Select(f =>
            {
                var url = $"/pages/{page}/files/{f.Id}";
                var open = f.IsImage ? $"<a class='file-thumb' href='{url}/view' tabindex='-1' aria-hidden='true'><img src='{url}' alt='' loading='lazy'></a><a href='{url}/view'>{E(f.Name)}</a>" : $"<span class='file-thumb' aria-hidden='true'>PDF</span><a href='{url}' data-pdf>{E(f.Name)}</a>";
                var remove = editable ? $"<details class='file-remove'><summary aria-label='Remove {E(f.Name)}'>Remove</summary><form method='post' action='{url}/remove'>{csrf}<input type='hidden' name='confirm' value='yes'><p>This deletes the file for good.</p><button class='danger'>Delete file</button></form></details>" : "";
                return $"<li>{open} <span>{E(FileSize(f.Size))}</span>{remove}</li>";
            })) + "</ul></section>";
    }

    /// <summary>One file on a page of the app, with the usual way back.</summary>
    private static string FileView(HttpContext ctx, Guid page, PageFile file)
    {
        var url = $"/pages/{page}/files/{file.Id}";
        return file.IsImage
            ? $"<div class='file-view'><img src='{url}' alt='{E(file.Name)}'></div>"
            : $"<p>PDF, {E(FileSize(file.Size))}</p><p><a class='button-link' id='open-pdf' href='{url}' data-name='{E(file.Name)}'>"
                + $"Download PDF</a></p><p id='pdf-state' role='status'></p><script nonce='{ctx.Items["CspNonce"]}'>{PdfScript}</script>";
    }

    /// <summary>
    /// The form for adding a file. The page opens it as a dialog. Without JavaScript, "Add images" loads the page again
    /// with the form open. After a refused file it is open too, with the reason.
    /// </summary>
    private static string AddFileDialog(HttpContext ctx, AuthSession session, Guid page, string? problem)
    {
        var open = problem is not null || ctx.Request.Query["add"] == "file";
        var reason = problem is null ? "" : $"<p class='form-problem' role='alert'>{E(problem)}</p>";
        return $"<dialog id='add-file' aria-labelledby='add-file-title'{(open ? " open" : "")}><div>"
            + $"<h2 id='add-file-title'>Add images or files</h2>{reason}"
            + $"<form class='file-upload' method='post' action='/pages/{page}/files' enctype='multipart/form-data'>"
            + $"<input type='hidden' name='csrf' value='{session.Csrf}'><label>Choose an image or PDF, up to 10&nbsp;MB"
            + $"<input type='file' name='file' accept='{PageFileType.Accept}' required></label>"
            + $"<div class='form-actions'><button>Upload</button><a class='button-link secondary' href='/pages/{page}/edit'>Cancel</a></div>"
            + $"</form></div></dialog><script nonce='{ctx.Items["CspNonce"]}'>{PdfLinkScript}{UploadScript}</script>";
    }

    private static string FileSize(long bytes) => bytes >= 1024 * 1024 ? (bytes / 1048576d).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : Math.Max(1, bytes / 1024) + " KB";

    // Only an installed iPhone or iPad app has navigator.standalone set to true. There, a downloaded PDF replaces the
    // whole app with no way back, so the file goes to the share sheet instead, which can preview, print, or save it.
    private const string PdfScript = """
        (function(){
          if(navigator.standalone!==true)return;
          const link=document.getElementById('open-pdf'),state=document.getElementById('pdf-state');let file=null;
          link.addEventListener('click',function(e){
            e.preventDefault();
            // Closing the share sheet counts as an error, but nothing went wrong.
            if(file)navigator.share({files:[file]}).catch(function(){});
          });
          link.textContent='Open PDF';state.textContent='Loading…';
          // The share sheet opens only straight after a tap, so the file has to be ready before it.
          fetch(link.href).then(function(answer){
            if(!answer.ok||answer.headers.get('Content-Type')!=='application/pdf')throw new Error();
            return answer.blob();
          }).then(function(contents){
            const ready=new File([contents],link.dataset.name,{type:'application/pdf'});
            if(!navigator.canShare||!navigator.canShare({files:[ready]}))throw new Error();
            file=ready;state.textContent='';
          }).catch(function(){state.textContent='This PDF cannot be opened inside the app. Open Household Hub in Safari to read it.';});
        })();
        """;

    // The installed iPhone app opens a PDF on its own page, so that a download cannot replace the app.
    private const string PdfLinkScript = """
        if(navigator.standalone===true)document.querySelectorAll('[data-pdf]').forEach(function(link){link.href+='/view';});

        """;

    // Adding a file or a link, or opening one, leaves the editor. What was typed is kept for the way back. The version
    // is kept with it, so saving still warns when someone else changed the page in the meantime.
    private const string KeepDraftScript = """
        (function(){
          const form=document.querySelector('.page-editor'),key='draft:'+form.getAttribute('action');
          const names=['version','title','category','body','shared'];
          const kept=JSON.parse(sessionStorage.getItem(key)||'null');
          sessionStorage.removeItem(key);
          // An old copy would be from an earlier visit that was abandoned.
          if(kept&&Date.now()-kept.at<600000)names.forEach(function(name){
            const field=form.elements[name];
            if(!field||!(name in kept))return;
            if(field.type==='checkbox')field.checked=kept[name];else field.value=kept[name];
          });
          function keep(){
            const values={at:Date.now()};
            names.forEach(function(name){
              const field=form.elements[name];
              if(field)values[name]=field.type==='checkbox'?field.checked:field.value;
            });
            sessionStorage.setItem(key,JSON.stringify(values));
          }
          const tools=document.querySelector('.page-tools');
          tools.addEventListener('submit',keep);
          tools.addEventListener('click',function(e){
            const link=e.target.closest('a[href]');
            if(link&&link.id!=='add-file-open'&&!link.closest('dialog'))keep();
          });
        })();
        """;

    private const string UploadScript = """
        (function(){
          const dialog=document.getElementById('add-file');
          // A dialog that the server already opened has no backdrop until it is opened again as a modal one.
          if(dialog.open){dialog.close();dialog.showModal();}
          document.getElementById('add-file-open').addEventListener('click',function(e){e.preventDefault();dialog.showModal();});
          dialog.querySelector('a').addEventListener('click',function(e){e.preventDefault();dialog.close();});
          dialog.addEventListener('click',function(e){if(e.target===dialog)dialog.close();});
          const form=document.querySelector('.file-upload'),input=form.querySelector('input[type=file]'),button=form.querySelector('button');
          input.addEventListener('change',function(){
            const file=input.files[0];
            input.setCustomValidity(file&&file.size>10485760?'This file is larger than 10 MB. Choose a smaller one.':'');
            input.reportValidity();
          });
          form.addEventListener('submit',function(){button.disabled=true;button.textContent='Uploading…';});
          // Going back in the browser can bring the page back with the button still disabled.
          window.addEventListener('pageshow',function(){button.disabled=false;button.textContent='Upload';});
        })();
        """;

    private const string EditorScript = """
        (function(){
          const text=document.getElementById('page-text'),bar=document.querySelector('.format-bar');bar.hidden=false;
          function put(from,to,value,selectFrom,selectTo){
            if(text.value.length-(to-from)+value.length>text.maxLength)return;
            text.focus();text.setSelectionRange(from,to);
            if(!document.execCommand('insertText',false,value))text.setRangeText(value,from,to,'end');
            text.setSelectionRange(selectFrom,selectTo);
          }
          const images=bar.querySelector('select');
          if(images)images.addEventListener('change',function(){
            const option=images.selectedOptions[0];if(!option.value)return;
            const at=text.selectionEnd,lead=at>0&&text.value[at-1]!=='\n'?'\n':'',v=lead+'!['+option.dataset.alt+'](file:'+option.value+')';put(at,at,v,at+v.length,at+v.length);images.value='';
          });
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
        if (draft.Title.Length is 0 or > 200)
        {
            return "Enter a title of up to 200 characters.";
        }

        if (draft.Category.Length > 60)
        {
            return "Use a category of up to 60 characters.";
        }

        if (draft.Body.Length > MaxBody)
        {
            return "Shorten the page text to 50,000 characters or fewer.";
        }

        return RequestGuards.IsSingleLine(draft.Title + draft.Category) && !draft.Body.Contains('\0') ? null : "Remove unsupported characters from the page.";
    }

    private static string Excerpt(string body)
    {
        // Show the start of the page as plain text, without images or formatting marks.
        body = System.Text.RegularExpressions.Regex.Replace(body, @"!\[[^\[\]]*\]\([^()\s]*\)?", "");
        var text = string.Join(' ', System.Text.RegularExpressions.Regex.Replace(body, @"\[([^\[\]]+)\]\([^()\s]*\)?", "$1").Replace("*", "").Replace("`", "").Split('\n').Select(line => line.Trim().TrimStart('#', '>', '-').Trim()).Where(line => line.Length > 0));
        return text.Length == 0 ? "" : $"<p>{E(text.Length > 160 ? text[..160].TrimEnd() + "…" : text)}</p>";
    }

    internal static async Task<AuthSession?> SessionAsync(HttpContext ctx, AuthStore auth, CancellationToken ct) => await auth.FindSessionAsync(ctx.Request.Cookies[AuthStore.CookieName], ct);
    internal static IResult SignIn(HttpContext ctx) { AuthStore.ClearCookie(ctx); return Results.Redirect("/login"); }
    private static string Clip(string value, int max) { value = value.Replace("\0", "").Trim(); return value.Length > max ? value[..max] : value; }
    private static string CategoryUrl(string category) => E("/pages?category=" + Uri.EscapeDataString(category));
    private static string Visibility(bool shared) => shared ? "Shared with household" : "Personal page";
    private static string Local(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
    private static string E(string value) => WebUtility.HtmlEncode(value);
}
