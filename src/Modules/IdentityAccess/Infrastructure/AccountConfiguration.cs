using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("accounts", "identity", table =>
        {
            table.HasCheckConstraint(
                "ck_accounts_username_length",
                "char_length(username) BETWEEN 3 AND 64");
            table.HasCheckConstraint(
                "ck_accounts_normalized_username_length",
                "char_length(normalized_username) BETWEEN 3 AND 64");
            table.HasCheckConstraint(
                "ck_accounts_status",
                "status IN ('Active', 'Disabled')");
            table.HasCheckConstraint(
                "ck_accounts_timestamps",
                "created_at <= updated_at");
        });
        builder.HasKey(account => account.Id)
            .HasName("pk_accounts");
        builder.Property(account => account.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(account => account.Username)
            .HasColumnName("username")
            .HasMaxLength(64)
            .IsRequired();
        builder.Property(account => account.NormalizedUsername)
            .HasColumnName("normalized_username")
            .HasMaxLength(64)
            .IsRequired();
        builder.Property(account => account.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();
        builder.Property(account => account.IsInstanceAdmin)
            .HasColumnName("is_instance_admin");
        builder.Property(account => account.SecurityStamp)
            .HasColumnName("security_stamp");
        builder.Property(account => account.CreatedAt)
            .HasColumnName("created_at");
        builder.Property(account => account.UpdatedAt)
            .HasColumnName("updated_at");
        builder.HasIndex(account => account.NormalizedUsername)
            .IsUnique()
            .HasDatabaseName("ux_accounts_normalized_username");
    }
}
