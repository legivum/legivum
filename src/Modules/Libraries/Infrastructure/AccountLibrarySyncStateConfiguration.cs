using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class AccountLibrarySyncStateConfiguration
    : IEntityTypeConfiguration<AccountLibrarySyncState>
{
    public void Configure(EntityTypeBuilder<AccountLibrarySyncState> builder)
    {
        builder.ToTable("account_library_sync_states", "libraries", table =>
        {
            table.HasCheckConstraint(
                "ck_account_library_sync_states_current_version",
                "current_version >= 0");
        });
        builder.HasKey(state => state.AccountId)
            .HasName("pk_account_library_sync_states");
        builder.Property(state => state.AccountId)
            .HasColumnName("account_id")
            .ValueGeneratedNever();
        builder.Property(state => state.CurrentVersion)
            .HasColumnName("current_version");
    }
}
