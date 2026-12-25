using Npgsql;

public sealed record KnowledgePage(Guid Id, Guid? OwnerId, string Title, string Category, string Body, bool IsShared, int Version, DateTimeOffset UpdatedAt, string? UpdatedBy);
public sealed record KnowledgePageSummary(Guid Id, string Title, string Category, string Excerpt, bool IsShared, DateTimeOffset UpdatedAt);
public sealed record LinkedPage(Guid Id, string Title, bool IsShared);
public sealed record LinkedTask(Guid Id, Guid ListId, string Title, string ListName);
public enum PageSaveResult { Saved, NotFound, Conflict }
public enum PageLinkResult { Linked, NotFound, PrivateTarget }

public sealed class KnowledgeStore(string? connectionString)
{
    // Every query that returns or changes a page applies this rule: shared pages, plus the member's own personal pages.
    public const string VisiblePage = "(p.is_shared OR (p.owner_id=@user AND EXISTS(SELECT 1 FROM householdhub.users owner WHERE owner.id=p.owner_id AND owner.removed_at IS NULL)))";
    private const string VisibleTaskList = "(l.is_shared OR (l.owner_id=@user AND EXISTS(SELECT 1 FROM householdhub.users owner WHERE owner.id=l.owner_id AND owner.removed_at IS NULL)))";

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

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Callers build the SQL only from constants in this class. Every value is a parameter.")]
    private static NpgsqlCommand Command(NpgsqlConnection c, string sql, NpgsqlTransaction? tx, params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, c, tx);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    public async Task<IReadOnlyList<KnowledgePageSummary>> SearchAsync(AuthSession s, string query, string category, CancellationToken ct)
    {
        // Each word must appear somewhere in the page. Matching is literal, so escape LIKE wildcards.
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(10)
            .Select(term => "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%").ToArray();
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"""
            SELECT p.id,p.title,p.category,left(p.body,400),p.is_shared,p.updated_at FROM householdhub.knowledge_pages p
            WHERE {VisiblePage} AND (@category='' OR lower(p.category)=lower(@category))
              AND NOT EXISTS(SELECT 1 FROM unnest(@terms) term WHERE NOT (p.title ILIKE term OR p.category ILIKE term OR p.body ILIKE term))
            ORDER BY (SELECT count(*) FROM unnest(@terms) term WHERE p.title ILIKE term) DESC,lower(p.title),p.id LIMIT 200
            """, null, ("user", s.UserId), ("category", category), ("terms", terms));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<KnowledgePageSummary>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.GetFieldValue<DateTimeOffset>(5)));
        }

        return rows;
    }

    public async Task<IReadOnlyList<string>> CategoriesAsync(AuthSession s, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"SELECT min(p.category) FROM householdhub.knowledge_pages p WHERE p.category<>'' AND {VisiblePage} GROUP BY lower(p.category) ORDER BY lower(p.category)", null, ("user", s.UserId));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<string>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(r.GetString(0));
        }

        return rows;
    }

    public async Task<KnowledgePage?> PageAsync(AuthSession s, Guid id, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"SELECT p.id,p.owner_id,p.title,p.category,p.body,p.is_shared,p.version,p.updated_at,CASE WHEN u.removed_at IS NULL THEN u.email END FROM householdhub.knowledge_pages p LEFT JOIN householdhub.users u ON u.id=p.updated_by WHERE p.id=@id AND {VisiblePage}", null, ("id", id), ("user", s.UserId));
        await using var r = await q.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetGuid(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetInt32(6), r.GetFieldValue<DateTimeOffset>(7), r.IsDBNull(8) ? null : r.GetString(8)) : null;
    }

    public async Task<Guid?> CreateAsync(AuthSession s, string title, string category, string body, bool shared, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, "INSERT INTO householdhub.knowledge_pages(id,owner_id,title,category,body,is_shared,updated_by) SELECT @id,@user,@title,@category,@body,@shared,@user WHERE EXISTS(SELECT 1 FROM householdhub.users WHERE id=@user AND removed_at IS NULL) RETURNING id", null,
            ("id", Guid.NewGuid()), ("user", s.UserId), ("title", title), ("category", category), ("body", body), ("shared", shared));
        return await q.ExecuteScalarAsync(ct) as Guid?;
    }

    /// <summary>Saves an edit made against <paramref name="version"/>. Only the owner's choice of visibility is applied.</summary>
    public async Task<PageSaveResult> UpdateAsync(AuthSession s, Guid id, int version, string title, string category, string body, bool shared, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"UPDATE householdhub.knowledge_pages p SET title=@title,category=@category,body=@body,is_shared=CASE WHEN p.owner_id=@user THEN @shared ELSE p.is_shared END,version=p.version+1,updated_by=@user,updated_at=now() WHERE p.id=@id AND p.version=@version AND {VisiblePage}", null,
            ("id", id), ("user", s.UserId), ("version", version), ("title", title), ("category", category), ("body", body), ("shared", shared));
        if (await q.ExecuteNonQueryAsync(ct) == 1)
        {
            return PageSaveResult.Saved;
        }

        return await PageAsync(s, id, ct) is null ? PageSaveResult.NotFound : PageSaveResult.Conflict;
    }

    public async Task<bool> DeleteAsync(AuthSession s, Guid id, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"DELETE FROM householdhub.knowledge_pages p WHERE p.id=@id AND {VisiblePage}", null, ("id", id), ("user", s.UserId));
        return await q.ExecuteNonQueryAsync(ct) == 1;
    }

    public Task<IReadOnlyList<LinkedPage>> LinkedFromPageAsync(AuthSession s, Guid page, CancellationToken ct) =>
        LinkedPagesAsync(s, "JOIN householdhub.knowledge_page_links k ON k.target_page_id=p.id WHERE k.source_page_id=@id", page, ct);
    public Task<IReadOnlyList<LinkedPage>> LinkingToPageAsync(AuthSession s, Guid page, CancellationToken ct) =>
        LinkedPagesAsync(s, "JOIN householdhub.knowledge_page_links k ON k.source_page_id=p.id WHERE k.target_page_id=@id", page, ct);
    public Task<IReadOnlyList<LinkedPage>> LinkedFromTaskAsync(AuthSession s, Guid task, CancellationToken ct) =>
        LinkedPagesAsync(s, "JOIN householdhub.task_page_links k ON k.page_id=p.id WHERE k.task_id=@id", task, ct);
    /// <summary>Pages the member can open, for the link picker.</summary>
    public Task<IReadOnlyList<LinkedPage>> PickerPagesAsync(AuthSession s, Guid except, CancellationToken ct) =>
        LinkedPagesAsync(s, "WHERE p.id<>@id", except, ct);

    private async Task<IReadOnlyList<LinkedPage>> LinkedPagesAsync(AuthSession s, string source, Guid id, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"SELECT p.id,p.title,p.is_shared FROM householdhub.knowledge_pages p {source} AND {VisiblePage} ORDER BY lower(p.title),p.id", null, ("id", id), ("user", s.UserId));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<LinkedPage>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(new(r.GetGuid(0), r.GetString(1), r.GetBoolean(2)));
        }

        return rows;
    }

    public async Task<IReadOnlyList<LinkedTask>> TasksForPageAsync(AuthSession s, Guid page, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"SELECT t.id,t.list_id,t.title,l.name FROM householdhub.task_page_links k JOIN householdhub.tasks t ON t.id=k.task_id JOIN householdhub.task_lists l ON l.id=t.list_id WHERE k.page_id=@id AND {VisibleTaskList} ORDER BY lower(t.title),t.id", null, ("id", page), ("user", s.UserId));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<LinkedTask>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3)));
        }

        return rows;
    }

    public Task<PageLinkResult> LinkPageAsync(AuthSession s, Guid source, Guid target, bool shareTarget, CancellationToken ct) => source == target ? Task.FromResult(PageLinkResult.NotFound) :
        LinkAsync(s, $"SELECT p.is_shared FROM householdhub.knowledge_pages p WHERE p.id=@source AND {VisiblePage}",
            "INSERT INTO householdhub.knowledge_page_links(source_page_id,target_page_id) VALUES(@source,@target) ON CONFLICT DO NOTHING", source, target, shareTarget, ct);
    public Task<PageLinkResult> LinkTaskAsync(AuthSession s, Guid list, Guid task, Guid target, bool shareTarget, CancellationToken ct) =>
        LinkAsync(s, $"SELECT l.is_shared FROM householdhub.tasks t JOIN householdhub.task_lists l ON l.id=t.list_id WHERE t.id=@source AND l.id=@list AND {VisibleTaskList}",
            "INSERT INTO householdhub.task_page_links(task_id,page_id) VALUES(@source,@target) ON CONFLICT DO NOTHING", task, target, shareTarget, ct, list);

    private async Task<PageLinkResult> LinkAsync(AuthSession s, string sourceSql, string insertSql, Guid source, Guid target, bool shareTarget, CancellationToken ct, Guid list = default)
    {
        await using var c = await OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using var sourceQuery = Command(c, sourceSql, tx, ("source", source), ("list", list), ("user", s.UserId));
        if (await sourceQuery.ExecuteScalarAsync(ct) is not bool sourceShared)
        {
            return PageLinkResult.NotFound;
        }
        // Lock the target so its visibility cannot change between this check and the insert.
        await using var targetQuery = Command(c, $"SELECT p.is_shared FROM householdhub.knowledge_pages p WHERE p.id=@target AND {VisiblePage} FOR UPDATE OF p", tx, ("target", target), ("user", s.UserId));
        if (await targetQuery.ExecuteScalarAsync(ct) is not bool targetShared)
        {
            return PageLinkResult.NotFound;
        }

        if (sourceShared && !targetShared)
        {
            if (!shareTarget)
            {
                return PageLinkResult.PrivateTarget;
            }

            await using var share = Command(c, "UPDATE householdhub.knowledge_pages SET is_shared=true,version=version+1,updated_by=@user,updated_at=now() WHERE id=@target AND owner_id=@user", tx, ("target", target), ("user", s.UserId));
            if (await share.ExecuteNonQueryAsync(ct) != 1)
            {
                return PageLinkResult.NotFound;
            }
        }
        await using (var insert = Command(c, insertSql, tx, ("source", source), ("target", target)))
        {
            await insert.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return PageLinkResult.Linked;
    }

    public async Task<bool> UnlinkPageAsync(AuthSession s, Guid source, Guid target, CancellationToken ct)
    {
        if (await PageAsync(s, source, ct) is null)
        {
            return false;
        }

        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"DELETE FROM householdhub.knowledge_page_links k USING householdhub.knowledge_pages p WHERE k.source_page_id=@source AND k.target_page_id=@target AND p.id=k.target_page_id AND {VisiblePage}", null, ("source", source), ("target", target), ("user", s.UserId));
        return await q.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> UnlinkTaskAsync(AuthSession s, Guid list, Guid task, Guid target, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"DELETE FROM householdhub.task_page_links k USING householdhub.knowledge_pages p,householdhub.tasks t,householdhub.task_lists l WHERE k.task_id=@task AND k.page_id=@target AND p.id=k.page_id AND t.id=k.task_id AND l.id=t.list_id AND l.id=@list AND {VisibleTaskList} AND {VisiblePage}", null, ("task", task), ("list", list), ("target", target), ("user", s.UserId));
        return await q.ExecuteNonQueryAsync(ct) == 1;
    }
}
