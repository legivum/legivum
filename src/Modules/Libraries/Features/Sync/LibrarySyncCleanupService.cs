using System.Data;
using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Legivum.Modules.Libraries.Features.Sync;

/// <summary>
/// Removes expired, content-free membership tombstones in a bounded batch.
/// Row claiming uses PostgreSQL skip-locked semantics so multiple application
/// instances may run maintenance without coordinating through an application
/// lock or waiting on a concurrent membership regrant.
/// </summary>
internal sealed class LibrarySyncCleanupService(
    LegivumDbContext database,
    TimeProvider timeProvider)
{
    internal const int BatchSize = 500;

    internal async Task<LibrarySyncCleanupResult> RunBatchAsync(
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        await database.Database.OpenConnectionAsync(cancellationToken);
        await using var command = database.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText =
            """
            WITH expired AS (
                SELECT account_id, library_id
                FROM libraries.library_change_journal
                WHERE state = 'Removed'
                  AND removed_expires_at <= @now
                ORDER BY removed_expires_at, account_id, library_id
                FOR UPDATE SKIP LOCKED
                LIMIT @batch_size
            ), deleted AS (
                DELETE FROM libraries.library_change_journal AS journal
                USING expired
                WHERE journal.account_id = expired.account_id
                  AND journal.library_id = expired.library_id
                  AND journal.state = 'Removed'
                  AND journal.removed_expires_at <= @now
                RETURNING 1
            )
            SELECT count(*)::integer FROM deleted;
            """;

        var nowParameter = command.CreateParameter();
        nowParameter.ParameterName = "now";
        nowParameter.Value = timeProvider.GetUtcNow();
        command.Parameters.Add(nowParameter);
        var batchParameter = command.CreateParameter();
        batchParameter.ParameterName = "batch_size";
        batchParameter.Value = BatchSize;
        command.Parameters.Add(batchParameter);

        int deletedCount = (int)(await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("Library sync cleanup returned no result."));
        await transaction.CommitAsync(cancellationToken);
        return new LibrarySyncCleanupResult(deletedCount, BatchSize);
    }
}

internal sealed record LibrarySyncCleanupResult(int DeletedCount, int BatchLimit);
