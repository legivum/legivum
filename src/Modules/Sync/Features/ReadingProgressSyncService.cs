using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Sync.Contracts;
using Legivum.Modules.Sync.Domain;
using Legivum.Modules.Sync.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Sync.Features;

internal sealed class ReadingProgressSyncService(
    LegivumDbContext database,
    IReadingProgressMutationPort readingProgress,
    SyncOperationReceiptPersistence receiptPersistence,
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
            !TryParseUnit(request.Unit, out SyncReadingProgressUnit unit))
        {
            return ReadingProgressSyncResult.Invalid;
        }

        string fingerprint = SyncOperationFingerprint.ForReadingProgress(
            request.ReadingAttemptId,
            request.ExpectedRevision,
            unit,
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
                    unit.ToString(),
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
            catch (DbUpdateException exception) when (
                SyncOperationReceiptPersistence.IsReceiptWriteConflict(exception))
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

    private static bool TryParseUnit(
        string? value,
        out SyncReadingProgressUnit unit)
    {
        if (value is not { Length: >= 1 and <= 16 })
        {
            unit = default;
            return false;
        }
        if (string.Equals(value, "Page", StringComparison.OrdinalIgnoreCase))
        {
            unit = SyncReadingProgressUnit.Page;
            return true;
        }
        if (string.Equals(value, "Percent", StringComparison.OrdinalIgnoreCase))
        {
            unit = SyncReadingProgressUnit.Percent;
            return true;
        }
        if (string.Equals(value, "Location", StringComparison.OrdinalIgnoreCase))
        {
            unit = SyncReadingProgressUnit.Location;
            return true;
        }
        if (string.Equals(value, "Seconds", StringComparison.OrdinalIgnoreCase))
        {
            unit = SyncReadingProgressUnit.Seconds;
            return true;
        }
        unit = default;
        return false;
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

        await receiptPersistence.EnsureRevisionConflictAsync(
            accountId,
            operationId,
            fingerprint,
            timeProvider.GetUtcNow(),
            cancellationToken);
        winner = await ReadReceiptAsync(accountId, operationId, cancellationToken)
            ?? throw new InvalidOperationException(
                "The terminal sync operation receipt could not be read.");
        return Replay(winner, fingerprint);
    }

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
