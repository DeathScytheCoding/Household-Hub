/// <summary>The page of a simple list and the routes that change its items.</summary>
public static class SimpleListPages
{
    private const int MaxTitleLength = 200;

    // Sends each change without leaving the page, so the phone keyboard stays open between items. Without
    // scripting, the same forms post and reload the page.
    private const string Script = """
        (function(){
          const root=document.getElementById('simple-list'),form=document.getElementById('add-item');
          const input=form.elements.title,unchecked=document.getElementById('simple-items');
          const checked=document.getElementById('simple-checked');
          const problem=document.getElementById('item-problem');
          let queue=Promise.resolve();
          function show(page){
            const next=new DOMParser().parseFromString(page,'text/html');
            const items=next.getElementById('simple-items'),done=next.getElementById('simple-checked');
            if(!items||!done)throw new Error('No list in the answer');
            const details=checked.querySelector('details'),open=details&&details.open;
            unchecked.innerHTML=items.innerHTML;
            checked.innerHTML=done.innerHTML;
            if(open&&checked.querySelector('details'))checked.querySelector('details').open=true;
          }
          function send(action,body,failed){
            queue=queue.then(function(){
              return fetch(action,{method:'POST',body:body}).then(function(answer){
                if(new URL(answer.url).pathname==='/login'){location.reload();return;}
                if(!answer.ok)throw new Error('Refused');
                return answer.text().then(show).then(function(){problem.hidden=true;});
              }).catch(function(){problem.hidden=false;if(failed)failed();});
            });
          }
          form.querySelector('button').addEventListener('pointerdown',function(event){event.preventDefault();});
          root.addEventListener('submit',function(event){
            if(event.defaultPrevented)return;
            event.preventDefault();
            const target=event.target,body=new URLSearchParams(new FormData(target));
            if(target!==form){send(target.action,body);return;}
            const text=input.value;
            input.focus();
            if(!text.trim())return;
            input.value='';
            send(target.action,body,function(){if(!input.value)input.value=text;});
          });
        })();
        """;

    /// <summary>The open items, the line that adds one, the checked items, and their script.</summary>
    public static string Body(
        AuthSession session, TaskList list, IReadOnlyList<SimpleListItem> items, bool justAdded, object? nonce)
    {
        var open = items.Where(item => !item.IsChecked).ToList();
        var done = items.Where(item => item.IsChecked).ToList();
        var csrf = $"<input type='hidden' name='csrf' value='{session.Csrf}'>";
        var rows = open.Count > 0
            ? $"<ul class='simple-items'>{string.Concat(open.Select(item => Row(list.Id, item, csrf)))}</ul>"
            : "<p class='empty-list'>Nothing on this list.</p>";
        var checkedRows = "";
        if (done.Count > 0)
        {
            checkedRows = $"<details class='checked-items'><summary>Checked ({done.Count})</summary>"
                + $"<ul class='simple-items'>{string.Concat(done.Select(item => Row(list.Id, item, csrf)))}</ul>"
                + $"<form method='post' action='/lists/{list.Id}/items/clear-checked'>{csrf}"
                + "<button class='secondary'>Clear checked</button></form></details>";
        }

        var sharing = list.IsShared ? "Shared with household" : "Personal list";
        var description = list.Description.Length == 0 ? "" : $"<p>{Encode(list.Description)}</p>";
        return $"<header class='list-heading'><div><p>{sharing}</p>{description}</div></header>"
            + $"<section id='simple-list' aria-label='Items'><div id='simple-items'>{rows}</div>"
            + $"<form id='add-item' class='add-item' method='post' action='/lists/{list.Id}/items'>{csrf}"
            + $"<input name='title' maxlength='{MaxTitleLength}' required aria-label='Add an item' "
            + $"placeholder='Add an item' autocomplete='off' enterkeyhint='enter'{(justAdded ? " autofocus" : "")}>"
            + "<button aria-label='Add'>+</button></form>"
            + $"<div id='simple-checked'>{checkedRows}</div>"
            + "<p id='item-problem' class='form-problem' role='alert' hidden>"
            + "That change was not saved. Check your connection and try again.</p></section>"
            + $"<script nonce='{nonce}'>{Script}</script>";
    }

    /// <summary>Adds the routes that change items. The list page itself is served with the other lists.</summary>
    public static void MapSimpleLists(this IEndpointRouteBuilder app, Func<IFormCollection, AuthSession, bool> validCsrf)
    {
        app.MapPost("/lists/{id:guid}/items", (Guid id, HttpContext ctx, AuthStore auth, SimpleListStore store,
            CancellationToken ct) => ChangeAsync(ctx, auth, validCsrf, ct, async (session, form) =>
            {
                var title = form["title"].ToString().Trim();
                if (title.Length is 0 or > MaxTitleLength || !RequestGuards.IsSingleLine(title))
                {
                    return Results.BadRequest("Enter an item of up to 200 characters.");
                }

                return await store.AddAsync(session, id, title, ct)
                    ? Results.Redirect($"/lists/{id}?added=1")
                    : Results.NotFound();
            }));
        app.MapPost("/lists/{id:guid}/items/{itemId:guid}/check", (Guid id, Guid itemId, HttpContext ctx,
            AuthStore auth, SimpleListStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, ct, async (session, _) =>
                Back(id, await store.SetCheckedAsync(session, id, itemId, true, ct))));
        app.MapPost("/lists/{id:guid}/items/{itemId:guid}/uncheck", (Guid id, Guid itemId, HttpContext ctx,
            AuthStore auth, SimpleListStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, ct, async (session, _) =>
                Back(id, await store.SetCheckedAsync(session, id, itemId, false, ct))));
        app.MapPost("/lists/{id:guid}/items/clear-checked", (Guid id, HttpContext ctx, AuthStore auth,
            SimpleListStore store, CancellationToken ct) =>
            ChangeAsync(ctx, auth, validCsrf, ct, async (session, _) =>
                Back(id, await store.ClearCheckedAsync(session, id, ct))));
    }

    private static IResult Back(Guid list, bool found) => found ? Results.Redirect($"/lists/{list}") : Results.NotFound();

    private static async Task<IResult> ChangeAsync(HttpContext context, AuthStore auth,
        Func<IFormCollection, AuthSession, bool> validCsrf, CancellationToken ct,
        Func<AuthSession, IFormCollection, Task<IResult>> change)
    {
        var session = await auth.FindSessionAsync(context.Request.Cookies[AuthStore.CookieName], ct);
        if (session is null)
        {
            return Results.Redirect("/login");
        }

        var form = await context.Request.ReadFormAsync(ct);
        return validCsrf(form, session) ? await change(session, form) : Results.BadRequest("Invalid request.");
    }

    private static string Row(Guid list, SimpleListItem item, string csrf)
    {
        var action = item.IsChecked ? "uncheck" : "check";
        var label = item.IsChecked ? "Put back" : "Check off";
        return $"<li><form method='post' action='/lists/{list}/items/{item.Id}/{action}'>{csrf}"
            + $"<button class='item-toggle{(item.IsChecked ? " is-checked" : "")}' title='{label}' "
            + $"aria-pressed='{(item.IsChecked ? "true" : "false")}'><span>{Encode(item.Title)}</span></button></form></li>";
    }

    private static string Encode(string value) => System.Net.WebUtility.HtmlEncode(value);
}
