using Npgsql;

public sealed record PageFile(Guid Id, string Name, string ContentType, long Size, DateTimeOffset CreatedAt)
{
    public bool IsImage => PageFileType.IsImage(ContentType);
}
public enum PageFileResult { Saved, NotFound, TooLarge, Empty, UnsupportedType, Damaged, StorageFull }

/// <summary>Keeps page file contents in one folder and their details in the database. A file is visible exactly when its page is.</summary>
public sealed class PageFileStore(string? connectionString, string folder, ILogger<PageFileStore> logger)
{
    public const long MaxFile = 10 * 1024 * 1024;
    public const long MaxTotal = 2L * 1024 * 1024 * 1024;
    private const long QuotaLock = 728104237;
    // scripts/db_backup.py holds this lock while it copies the database and then the files.
    private const long CleanupLock = 728104238;
    private string Incoming => Path.Combine(folder, "incoming");

    // Files are named only by a server-generated id, so no uploaded name reaches the file system.
    public string PathFor(Guid id) => Path.Combine(folder, id.ToString("N"));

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

    private static PageFile Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetFieldValue<DateTimeOffset>(4));

    public async Task<IReadOnlyList<PageFile>> ForPageAsync(AuthSession s, Guid page, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"SELECT f.id,f.name,f.content_type,f.size,f.created_at FROM householdhub.page_files f JOIN householdhub.knowledge_pages p ON p.id=f.page_id WHERE p.id=@page AND {KnowledgeStore.VisiblePage} ORDER BY f.created_at,f.id", null, ("page", page), ("user", s.UserId));
        await using var r = await q.ExecuteReaderAsync(ct);
        var rows = new List<PageFile>();
        while (await r.ReadAsync(ct))
        {
            rows.Add(Read(r));
        }

        return rows;
    }

    public async Task<PageFile?> FileAsync(AuthSession s, Guid page, Guid id, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"SELECT f.id,f.name,f.content_type,f.size,f.created_at FROM householdhub.page_files f JOIN householdhub.knowledge_pages p ON p.id=f.page_id WHERE f.id=@id AND p.id=@page AND {KnowledgeStore.VisiblePage}", null, ("id", id), ("page", page), ("user", s.UserId));
        await using var r = await q.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    public async Task<PageFileResult> AddAsync(AuthSession s, Guid page, string? name, Stream content, CancellationToken ct)
    {
        Directory.CreateDirectory(Incoming);
        var id = Guid.NewGuid();
        var temporary = Path.Combine(Incoming, id.ToString("N"));
        var cleaned = temporary + ".cleaned";
        var final = PathFor(id);
        var committed = false;
        try
        {
            long size = 0;
            var header = new byte[PageFileType.HeaderLength];
            string? contentType;
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var headerLength = await content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
                if (headerLength == 0)
                {
                    return PageFileResult.Empty;
                }

                contentType = PageFileType.Detect(header.AsSpan(0, headerLength));
                if (contentType is null)
                {
                    return PageFileResult.UnsupportedType;
                }

                await output.WriteAsync(header.AsMemory(0, headerLength), ct);
                size = headerLength;
                var buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    size += read;
                    if (size > MaxFile)
                    {
                        return PageFileResult.TooLarge;
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                output.Flush(flushToDisk: true);
            }
            var ready = temporary;
            if (PageFileType.IsImage(contentType))
            {
                // Photos can hold the place they were taken, which anyone who opens the page could read.
                await using var input = new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.None, 81920);
                await using var output = new FileStream(cleaned, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920);
                if (!ImageMetadata.TryRemove(contentType, input, output))
                {
                    return PageFileResult.Damaged;
                }

                output.Flush(flushToDisk: true);
                size = output.Length;
                if (size > MaxFile)
                {
                    return PageFileResult.TooLarge;
                }

                ready = cleaned;
            }
            await using var c = await OpenAsync(ct);
            await using var tx = await c.BeginTransactionAsync(ct);
            // One upload at a time is counted, so two cannot both take the last of the space.
            await using (var gate = Command(c, "SELECT pg_advisory_xact_lock(@lock)", tx, ("lock", QuotaLock)))
            {
                await gate.ExecuteNonQueryAsync(ct);
            }

            await using (var total = Command(c, "SELECT coalesce(sum(size),0)::bigint FROM householdhub.page_files", tx))
            {
                if ((long)(await total.ExecuteScalarAsync(ct))! + size > MaxTotal)
                {
                    return PageFileResult.StorageFull;
                }
            }

            await using (var insert = Command(c, $"INSERT INTO householdhub.page_files(id,page_id,name,content_type,size,uploaded_by) SELECT @id,p.id,@name,@type,@size,@user FROM householdhub.knowledge_pages p WHERE p.id=@page AND {KnowledgeStore.VisiblePage}", tx,
                ("id", id), ("page", page), ("name", PageFileType.CleanName(name, contentType)), ("type", contentType), ("size", size), ("user", s.UserId)))
            {
                if (await insert.ExecuteNonQueryAsync(ct) != 1)
                {
                    return PageFileResult.NotFound;
                }
            }
            // The row becomes visible only after its file is in place.
            File.Move(ready, final);
            await tx.CommitAsync(CancellationToken.None);
            committed = true;
            return PageFileResult.Saved;
        }
        finally
        {
            File.Delete(temporary);
            File.Delete(cleaned);
            if (!committed)
            {
                File.Delete(final);
            }
        }
    }

    public async Task<bool> RemoveAsync(AuthSession s, Guid page, Guid id, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var q = Command(c, $"DELETE FROM householdhub.page_files f USING householdhub.knowledge_pages p WHERE f.id=@id AND f.page_id=@page AND p.id=f.page_id AND {KnowledgeStore.VisiblePage}", null, ("id", id), ("page", page), ("user", s.UserId));
        return await q.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Deletes the contents of files whose rows are gone. Anything that fails stays queued for the next run.</summary>
    public async Task DeleteQueuedAsync(CancellationToken ct)
    {
        try
        {
            await using var c = await OpenAsync(ct);
            await using var tx = await c.BeginTransactionAsync(ct);
            // During a backup, leave files queued so the copy still has every file the database copy names.
            await using (var gate = Command(c, "SELECT pg_try_advisory_xact_lock_shared(@lock)", tx, ("lock", CleanupLock)))
            {
                if (await gate.ExecuteScalarAsync(ct) is not true)
                {
                    return;
                }
            }

            var ids = new List<Guid>();
            await using (var q = Command(c, "SELECT id FROM householdhub.page_file_deletions", tx))
            await using (var r = await q.ExecuteReaderAsync(ct))
            {
                while (await r.ReadAsync(ct))
                {
                    ids.Add(r.GetGuid(0));
                }
            }

            foreach (var id in ids)
            {
                if (Directory.Exists(folder))
                {
                    File.Delete(PathFor(id));
                }

                await using var done = Command(c, "DELETE FROM householdhub.page_file_deletions WHERE id=@id", tx, ("id", id));
                await done.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);
            // An upload cut off by a restart leaves a partial file behind.
            if (Directory.Exists(Incoming))
            {
                foreach (var partial in Directory.EnumerateFiles(Incoming).Where(path => File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-1)))
                {
                    File.Delete(partial);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { logger.LogError(ex, "Deleting removed page files failed. It will be retried."); }
    }
}
