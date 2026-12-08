using System.Data;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Legivum.Modules.Libraries.Features.Search;

internal sealed class MetadataSuggestionService(LegivumDbContext database)
{
    internal static readonly string SuggestionSql = $"""
        WITH candidates AS (
            SELECT contribution.credited_as AS value,
                   contribution.search_credited_as AS search_value
            FROM catalog.work_contributions contribution
            WHERE @kind = 'Authors'
              AND contribution.search_credited_as LIKE @pattern ESCAPE E'\\'
              AND EXISTS (
                  SELECT 1
                  FROM catalog.editions edition
                  JOIN catalog.library_editions binding
                    ON binding.edition_id = edition.id
                   AND binding.edition_scope_key = edition.scope_key
                  JOIN libraries.copies copy
                    ON copy.catalog_entry_id = binding.id
                   AND copy.library_id = binding.library_id
                   AND copy.state = 'Active'
                  JOIN libraries.library_memberships membership
                    ON membership.library_id = copy.library_id
                   AND membership.account_id = @account_id
                  WHERE edition.work_id = contribution.work_id
                    AND edition.scope_key = contribution.scope_key
              )
            UNION ALL
            SELECT contribution.credited_as,
                   contribution.search_credited_as
            FROM catalog.edition_contributions contribution
            WHERE @kind = 'Translators'
              AND contribution.search_credited_as LIKE @pattern ESCAPE E'\\'
              AND EXISTS (
                  SELECT 1
                  FROM catalog.library_editions binding
                  JOIN libraries.copies copy
                    ON copy.catalog_entry_id = binding.id
                   AND copy.library_id = binding.library_id
                   AND copy.state = 'Active'
                  JOIN libraries.library_memberships membership
                    ON membership.library_id = copy.library_id
                   AND membership.account_id = @account_id
                  WHERE binding.edition_id = contribution.edition_id
                    AND binding.edition_scope_key = contribution.scope_key
              )
            UNION ALL
            SELECT edition.publisher,
                   {SearchKey.Sql("edition.publisher")}
            FROM catalog.editions edition
            JOIN (
                SELECT DISTINCT binding.edition_id, binding.edition_scope_key
                FROM libraries.library_memberships membership
                JOIN libraries.copies copy
                  ON copy.library_id = membership.library_id
                 AND copy.state = 'Active'
                JOIN catalog.library_editions binding
                  ON binding.id = copy.catalog_entry_id
                 AND binding.library_id = copy.library_id
                WHERE membership.account_id = @account_id
                  AND @kind = 'Publishers'
            ) accessible
              ON accessible.edition_id = edition.id
             AND accessible.edition_scope_key = edition.scope_key
            WHERE edition.publisher IS NOT NULL
              AND {SearchKey.Sql("edition.publisher")} LIKE @pattern ESCAPE E'\\'
        )
        SELECT value
        FROM candidates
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
