using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class LocalCredentialConfiguration : IEntityTypeConfiguration<LocalCredential>
{
    public void Configure(EntityTypeBuilder<LocalCredential> builder)
    {
        builder.ToTable("local_credentials", "identity", table =>
        {
            table.HasCheckConstraint("ck_local_credentials_hash_version", "hash_version > 0");
            table.HasCheckConstraint(
                "ck_local_credentials_values",
                "password_hash <> '' AND hash_algorithm <> ''");
            table.HasCheckConstraint(
                "ck_local_credentials_timestamps",
                "created_at <= updated_at");
        });
        builder.HasKey(credential => credential.AccountId)
            .HasName("pk_local_credentials");
        builder.Property(credential => credential.AccountId)
            .HasColumnName("account_id")
            .ValueGeneratedNever();
        builder.Property(credential => credential.PasswordHash)
            .HasColumnName("password_hash")
            .HasMaxLength(1024)
            .IsRequired();
        builder.Property(credential => credential.HashAlgorithm)
            .HasColumnName("hash_algorithm")
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(credential => credential.HashVersion)
            .HasColumnName("hash_version");
        builder.Property(credential => credential.CreatedAt)
            .HasColumnName("created_at");
        builder.Property(credential => credential.UpdatedAt)
            .HasColumnName("updated_at");
        builder.HasOne<Account>()
            .WithOne()
            .HasForeignKey<LocalCredential>(credential => credential.AccountId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_local_credentials_accounts_account_id");
    }
}
