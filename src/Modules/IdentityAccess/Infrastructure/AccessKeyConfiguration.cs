using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class AccessKeyConfiguration : IEntityTypeConfiguration<AccessKey>
{
    public void Configure(EntityTypeBuilder<AccessKey> builder)
    {
        builder.ToTable("access_keys", "identity", table =>
        {
            table.HasCheckConstraint("ck_access_keys_public_id", "public_id ~ '^[0-9a-f]{16}$'");
            table.HasCheckConstraint(
                "ck_access_keys_secret_hash",
                "octet_length(secret_hash) = 32 AND hash_version > 0");
            table.HasCheckConstraint("ck_access_keys_name", "btrim(name) <> ''");
            table.HasCheckConstraint("ck_access_keys_permissions", "cardinality(permissions) > 0");
            table.HasCheckConstraint(
                "ck_access_keys_security_stamp",
                "security_stamp <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint(
                "ck_access_keys_timestamps",
                "created_at < expires_at AND " +
                "(last_used_at IS NULL OR last_used_at >= created_at) AND " +
                "(revoked_at IS NULL OR revoked_at >= created_at)");
        });
        builder.HasKey(key => key.Id)
            .HasName("pk_access_keys");
        builder.Property(key => key.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(key => key.AccountId)
            .HasColumnName("account_id");
        builder.Property(key => key.PublicId)
            .HasColumnName("public_id")
            .HasMaxLength(AccessKey.PublicIdLength)
            .IsRequired();
        builder.Property(key => key.SecretHash)
            .HasColumnName("secret_hash")
            .IsRequired();
        builder.Property(key => key.HashVersion)
            .HasColumnName("hash_version");
        builder.Property(key => key.Name)
            .HasColumnName("name")
            .HasMaxLength(AccessKey.MaximumNameLength)
            .IsRequired();
        builder.Property(key => key.Permissions)
            .HasColumnName("permissions")
            .HasColumnType("text[]")
            .IsRequired();
        builder.Property(key => key.SecurityStamp)
            .HasColumnName("security_stamp");
        builder.Property(key => key.CreatedAt)
            .HasColumnName("created_at");
        builder.Property(key => key.ExpiresAt)
            .HasColumnName("expires_at");
        builder.Property(key => key.LastUsedAt)
            .HasColumnName("last_used_at");
        builder.Property(key => key.RevokedAt)
            .HasColumnName("revoked_at");
        builder.HasIndex(key => key.PublicId)
            .IsUnique()
            .HasDatabaseName("ux_access_keys_public_id");
        builder.HasIndex(key => new { key.AccountId, key.CreatedAt })
            .HasDatabaseName("ix_access_keys_account_id_created_at");
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(key => key.AccountId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_access_keys_accounts_account_id");
    }
}
