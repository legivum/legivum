using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Legivum.Modules.Libraries.Features.Sync;

internal sealed record LibrarySyncCandidate(Guid AccountId, bool HasExpired);

internal sealed record LibrarySyncCleanupProgress(Guid? Resume, int Scanned, int Deleted);

internal sealed class LibrarySyncRetention(LegivumDbContext database, LibrarySyncPolicy policy)
{
    internal const int MaximumBatchSize = 500;
    private const string AccountWindowPrefix = """
        WITH account_window AS MATERIALIZED (
            SELECT account_id FROM libraries.account_library_sync_states
        """;
    private const string CandidateSuffix = """
            ORDER BY account_id LIMIT 500
        )
        SELECT account_window.account_id, expired.library_id IS NOT NULL
        FROM account_window
        LEFT JOIN LATERAL (
            SELECT library_id FROM libraries.library_change_journal
            WHERE account_id = account_window.account_id
              AND state = 'Removed' AND occurred_at < @cutoff
            ORDER BY occurred_at, library_id LIMIT 1
        ) expired ON TRUE
        ORDER BY account_window.account_id
        """;
    internal const string FirstCandidatesSql = AccountWindowPrefix + "\n" + CandidateSuffix;
    internal const string NextCandidatesSql = AccountWindowPrefix +
        " WHERE account_id > @after_account\n" + CandidateSuffix;

    // The dependency chain locks the account before its journal rows. Delete and
    // floor advancement are one statement, including when there is no caller transaction.
    // Tuple locations are used only while their row locks are held in this statement;
    // they bound the delete without persisting physical identities or rescanning the table.
    internal const string PurgeAccountSql = """
        WITH locked_account AS MATERIALIZED (
            SELECT account_id FROM libraries.account_library_sync_states
            WHERE account_id = @account FOR UPDATE SKIP LOCKED
        ), victims AS MATERIALIZED (
            SELECT journal.ctid AS row_id, journal.library_id, journal.version
            FROM libraries.library_change_journal journal
            JOIN locked_account USING (account_id)
            WHERE journal.account_id = @account
              AND journal.state = 'Removed' AND journal.occurred_at < @cutoff
            ORDER BY journal.occurred_at, journal.library_id
            LIMIT 500 FOR UPDATE OF journal SKIP LOCKED
        ), deleted AS (
            DELETE FROM libraries.library_change_journal journal
            WHERE journal.ctid = ANY(ARRAY(SELECT row_id FROM victims))
              AND journal.account_id = @account
              AND (journal.library_id, journal.version) IN (SELECT library_id, version FROM victims)
              AND journal.state = 'Removed' AND journal.occurred_at < @cutoff
            RETURNING journal.version
        ), advanced AS (
            UPDATE libraries.account_library_sync_states
            SET purged_through_version = greatest(purged_through_version,
                coalesce((SELECT max(version) FROM deleted), purged_through_version))
            WHERE account_id IN (SELECT account_id FROM locked_account)
            RETURNING account_id
        )
        SELECT (SELECT count(*) FROM deleted)::integer FROM advanced
        """;

    internal async Task<LibrarySyncCleanupProgress> RunBatchAsync(
        Guid? after,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        DateTimeOffset cutoff = now.AddDays(-policy.RemovedRetentionDays);
        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var connection = (NpgsqlConnection)database.Database.GetDbConnection();
            var transaction = (NpgsqlTransaction?)database.Database.CurrentTransaction?.GetDbTransaction();
            List<LibrarySyncCandidate> candidates = await ReadCandidatesAsync(connection, transaction,
                after, cutoff, cancellationToken);
            Guid? resume = null;
            int scanned = 0;
            foreach (LibrarySyncCandidate candidate in candidates)
            {
                resume = candidate.AccountId;
                scanned++;
                if (!candidate.HasExpired) continue;
                await using var command = new NpgsqlCommand(PurgeAccountSql, connection, transaction);
                command.Parameters.AddWithValue("account", candidate.AccountId);
                command.Parameters.AddWithValue("cutoff", cutoff);
                object? deleted = await command.ExecuteScalarAsync(cancellationToken);
                if (deleted is int count)
                    return new LibrarySyncCleanupProgress(resume, scanned, count);
            }
            // Every account in a busy window was considered. An empty next window
            // wraps to the beginning on the following tick, without an unbounded scan.
            return new LibrarySyncCleanupProgress(resume, scanned, 0);
        }
        finally
        {
            await database.Database.CloseConnectionAsync();
        }
    }

    private static async Task<List<LibrarySyncCandidate>> ReadCandidatesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid? after,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(after is null ? FirstCandidatesSql : NextCandidatesSql,
            connection, transaction);
        command.Parameters.AddWithValue("cutoff", cutoff);
        if (after is not null)
        {
            command.Parameters.AddWithValue("after_account", after.Value);
        }
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        var candidates = new List<LibrarySyncCandidate>(MaximumBatchSize);
        while (await reader.ReadAsync(cancellationToken))
            candidates.Add(new LibrarySyncCandidate(reader.GetGuid(0), reader.GetBoolean(1)));
        return candidates;
    }
}
