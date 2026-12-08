using System.Data;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Legivum.Modules.Libraries.Features.Books;

// Authorization-aware read projection, like the accessible book search: a
// reading's work is matched the same way (a promoted shared edition still
// belongs to the local work it came from).
internal sealed class LibraryReadingBookLocator(LegivumDbContext database)
    : ILibraryReadingBookLocator
{
    internal const int MaximumCandidates = 100;

    internal const string LocateSql = """
        WITH candidates AS MATERIALIZED (
            SELECT DISTINCT ON (candidate.work_id) candidate.work_id, candidate.copy_id
            FROM unnest(@work_ids, @copy_ids) AS candidate(work_id, copy_id)
            ORDER BY candidate.work_id, candidate.copy_id NULLS LAST
        ),
        candidate_editions AS MATERIALIZED (
            SELECT candidate.work_id, edition.id, edition.scope_key
            FROM candidates candidate
            JOIN catalog.editions edition ON edition.work_id = candidate.work_id
            LEFT JOIN catalog.edition_promotions promotion
              ON promotion.shared_edition_id = edition.id
            WHERE promotion.local_work_id IS NULL
               OR promotion.local_work_id = candidate.work_id
            UNION
            SELECT candidate.work_id, edition.id, edition.scope_key
            FROM candidates candidate
            JOIN catalog.edition_promotions promotion
              ON promotion.local_work_id = candidate.work_id
            JOIN catalog.editions edition ON edition.id = promotion.shared_edition_id
        )
        SELECT DISTINCT ON (candidate.work_id)
            candidate.work_id,
            copy.library_id,
            copy.id,
            copy.catalog_entry_id
        FROM candidates candidate
        JOIN candidate_editions edition ON edition.work_id = candidate.work_id
        JOIN catalog.library_editions binding
          ON binding.edition_id = edition.id
         AND binding.edition_scope_key = edition.scope_key
        JOIN libraries.copies copy
          ON copy.catalog_entry_id = binding.id
         AND copy.library_id = binding.library_id
        JOIN libraries.library_memberships membership
          ON membership.library_id = copy.library_id
         AND membership.account_id = @account_id
        ORDER BY candidate.work_id,
                 (copy.id = candidate.copy_id) IS TRUE DESC,
                 (copy.state = 'Active') DESC,
                 copy.created_at DESC,
                 copy.id DESC;
        """;

    public async Task<IReadOnlyDictionary<Guid, ReadingBookLocation>> LocateAsync(
        Guid accountId,
        IReadOnlyCollection<ReadingBookCandidate> candidates,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Reading account is invalid.", nameof(accountId));
        }
        if (candidates.Count > MaximumCandidates)
        {
            throw new ArgumentOutOfRangeException(
                nameof(candidates),
                "Too many readings to locate at once.");
        }
        ReadingBookCandidate[] valid = [.. candidates.Where(candidate =>
            candidate.WorkId != Guid.Empty && candidate.CopyId != Guid.Empty)];
        if (valid.Length == 0)
        {
            return new Dictionary<Guid, ReadingBookLocation>();
        }

        bool wasClosed = database.Database.GetDbConnection().State == ConnectionState.Closed;
        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand(
                LocateSql,
                (NpgsqlConnection)database.Database.GetDbConnection());
            command.Parameters.Add(new NpgsqlParameter("account_id", NpgsqlDbType.Uuid)
            {
                Value = accountId,
            });
            command.Parameters.Add(new NpgsqlParameter(
                "work_ids",
                NpgsqlDbType.Array | NpgsqlDbType.Uuid)
            {
                Value = valid.Select(candidate => candidate.WorkId).ToArray(),
            });
            command.Parameters.Add(new NpgsqlParameter(
                "copy_ids",
                NpgsqlDbType.Array | NpgsqlDbType.Uuid)
            {
                Value = valid.Select(candidate => candidate.CopyId).ToArray(),
            });

            var located = new Dictionary<Guid, ReadingBookLocation>(valid.Length);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                located[reader.GetGuid(0)] = new ReadingBookLocation(
                    reader.GetGuid(1),
                    reader.GetGuid(2),
                    reader.GetGuid(3));
            }
            return located;
        }
        finally
        {
            if (wasClosed)
            {
                await database.Database.CloseConnectionAsync();
            }
        }
    }
}
