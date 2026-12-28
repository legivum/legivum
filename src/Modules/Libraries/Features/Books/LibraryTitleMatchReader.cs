using System.Data;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Legivum.Modules.Libraries.Features.Books;

// Authorization-aware like the accessible book search, on the same folded
// title columns and indexes.
internal sealed class LibraryTitleMatchReader(LegivumDbContext database)
    : ILibraryTitleMatchReader
{
    // The most titles of one query; a longer list is asked in parts.
    private const int ChunkSize = 300;

    internal const string MatchSql = """
        WITH wanted AS MATERIALIZED (
            SELECT wanted.key, wanted.title, wanted.author
            FROM unnest(@keys, @titles, @authors) AS wanted(key, title, author)
        ),
        declined AS MATERIALIZED (
            SELECT declined.key, declined.work_id
            FROM unnest(@declined_keys, @declined_works) AS declined(key, work_id)
        ),
        titled AS MATERIALIZED (
            SELECT wanted.key, wanted.author, edition.id, edition.scope_key
            FROM wanted
            JOIN catalog.editions edition ON edition.search_title = wanted.title
            UNION
            SELECT wanted.key, wanted.author, edition.id, edition.scope_key
            FROM wanted
            JOIN catalog.work_titles title ON title.search_value = wanted.title
            JOIN catalog.editions edition
              ON edition.work_id = title.work_id AND edition.scope_key = title.scope_key
        )
        SELECT DISTINCT ON (titled.key)
            titled.key,
            COALESCE(promotion.local_work_id, edition.work_id),
            copy.library_id,
            library.name,
            copy.id,
            copy.catalog_entry_id,
            edition.printed_title,
            ARRAY(
                SELECT author.credited_as
                FROM catalog.work_contributions author
                WHERE author.work_id = edition.work_id AND author.scope_key = edition.scope_key
                ORDER BY author.position)
        FROM titled
        JOIN catalog.editions edition
          ON edition.id = titled.id AND edition.scope_key = titled.scope_key
        JOIN catalog.library_editions binding
          ON binding.edition_id = edition.id AND binding.edition_scope_key = edition.scope_key
        JOIN libraries.copies copy
          ON copy.catalog_entry_id = binding.id AND copy.library_id = binding.library_id
        JOIN libraries.library_memberships membership
          ON membership.library_id = copy.library_id AND membership.account_id = @account_id
        JOIN libraries.libraries library ON library.id = copy.library_id
        LEFT JOIN catalog.edition_promotions promotion ON promotion.shared_edition_id = edition.id
        WHERE copy.state = 'Active'
          AND COALESCE(promotion.local_work_id, edition.work_id) <> ALL(@skipped_works)
          AND NOT EXISTS (
              SELECT 1
              FROM declined
              WHERE declined.key = titled.key
                AND declined.work_id = COALESCE(promotion.local_work_id, edition.work_id))
        ORDER BY titled.key,
                 EXISTS (
                     SELECT 1
                     FROM catalog.work_contributions author
                     WHERE author.work_id = edition.work_id
                       AND author.scope_key = edition.scope_key
                       AND strpos(author.search_credited_as, titled.author) > 0) DESC,
                 copy.created_at DESC,
                 copy.id DESC;
        """;

    public async Task<IReadOnlyDictionary<Guid, LibraryTitleMatch>> MatchAsync(
        Guid accountId,
        IReadOnlyCollection<LibraryTitleQuery> queries,
        IReadOnlyCollection<Guid> skippedWorkIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(skippedWorkIds);
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Matching account is invalid.", nameof(accountId));
        }
        var matches = new Dictionary<Guid, LibraryTitleMatch>();
        foreach (LibraryTitleQuery[] chunk in queries.Chunk(ChunkSize))
        {
            await MatchChunkAsync(accountId, chunk, skippedWorkIds, matches, cancellationToken);
        }
        return matches;
    }

    private async Task MatchChunkAsync(
        Guid accountId,
        LibraryTitleQuery[] queries,
        IReadOnlyCollection<Guid> skippedWorkIds,
        Dictionary<Guid, LibraryTitleMatch> matches,
        CancellationToken cancellationToken)
    {
        (Guid Key, Guid WorkId)[] declined = [.. queries.SelectMany(query =>
            query.DeclinedWorkIds.Select(workId => (query.Key, workId)))];
        bool wasClosed = database.Database.GetDbConnection().State == ConnectionState.Closed;
        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand(
                MatchSql,
                (NpgsqlConnection)database.Database.GetDbConnection());
            command.Parameters.Add(new NpgsqlParameter("account_id", NpgsqlDbType.Uuid)
            {
                Value = accountId,
            });
            AddArray(command, "keys", NpgsqlDbType.Uuid, queries.Select(query => query.Key).ToArray());
            AddArray(command, "titles", NpgsqlDbType.Text,
                queries.Select(query => SearchKey.Fold(query.Title)).ToArray());
            AddArray(command, "authors", NpgsqlDbType.Text,
                queries.Select(query => query.Author is null ? null : SearchKey.Fold(query.Author)).ToArray());
            AddArray(command, "declined_keys", NpgsqlDbType.Uuid, declined.Select(pair => pair.Key).ToArray());
            AddArray(command, "declined_works", NpgsqlDbType.Uuid, declined.Select(pair => pair.WorkId).ToArray());
            AddArray(command, "skipped_works", NpgsqlDbType.Uuid, skippedWorkIds.ToArray());

            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                matches[reader.GetGuid(0)] = new LibraryTitleMatch(
                    reader.GetGuid(1),
                    reader.GetGuid(2),
                    reader.GetString(3),
                    reader.GetGuid(4),
                    reader.GetGuid(5),
                    reader.GetString(6),
                    reader.GetFieldValue<string[]>(7));
            }
        }
        finally
        {
            if (wasClosed)
            {
                await database.Database.CloseConnectionAsync();
            }
        }
    }

    private static void AddArray(NpgsqlCommand command, string name, NpgsqlDbType type, Array values) =>
        command.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Array | type)
        {
            Value = values,
        });
}
