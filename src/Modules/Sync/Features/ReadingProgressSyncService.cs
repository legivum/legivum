using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Sync.Contracts;
using Legivum.Modules.Sync.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Sync.Features;

internal sealed class ReadingProgressSyncService(
    LegivumDbContext database,
    IReadingProgressMutationPort readingProgress,
    TimeProvider timeProvider)
{
    internal async Task<ReadingProgressSyncResult> ApplyAsync(
        Guid accountId,
        Guid operationId,
        ApplyReadingProgressOperationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!SyncOperationId.IsVersion7(operationId))
        {
            return ReadingProgressSyncResult.InvalidOperationId;
        }
        if (request.ReadingAttemptId == Guid.Empty ||
            request.ExpectedRevision < 1 ||
            string.IsNullOrWhiteSpace(request.Unit))
        {
            return ReadingProgressSyncResult.Invalid;
        }

        string fingerprint = SyncOperationFingerprint.ForReadingProgress(
            request.ReadingAttemptId,
            request.ExpectedRevision,
            request.Unit,
            request.Value,
            request.ObservedAt);

        if (!await readingProgress.IsOwnedAsync(
            accountId,
            request.ReadingAttemptId,
            cancellationToken))
        {
            return ReadingProgressSyncResult.NotFound;
        }

        SyncOperationReceipt? existing = await ReadReceiptAsync(
            accountId,
            operationId,
            cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, fingerprint);
        }

        bool retryAfterWriteConflict = false;
        await using (var transaction = await database.Database.BeginTransactionAsync(
            cancellationToken))
        {
            existing = await database.Set<SyncOperationReceipt>()
                .SingleOrDefaultAsync(
                    receipt => receipt.AccountId == accountId &&
                        receipt.OperationId == operationId,
                    cancellationToken);
            if (existing is not null)
            {
                return Replay(existing, fingerprint);
            }

            ReadingProgressMutationResult staged = await readingProgress.StageAsync(
                accountId,
                request.ReadingAttemptId,
                new AppendReadingProgressRequest(
                    request.ExpectedRevision,
                    request.Unit,
                    request.Value,
                    request.ObservedAt),
                cancellationToken);

            SyncOperationReceipt? receipt = staged.Status switch
            {
                ReadingProgressMutationStatus.Staged when staged.ResultingRevision is long revision =>
                    SyncOperationReceipt.Applied(
                        accountId,
                        operationId,
                        SyncOperationKind.ReadingProgressV1,
                        fingerprint,
                        revision,
                        timeProvider.GetUtcNow()),
                ReadingProgressMutationStatus.RevisionConflict =>
                    SyncOperationReceipt.RevisionConflict(
                        accountId,
                        operationId,
                        SyncOperationKind.ReadingProgressV1,
                        fingerprint,
                        timeProvider.GetUtcNow()),
                _ => null,
            };
            if (receipt is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                database.ChangeTracker.Clear();
                return staged.Status switch
                {
                    ReadingProgressMutationStatus.Invalid => ReadingProgressSyncResult.Invalid,
                    ReadingProgressMutationStatus.NotFound => ReadingProgressSyncResult.NotFound,
                    ReadingProgressMutationStatus.StateConflict => ReadingProgressSyncResult.StateConflict,
                    _ => throw new InvalidOperationException(
                        "The staged reading progress result is invalid."),
                };
            }

            database.Add(receipt);
            try
            {
                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return Replay(receipt, fingerprint);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken);
                database.ChangeTracker.Clear();
                retryAfterWriteConflict = true;
            }
            catch (DbUpdateException exception) when (IsRetryableWriteConflict(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                database.ChangeTracker.Clear();
                retryAfterWriteConflict = true;
            }
        }

        if (!retryAfterWriteConflict)
        {
            throw new InvalidOperationException("The sync operation write state is invalid.");
        }
        return await ResolveWriteConflictAsync(
            accountId,
            operationId,
            request.ReadingAttemptId,
            fingerprint,
            cancellationToken);
    }

    private Task<SyncOperationReceipt?> ReadReceiptAsync(
        Guid accountId,
        Guid operationId,
        CancellationToken cancellationToken) =>
        database.Set<SyncOperationReceipt>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                receipt => receipt.AccountId == accountId &&
                    receipt.OperationId == operationId,
                cancellationToken);

    private static ReadingProgressSyncResult Replay(
        SyncOperationReceipt receipt,
        string fingerprint)
    {
        if (!string.Equals(
            receipt.RequestFingerprint,
            fingerprint,
            StringComparison.Ordinal))
        {
            return ReadingProgressSyncResult.OperationIdReused;
        }

        return receipt.Outcome switch
        {
            SyncOperationOutcome.Applied when receipt.ResultingRevision is long revision =>
                ReadingProgressSyncResult.Applied(revision),
            SyncOperationOutcome.RevisionConflict => ReadingProgressSyncResult.RevisionConflict,
            _ => throw new InvalidOperationException("The sync receipt outcome is invalid."),
        };
    }

    private async Task<ReadingProgressSyncResult> ResolveWriteConflictAsync(
        Guid accountId,
        Guid operationId,
        Guid attemptId,
        string fingerprint,
        CancellationToken cancellationToken)
    {
        if (!await readingProgress.IsOwnedAsync(accountId, attemptId, cancellationToken))
        {
            return ReadingProgressSyncResult.NotFound;
        }

        SyncOperationReceipt? winner = await ReadReceiptAsync(
            accountId,
            operationId,
            cancellationToken);
        if (winner is not null)
        {
            return Replay(winner, fingerprint);
        }

        DateTimeOffset createdAt = timeProvider.GetUtcNow();
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO sync.operation_receipts
                (account_id, operation_id, kind, request_fingerprint, outcome,
                 resulting_revision, created_at)
            VALUES ({accountId}, {operationId}, 'ReadingProgressV1', {fingerprint},
                    'RevisionConflict', NULL, {createdAt})
            ON CONFLICT (account_id, operation_id) DO NOTHING;
            """,
            cancellationToken);
        winner = await ReadReceiptAsync(accountId, operationId, cancellationToken)
            ?? throw new InvalidOperationException(
                "The terminal sync operation receipt could not be read.");
        return Replay(winner, fingerprint);
    }

    private static bool IsRetryableWriteConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        } postgres && postgres.ConstraintName is
            "pk_sync_operation_receipts" or
            "ux_progress_observations_attempt_ordinal";
}

internal sealed record ReadingProgressSyncResult(
    ReadingProgressSyncStatus Status,
    long? ResultingRevision = null)
{
    internal static ReadingProgressSyncResult InvalidOperationId { get; } =
        new(ReadingProgressSyncStatus.InvalidOperationId);
    internal static ReadingProgressSyncResult Invalid { get; } =
        new(ReadingProgressSyncStatus.Invalid);
    internal static ReadingProgressSyncResult NotFound { get; } =
        new(ReadingProgressSyncStatus.NotFound);
    internal static ReadingProgressSyncResult RevisionConflict { get; } =
        new(ReadingProgressSyncStatus.RevisionConflict);
    internal static ReadingProgressSyncResult StateConflict { get; } =
        new(ReadingProgressSyncStatus.StateConflict);
    internal static ReadingProgressSyncResult OperationIdReused { get; } =
        new(ReadingProgressSyncStatus.OperationIdReused);
    internal static ReadingProgressSyncResult Applied(long revision) =>
        new(ReadingProgressSyncStatus.Applied, revision);
}

internal enum ReadingProgressSyncStatus
{
    Applied,
    InvalidOperationId,
    Invalid,
    NotFound,
    RevisionConflict,
    StateConflict,
    OperationIdReused,
}
