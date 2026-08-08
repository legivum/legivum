using System.Data;
using System.Diagnostics.Metrics;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Legivum.Modules.IdentityAccess.Features.AuditRetention;

internal sealed class SecurityAuditCleanupService(
    LegivumDbContext database,
    TimeProvider timeProvider)
{
    internal const int BatchSize = 100;

    internal async Task<SecurityAuditCleanupResult> RunBatchAsync(
        CancellationToken cancellationToken)
    {
        try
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
                    SELECT id
                    FROM identity.security_audit_events
                    WHERE expires_at <= @now
                      AND NOT legal_or_incident_hold
                    ORDER BY expires_at, id
                    FOR UPDATE SKIP LOCKED
                    LIMIT @batch_size
                ), deleted AS (
                    DELETE FROM identity.security_audit_events AS audit
                    USING expired
                    WHERE audit.id = expired.id
                    RETURNING 1
                )
                SELECT count(*)::integer FROM deleted;
                """;
            DateTimeOffset now = timeProvider.GetUtcNow();
            var nowParameter = command.CreateParameter();
            nowParameter.ParameterName = "now";
            nowParameter.Value = now;
            command.Parameters.Add(nowParameter);
            var batchParameter = command.CreateParameter();
            batchParameter.ParameterName = "batch_size";
            batchParameter.Value = BatchSize;
            command.Parameters.Add(batchParameter);

            int deletedCount = (int)(await command.ExecuteScalarAsync(cancellationToken)
                ?? throw new InvalidOperationException("Audit cleanup returned no result."));
            database.Add(SecurityAuditEvent.RetentionCleanup(now));
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            SecurityAuditCleanupDiagnostics.Deleted.Add(deletedCount);
            SecurityAuditCleanupDiagnostics.Runs.Add(
                1,
                new KeyValuePair<string, object?>("result", "success"));
            return new SecurityAuditCleanupResult(deletedCount, BatchSize);
        }
        catch
        {
            SecurityAuditCleanupDiagnostics.Runs.Add(
                1,
                new KeyValuePair<string, object?>("result", "failure"));
            throw;
        }
    }
}

internal sealed record SecurityAuditCleanupResult(int DeletedCount, int BatchLimit);

internal static class SecurityAuditCleanupDiagnostics
{
    private static readonly Meter Meter = new(ModuleRegistration.AuditRetentionMeterName);

    internal static Counter<long> Runs { get; } =
        Meter.CreateCounter<long>("legivum.audit.cleanup.runs");

    internal static Counter<long> Deleted { get; } =
        Meter.CreateCounter<long>("legivum.audit.cleanup.deleted");
}
