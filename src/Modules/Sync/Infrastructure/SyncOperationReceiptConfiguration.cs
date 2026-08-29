using Legivum.Modules.Sync.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Sync.Infrastructure;

internal sealed class SyncOperationReceiptConfiguration
    : IEntityTypeConfiguration<SyncOperationReceipt>
{
    public void Configure(EntityTypeBuilder<SyncOperationReceipt> builder)
    {
        builder.ToTable("operation_receipts", "sync", table =>
        {
            // uuid_send exposes the RFC 9562 layout, so the UUIDv7 version and
            // variant stay durable invariants and not only application checks.
            table.HasCheckConstraint(
                "ck_sync_operation_receipts_identity",
                "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "(get_byte(uuid_send(operation_id), 6) >> 4) = 7 AND " +
                "(get_byte(uuid_send(operation_id), 8) & 192) = 128");
            table.HasCheckConstraint(
                "ck_sync_operation_receipts_kind",
                "kind IN ('ReadingProgressV1')");
            table.HasCheckConstraint(
                "ck_sync_operation_receipts_request_fingerprint",
                "request_fingerprint ~ '^[0-9a-f]{64}$'");
            table.HasCheckConstraint(
                "ck_sync_operation_receipts_outcome",
                "outcome IN ('Applied', 'RevisionConflict')");
            table.HasCheckConstraint(
                "ck_sync_operation_receipts_result",
                "(outcome = 'Applied' AND resulting_revision IS NOT NULL " +
                "AND resulting_revision >= 1) OR " +
                "(outcome = 'RevisionConflict' AND resulting_revision IS NULL)");
        });
        builder.HasKey(value => new { value.AccountId, value.OperationId })
            .HasName("pk_sync_operation_receipts");
        builder.Property(value => value.AccountId).HasColumnName("account_id");
        builder.Property(value => value.OperationId)
            .HasColumnName("operation_id").ValueGeneratedNever();
        builder.Property(value => value.Kind)
            .HasColumnName("kind").HasMaxLength(32).HasConversion<string>();
        builder.Property(value => value.RequestFingerprint)
            .HasColumnName("request_fingerprint").HasMaxLength(64);
        builder.Property(value => value.Outcome)
            .HasColumnName("outcome").HasMaxLength(32).HasConversion<string>();
        builder.Property(value => value.ResultingRevision).HasColumnName("resulting_revision");
        builder.Property(value => value.CreatedAt).HasColumnName("created_at");
    }
}
