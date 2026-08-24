using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class LibraryInvitationConfiguration :
    IEntityTypeConfiguration<LibraryInvitation>
{
    public void Configure(EntityTypeBuilder<LibraryInvitation> builder)
    {
        builder.ToTable("library_invitations", "libraries", table =>
        {
            table.HasCheckConstraint(
                "ck_library_invitations_identity",
                "library_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "issuer_account_id <> '00000000-0000-0000-0000-000000000000'::uuid AND " +
                "creation_request_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint(
                "ck_library_invitations_role",
                "role IN ('Admin', 'Editor', 'Viewer')");
            table.HasCheckConstraint(
                "ck_library_invitations_credential",
                "octet_length(credential_hash) = 32 AND credential_version > 0");
            table.HasCheckConstraint(
                "ck_library_invitations_lifecycle",
                "created_at <= updated_at AND created_at < expires_at AND " +
                "(consumed_at IS NULL OR (consumed_at >= created_at AND consumed_at <= updated_at AND consumed_at < expires_at)) AND " +
                "(revoked_at IS NULL OR (revoked_at >= created_at AND revoked_at <= updated_at AND revoked_at < expires_at)) AND " +
                "NOT (consumed_at IS NOT NULL AND revoked_at IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_library_invitations_revision",
                "revision > 0");
        });
        builder.HasKey(invitation => invitation.Id)
            .HasName("pk_library_invitations");
        builder.Property(invitation => invitation.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(invitation => invitation.LibraryId)
            .HasColumnName("library_id")
            .ValueGeneratedNever();
        builder.Property(invitation => invitation.IssuerAccountId)
            .HasColumnName("issuer_account_id")
            .ValueGeneratedNever();
        builder.Property(invitation => invitation.Role)
            .HasColumnName("role")
            .HasMaxLength(16)
            .HasConversion<string>()
            .IsRequired();
        builder.Property(invitation => invitation.AllowsAccountCreation)
            .HasColumnName("allows_account_creation");
        builder.Property(invitation => invitation.CredentialHash)
            .HasColumnName("credential_hash")
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(invitation => invitation.CredentialVersion)
            .HasColumnName("credential_version");
        builder.Property(invitation => invitation.CreationRequestId)
            .HasColumnName("creation_request_id")
            .ValueGeneratedNever();
        builder.Property(invitation => invitation.ExpiresAt)
            .HasColumnName("expires_at");
        builder.Property(invitation => invitation.ConsumedAt)
            .HasColumnName("consumed_at");
        builder.Property(invitation => invitation.RevokedAt)
            .HasColumnName("revoked_at");
        builder.Property(invitation => invitation.Revision)
            .HasColumnName("revision")
            .HasDefaultValue(1L)
            .IsConcurrencyToken();
        builder.Property(invitation => invitation.CreatedAt)
            .HasColumnName("created_at");
        builder.Property(invitation => invitation.UpdatedAt)
            .HasColumnName("updated_at");
        builder.HasOne<Library>()
            .WithMany()
            .HasForeignKey(invitation => invitation.LibraryId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_library_invitations_libraries_library_id");
        builder.HasIndex(invitation => invitation.IssuerAccountId)
            .HasDatabaseName("ix_library_invitations_issuer_account_id");
        builder.HasIndex(invitation => invitation.CredentialHash)
            .IsUnique()
            .HasDatabaseName("ux_library_invitations_credential_hash");
        builder.HasIndex(invitation => new
        {
            invitation.LibraryId,
            invitation.IssuerAccountId,
            invitation.CreationRequestId,
        })
            .IsUnique()
            .HasDatabaseName("ux_library_invitations_issuer_request");
        builder.HasIndex(invitation => new
        {
            invitation.LibraryId,
            invitation.CreatedAt,
            invitation.Id,
        })
            .IsDescending(false, true, true)
            .HasFilter("consumed_at IS NULL AND revoked_at IS NULL")
            .HasDatabaseName("ix_library_invitations_pending_cursor");
    }
}
