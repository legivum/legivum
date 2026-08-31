using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class LibraryChangeJournalEntryConfiguration
    : IEntityTypeConfiguration<LibraryChangeJournalEntry>
{
    public void Configure(EntityTypeBuilder<LibraryChangeJournalEntry> builder)
    {
        builder.ToTable("library_change_journal", "libraries", table =>
        {
            table.HasCheckConstraint(
                "ck_library_change_journal_state",
                "state IN ('Upserted', 'Removed')");
            table.HasCheckConstraint(
                "ck_library_change_journal_version",
                "version > 0");
            table.HasCheckConstraint(
                "ck_library_change_journal_removed_expiry",
                "(state = 'Removed' AND removed_expires_at IS NOT NULL AND removed_expires_at > occurred_at) " +
                    "OR (state = 'Upserted' AND removed_expires_at IS NULL)");
        });
        builder.HasKey(entry => new
        {
            entry.AccountId,
            entry.LibraryId,
        })
            .HasName("pk_library_change_journal");
        builder.Property(entry => entry.AccountId)
            .HasColumnName("account_id")
            .ValueGeneratedNever();
        builder.Property(entry => entry.LibraryId)
            .HasColumnName("library_id")
            .ValueGeneratedNever();
        builder.Property(entry => entry.State)
            .HasColumnName("state")
            .HasMaxLength(16)
            .HasConversion<string>()
            .IsRequired();
        builder.Property(entry => entry.Version)
            .HasColumnName("version");
        builder.Property(entry => entry.OccurredAt)
            .HasColumnName("occurred_at");
        builder.Property(entry => entry.RemovedExpiresAt)
            .HasColumnName("removed_expires_at");
        builder.HasIndex(entry => new
        {
            entry.AccountId,
            entry.Version,
            entry.LibraryId,
        })
            .HasDatabaseName("ix_library_change_journal_account_version");
        builder.HasIndex(entry => entry.RemovedExpiresAt)
            .HasFilter("state = 'Removed'")
            .HasDatabaseName("ix_library_change_journal_removed_expiry");
    }
}
