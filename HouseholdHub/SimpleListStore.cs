using Npgsql;

/// <summary>
/// The items of simple lists. Every query checks that the member can see the list and that it is a simple list,
/// so a list of another member behaves as if it did not exist.
/// </summary>
public sealed class SimpleListStore(string? connectionString)
{
    private const string VisibleSimpleList = """
        EXISTS(SELECT 1 FROM householdhub.task_lists l LEFT JOIN householdhub.users owner ON owner.id=l.owner_id
            WHERE l.id=@list AND l.is_simple AND (l.is_shared OR (l.owner_id=@user AND owner.removed_at IS NULL)))
        """;

    /// <summary>Unchecked items in the order they were added, then checked items with the latest first.</summary>
    public async Task<IReadOnlyList<SimpleListItem>> ItemsAsync(AuthSession session, Guid list, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var query = Command(connection, session, list, $"""
            SELECT id,title,checked_at IS NOT NULL FROM householdhub.simple_list_items
            WHERE list_id=@list AND {VisibleSimpleList}
            ORDER BY checked_at DESC NULLS FIRST,created_at,id
            """);
        await using var reader = await query.ExecuteReaderAsync(ct);
        var items = new List<SimpleListItem>();
        while (await reader.ReadAsync(ct))
        {
            items.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetBoolean(2)));
        }

        return items;
    }

    /// <summary>Adds an item. False when the member has no such simple list.</summary>
    public async Task<bool> AddAsync(AuthSession session, Guid list, string title, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = Command(connection, session, list, $"""
            INSERT INTO householdhub.simple_list_items(id,list_id,title)
            SELECT @id,@list,@title WHERE {VisibleSimpleList}
            """);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("title", title);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Checks an item off or puts it back. False when the member has no such item.</summary>
    public async Task<bool> SetCheckedAsync(AuthSession session, Guid list, Guid item, bool isChecked, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = Command(connection, session, list, $"""
            UPDATE householdhub.simple_list_items
            SET checked_at=CASE WHEN @checked THEN COALESCE(checked_at,now()) END
            WHERE id=@item AND list_id=@list AND {VisibleSimpleList}
            """);
        command.Parameters.AddWithValue("item", item);
        command.Parameters.AddWithValue("checked", isChecked);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Removes every checked item. False when the member has no such simple list.</summary>
    public async Task<bool> ClearCheckedAsync(AuthSession session, Guid list, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var visible = Command(connection, session, list, $"SELECT {VisibleSimpleList}");
        if (await visible.ExecuteScalarAsync(ct) is not true)
        {
            return false;
        }

        await using var command = Command(connection, session, list,
            $"DELETE FROM householdhub.simple_list_items WHERE list_id=@list AND checked_at IS NOT NULL AND {VisibleSimpleList}");
        await command.ExecuteNonQueryAsync(ct);
        return true;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100",
        Justification = "Callers build the SQL only from constants in this class. Every value is a parameter.")]
    private static NpgsqlCommand Command(NpgsqlConnection connection, AuthSession session, Guid list, string sql)
    {
        var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("list", list);
        command.Parameters.AddWithValue("user", session.UserId);
        return command;
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }
}
