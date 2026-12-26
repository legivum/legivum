using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class AssistantConnectionConfiguration : IEntityTypeConfiguration<AssistantConnection>
{
    public void Configure(EntityTypeBuilder<AssistantConnection> builder)
    {
        builder.ToTable("assistant_connections", "identity", table =>
        {
            table.HasCheckConstraint("ck_assistant_connections_client_id", "client_id LIKE 'https://%'");
            table.HasCheckConstraint("ck_assistant_connections_client_name", "btrim(client_name) <> ''");
            table.HasCheckConstraint(
                "ck_assistant_connections_permissions",
                "cardinality(permissions) > 0");
            table.HasCheckConstraint(
                "ck_assistant_connections_security_stamp",
                "security_stamp <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint(
                "ck_assistant_connections_timestamps",
                "created_at < expires_at AND " +
                "(activated_at IS NULL OR activated_at >= created_at) AND " +
                "(last_used_at IS NULL OR last_used_at >= created_at) AND " +
                "(revoked_at IS NULL OR revoked_at >= created_at)");
        });
        builder.HasKey(connection => connection.Id)
            .HasName("pk_assistant_connections");
        builder.Property(connection => connection.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(connection => connection.AccountId)
            .HasColumnName("account_id");
        builder.Property(connection => connection.ClientId)
            .HasColumnName("client_id")
            .HasMaxLength(AssistantConnection.MaximumClientIdLength)
            .IsRequired();
        builder.Property(connection => connection.ClientName)
            .HasColumnName("client_name")
            .HasMaxLength(AssistantConnection.MaximumClientNameLength)
            .IsRequired();
        builder.Property(connection => connection.Permissions)
            .HasColumnName("permissions")
            .HasColumnType("text[]")
            .IsRequired();
        builder.Property(connection => connection.SecurityStamp)
            .HasColumnName("security_stamp");
        builder.Property(connection => connection.CreatedAt)
            .HasColumnName("created_at");
        builder.Property(connection => connection.ActivatedAt)
            .HasColumnName("activated_at");
        builder.Property(connection => connection.ExpiresAt)
            .HasColumnName("expires_at");
        builder.Property(connection => connection.LastUsedAt)
            .HasColumnName("last_used_at");
        builder.Property(connection => connection.RevokedAt)
            .HasColumnName("revoked_at");
        builder.HasIndex(connection => new { connection.AccountId, connection.CreatedAt })
            .HasDatabaseName("ix_assistant_connections_account_id_created_at");
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(connection => connection.AccountId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_assistant_connections_accounts_account_id");
    }
}
