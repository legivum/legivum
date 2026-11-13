using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class AccountLibrarySyncStateConfiguration : IEntityTypeConfiguration<AccountLibrarySyncState>
{
    public void Configure(EntityTypeBuilder<AccountLibrarySyncState> builder)
    {
        builder.ToTable("account_library_sync_states", "libraries", table =>
        {
            table.HasCheckConstraint("ck_account_library_sync_states_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_account_library_sync_states_version", "current_version > 0");
            table.HasCheckConstraint("ck_account_library_sync_states_floor", "purged_through_version >= 0 AND purged_through_version <= current_version");
        });
        builder.HasKey(state => state.AccountId).HasName("pk_account_library_sync_states");
        builder.Property(state => state.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        builder.Property(state => state.CurrentVersion).HasColumnName("current_version");
        builder.Property(state => state.PurgedThroughVersion).HasColumnName("purged_through_version").HasDefaultValue(0L);
    }
}

internal sealed class LibraryMembershipChangeConfiguration : IEntityTypeConfiguration<LibraryMembershipChange>
{
    public void Configure(EntityTypeBuilder<LibraryMembershipChange> builder)
    {
        builder.ToTable("library_change_journal", "libraries", table =>
        {
            table.HasCheckConstraint("ck_library_change_journal_identity", "account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND library_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("ck_library_change_journal_version", "version > 0");
            table.HasCheckConstraint("ck_library_change_journal_state", "state IN ('Upserted', 'Removed')");
        });
        builder.HasKey(change => new { change.AccountId, change.LibraryId }).HasName("pk_library_change_journal");
        builder.Property(change => change.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        builder.Property(change => change.LibraryId).HasColumnName("library_id").ValueGeneratedNever();
        builder.Property(change => change.Version).HasColumnName("version");
        builder.Property(change => change.State).HasColumnName("state").HasConversion<string>().HasMaxLength(16);
        builder.Property(change => change.OccurredAt).HasColumnName("occurred_at");
        builder.HasIndex(change => new { change.AccountId, change.Version })
            .IsUnique().HasDatabaseName("ux_library_change_journal_account_version");
        builder.HasIndex(change => new { change.AccountId, change.OccurredAt, change.LibraryId })
            .HasFilter("state = 'Removed'").HasDatabaseName("ix_library_change_journal_expired_removed");
        // No library FK: a removed signal must survive the source row's deletion.
    }
}
