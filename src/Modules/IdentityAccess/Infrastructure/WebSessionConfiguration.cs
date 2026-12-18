using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class WebSessionConfiguration : IEntityTypeConfiguration<WebSession>
{
    public void Configure(EntityTypeBuilder<WebSession> builder)
    {
        builder.ToTable("web_sessions", "identity", table =>
        {
            table.HasCheckConstraint("ck_web_sessions_token_hash", "octet_length(token_hash) = 32");
            table.HasCheckConstraint("ck_web_sessions_token_version", "token_version > 0");
            table.HasCheckConstraint(
                "ck_web_sessions_security_stamp",
                "security_stamp <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint(
                "ck_web_sessions_expiry",
                "created_at <= last_seen_at AND last_seen_at < idle_expires_at AND idle_expires_at <= absolute_expires_at");
            table.HasCheckConstraint(
                "ck_web_sessions_revoked_at",
                "revoked_at IS NULL OR revoked_at >= created_at");
        });
        builder.HasKey(session => session.Id)
            .HasName("pk_web_sessions");
        builder.Property(session => session.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(session => session.AccountId)
            .HasColumnName("account_id");
        builder.Property(session => session.SecurityStamp)
            .HasColumnName("security_stamp");
        builder.Property(session => session.TokenHash)
            .HasColumnName("token_hash")
            .IsRequired();
        builder.Property(session => session.TokenVersion)
            .HasColumnName("token_version");
        builder.Property(session => session.DeviceLabel)
            .HasColumnName("device_label")
            .HasMaxLength(128);
        builder.Property(session => session.CreatedAt)
            .HasColumnName("created_at");
        builder.Property(session => session.LastSeenAt)
            .HasColumnName("last_seen_at");
        builder.Property(session => session.IdleExpiresAt)
            .HasColumnName("idle_expires_at");
        builder.Property(session => session.AbsoluteExpiresAt)
            .HasColumnName("absolute_expires_at");
        builder.Property(session => session.RevokedAt)
            .HasColumnName("revoked_at");
        builder.HasIndex(session => session.TokenHash)
            .IsUnique()
            .HasDatabaseName("ux_web_sessions_token_hash");
        builder.HasIndex(session => new { session.AccountId, session.RevokedAt })
            .HasDatabaseName("ix_web_sessions_account_id_revoked_at");
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(session => session.AccountId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_web_sessions_accounts_account_id");
    }
}
