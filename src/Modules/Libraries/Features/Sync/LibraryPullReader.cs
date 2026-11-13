using System.Data;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Sync;

internal sealed class LibraryPullReader(LegivumDbContext database) : ILibraryPullReader
{
    internal const string MetadataSql = """
        SELECT stream.incarnation, coalesce(account.current_version, 0), coalesce(account.purged_through_version, 0)
        FROM libraries.library_sync_stream stream
        LEFT JOIN libraries.account_library_sync_states account ON account.account_id = @account
        WHERE stream.singleton
        """;
    private const string BaselinePrefix = """
        SELECT membership.library_id, coalesce(journal.version, 0), 'Upserted',
               library.name, library.description, library.is_visible_on_profile,
               membership.role, library.created_at, membership.joined_at
        FROM libraries.library_memberships membership
        JOIN libraries.libraries library ON library.id = membership.library_id
        LEFT JOIN libraries.library_change_journal journal
          ON journal.account_id = membership.account_id AND journal.library_id = membership.library_id
        WHERE membership.account_id = @account AND coalesce(journal.version, 0) <= @target
        """;
    internal const string BaselineFirstSql = BaselinePrefix + "\nORDER BY membership.library_id LIMIT @limit";
    internal const string BaselineNextSql = BaselinePrefix +
        "\nAND membership.library_id > @library ORDER BY membership.library_id LIMIT @limit";
    internal const string ChangesSql = """
        SELECT journal.library_id, journal.version, journal.state,
               CASE WHEN journal.state = 'Upserted' THEN library.name END,
               CASE WHEN journal.state = 'Upserted' THEN library.description END,
               CASE WHEN journal.state = 'Upserted' THEN library.is_visible_on_profile END,
               CASE WHEN journal.state = 'Upserted' THEN membership.role END,
               CASE WHEN journal.state = 'Upserted' THEN library.created_at END,
               CASE WHEN journal.state = 'Upserted' THEN membership.joined_at END
        FROM libraries.library_change_journal journal
        LEFT JOIN libraries.library_memberships membership
          ON membership.account_id = journal.account_id AND membership.library_id = journal.library_id
        LEFT JOIN libraries.libraries library ON library.id = membership.library_id
        WHERE journal.account_id = @account AND journal.version > @after AND journal.version <= @target
          AND (journal.state = 'Removed' OR
               (journal.state = 'Upserted' AND membership.account_id IS NOT NULL AND library.id IS NOT NULL))
        ORDER BY journal.version LIMIT @limit
        """;

    public async Task<LibraryPullPage> ReadAsync(LibraryPullQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.AccountId == Guid.Empty || query.Limit is < 1 or > 500)
            throw new ArgumentException("The library pull query is invalid.", nameof(query));

        await using IDbContextTransaction scope = await database.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);
        var connection = (NpgsqlConnection)database.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)scope.GetDbTransaction();
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
            await readOnly.ExecuteNonQueryAsync(cancellationToken);
        LibraryPullMetadata metadata = await ReadMetadataAsync(connection, transaction, query.AccountId, cancellationToken);
        LibraryPullPosition position = query.Position ?? new LibraryPullPosition(
            LibraryPullPhase.Baseline, metadata.Incarnation, metadata.Current, metadata.Current);
        if (!CanContinue(position, metadata))
            return new LibraryPullPage(true, position.Phase, [], null, false, false);

        long target = position.Phase == LibraryPullPhase.Changes && position.AfterVersion == position.TargetVersion
            ? metadata.Current : position.TargetVersion;
        List<LibraryPullItem> items = await ReadItemsAsync(connection, transaction, query, position, target, cancellationToken);
        bool hasPage = items.Count > query.Limit;
        if (hasPage) items.RemoveAt(query.Limit);
        LibraryPullPosition next;
        bool caughtUp = false;
        bool hasMore;
        if (position.Phase == LibraryPullPhase.Baseline)
        {
            next = hasPage
                ? position with { AfterLibraryId = items[^1].LibraryId }
                : new LibraryPullPosition(LibraryPullPhase.Changes, metadata.Incarnation, target, target);
            // Even an empty baseline must go through the change phase before granting a lease.
            hasMore = true;
        }
        else
        {
            long after = hasPage ? items[^1].Version : target;
            next = new LibraryPullPosition(LibraryPullPhase.Changes, metadata.Incarnation, after, target);
            caughtUp = !hasPage && after == metadata.Current;
            hasMore = !caughtUp;
        }
        await scope.CommitAsync(cancellationToken);
        return new LibraryPullPage(false, position.Phase, items, next, hasMore, caughtUp);
    }

    private static bool CanContinue(LibraryPullPosition position, LibraryPullMetadata metadata) =>
        position.Incarnation == metadata.Incarnation &&
        position.Phase is LibraryPullPhase.Baseline or LibraryPullPhase.Changes &&
        position.AfterVersion >= metadata.Floor && position.AfterVersion <= position.TargetVersion &&
        position.TargetVersion <= metadata.Current &&
        (position.Phase != LibraryPullPhase.Baseline || position.AfterVersion == position.TargetVersion);

    private static async Task<LibraryPullMetadata> ReadMetadataAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid account, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(MetadataSql, connection, transaction);
        command.Parameters.AddWithValue("account", account);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || reader.GetGuid(0) == Guid.Empty)
            throw new InvalidOperationException("The library sync stream is unavailable.");
        return new LibraryPullMetadata(reader.GetGuid(0), reader.GetInt64(1), reader.GetInt64(2));
    }

    private static async Task<List<LibraryPullItem>> ReadItemsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, LibraryPullQuery query,
        LibraryPullPosition position, long target, CancellationToken cancellationToken)
    {
        string sql = position.Phase == LibraryPullPhase.Changes ? ChangesSql :
            position.AfterLibraryId is null ? BaselineFirstSql : BaselineNextSql;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("account", query.AccountId);
        command.Parameters.AddWithValue("target", target);
        command.Parameters.AddWithValue("limit", query.Limit + 1);
        if (position.Phase == LibraryPullPhase.Changes) command.Parameters.AddWithValue("after", position.AfterVersion);
        else if (position.AfterLibraryId is Guid library) command.Parameters.AddWithValue("library", library);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        var items = new List<LibraryPullItem>(query.Limit + 1);
        while (await reader.ReadAsync(cancellationToken))
        {
            Guid id = reader.GetGuid(0);
            LibraryListItemResponse? library = reader.GetString(2) == "Upserted"
                ? new LibraryListItemResponse(id, reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.GetBoolean(5), reader.GetString(6), reader.GetFieldValue<DateTimeOffset>(7),
                    reader.GetFieldValue<DateTimeOffset>(8))
                : null;
            items.Add(new LibraryPullItem(id, reader.GetInt64(1), library));
        }
        return items;
    }
}

internal sealed record LibraryPullMetadata(Guid Incarnation, long Current, long Floor);
