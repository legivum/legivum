using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class PasswordResetConfiguration : IEntityTypeConfiguration<PasswordReset>
{
    public void Configure(EntityTypeBuilder<PasswordReset> builder)
    {
        builder.ToTable("password_resets", "identity", table =>
        {
            table.HasCheckConstraint(
                "ck_password_resets_credential",
                "octet_length(credential_hash) = 32 AND credential_version > 0");
            table.HasCheckConstraint(
                "ck_password_resets_lifetime",
                "issued_at < expires_at");
        });
        builder.HasKey(reset => reset.AccountId)
            .HasName("pk_password_resets");
        builder.Property(reset => reset.AccountId)
            .HasColumnName("account_id")
            .ValueGeneratedNever();
        builder.Property(reset => reset.CredentialHash)
            .HasColumnName("credential_hash")
            .IsRequired();
        builder.Property(reset => reset.CredentialVersion)
            .HasColumnName("credential_version");
        builder.Property(reset => reset.IssuedAt)
            .HasColumnName("issued_at");
        builder.Property(reset => reset.ExpiresAt)
            .HasColumnName("expires_at");
        builder.HasIndex(reset => reset.CredentialHash)
            .IsUnique()
            .HasDatabaseName("ux_password_resets_credential_hash");
        builder.HasOne<Account>()
            .WithOne()
            .HasForeignKey<PasswordReset>(reset => reset.AccountId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_password_resets_accounts_account_id");
    }
}
