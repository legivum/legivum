using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class TokenProtectionKeySetConfiguration
    : IEntityTypeConfiguration<TokenProtectionKeySet>
{
    public void Configure(EntityTypeBuilder<TokenProtectionKeySet> builder)
    {
        builder.ToTable("token_protection_keys", "identity", table =>
        {
            // One instance, one key set. The constraint makes a second row
            // impossible rather than merely unlikely under a concurrent start.
            table.HasCheckConstraint(
                "ck_token_protection_keys_singleton",
                $"id = {TokenProtectionKeySet.SingletonId}");
            table.HasCheckConstraint(
                "ck_token_protection_keys_material",
                "octet_length(protected_signing_key) > 0 AND " +
                "octet_length(protected_encryption_key) > 0");
        });
        builder.HasKey(keySet => keySet.Id)
            .HasName("pk_token_protection_keys");
        builder.Property(keySet => keySet.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(keySet => keySet.ProtectedSigningKey)
            .HasColumnName("protected_signing_key")
            .IsRequired();
        builder.Property(keySet => keySet.ProtectedEncryptionKey)
            .HasColumnName("protected_encryption_key")
            .IsRequired();
        builder.Property(keySet => keySet.CreatedAt)
            .HasColumnName("created_at");
    }
}
