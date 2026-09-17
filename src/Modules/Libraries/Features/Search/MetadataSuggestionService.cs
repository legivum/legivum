using System.Data;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Legivum.Modules.Libraries.Features.Search;

internal sealed class MetadataSuggestionService(LegivumDbContext database)
{
    internal const string SuggestionSql = """
        WITH accessible_editions AS MATERIALIZED (
            SELECT DISTINCT edition.id, edition.scope_key, edition.work_id, edition.publisher
            FROM libraries.copies copy
            JOIN libraries.library_memberships membership
              ON membership.library_id = copy.library_id
             AND membership.account_id = @account_id
            JOIN catalog.library_editions binding
              ON binding.id = copy.catalog_entry_id
             AND binding.library_id = copy.library_id
            JOIN catalog.editions edition
              ON edition.id = binding.edition_id
             AND edition.scope_key = binding.edition_scope_key
            WHERE copy.state = 'Active'
        ),
        candidates AS (
            SELECT contribution.credited_as AS value,
                   contribution.search_credited_as AS search_value
            FROM accessible_editions edition
            JOIN catalog.work_contributions contribution
              ON contribution.work_id = edition.work_id
             AND contribution.scope_key = edition.scope_key
            WHERE @kind = 'Authors'
            UNION ALL
            SELECT contribution.credited_as,
                   contribution.search_credited_as
            FROM accessible_editions edition
            JOIN catalog.edition_contributions contribution
              ON contribution.edition_id = edition.id
             AND contribution.scope_key = edition.scope_key
            WHERE @kind = 'Translators'
            UNION ALL
            SELECT edition.publisher,
                   lower(edition.publisher)
            FROM accessible_editions edition
            WHERE @kind = 'Publishers' AND edition.publisher IS NOT NULL
        )
        SELECT value
        FROM candidates
        WHERE search_value LIKE @pattern ESCAPE E'\\'
        GROUP BY value
        ORDER BY min(search_value), value
        LIMIT @take;
        """;

    internal async Task<MetadataSuggestionResponse> FindAsync(
        Guid accountId,
        MetadataSuggestionQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Suggestion account is invalid.", nameof(accountId));
        }

        bool wasClosed = database.Database.GetDbConnection().State == ConnectionState.Closed;
        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand(
                SuggestionSql,
                (NpgsqlConnection)database.Database.GetDbConnection());
            Add(command, "account_id", accountId, NpgsqlDbType.Uuid);
            Add(command, "kind", query.Kind.ToString(), NpgsqlDbType.Text);
            Add(command, "pattern", query.Pattern, NpgsqlDbType.Text);
            Add(command, "take", MetadataSuggestionQuery.Limit, NpgsqlDbType.Integer);

            var items = new List<string>(MetadataSuggestionQuery.Limit);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(reader.GetString(0));
            }
            return new MetadataSuggestionResponse(items);
        }
        finally
        {
            if (wasClosed)
            {
                await database.Database.CloseConnectionAsync();
            }
        }
    }

    private static void Add(
        NpgsqlCommand command,
        string name,
        object value,
        NpgsqlDbType type) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });
}
