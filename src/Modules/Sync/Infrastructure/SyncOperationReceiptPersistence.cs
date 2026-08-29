using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Sync.Infrastructure;

internal sealed class SyncOperationReceiptPersistence(LegivumDbContext database)
{
    internal static bool IsReceiptWriteConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "pk_sync_operation_receipts",
        };

    internal async Task EnsureRevisionConflictAsync(
        Guid accountId,
        Guid operationId,
        string fingerprint,
        DateTimeOffset createdAt,
        CancellationToken cancellationToken) =>
        _ = await database.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO sync.operation_receipts
                (account_id, operation_id, kind, request_fingerprint, outcome,
                 resulting_revision, created_at)
            VALUES ({accountId}, {operationId}, 'ReadingProgressV1', {fingerprint},
                    'RevisionConflict', NULL, {createdAt})
            ON CONFLICT (account_id, operation_id) DO NOTHING;
            """,
            cancellationToken);
}
