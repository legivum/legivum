using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Legivum.Modules.IdentityAccess.Infrastructure;

internal sealed class SecurityAuditEventConfiguration : IEntityTypeConfiguration<SecurityAuditEvent>
{
    public void Configure(EntityTypeBuilder<SecurityAuditEvent> builder)
    {
        builder.ToTable("security_audit_events", "identity", table =>
        {
            table.HasCheckConstraint(
                "ck_security_audit_events_subject_digest",
                "anonymous_subject_digest IS NULL OR octet_length(anonymous_subject_digest) = 32");
            table.HasCheckConstraint(
                "ck_security_audit_events_values",
                "event <> '' AND outcome <> '' AND reason <> ''");
            table.HasCheckConstraint(
                "ck_security_audit_events_resource_target",
                "(resource_type IS NULL AND resource_id IS NULL AND library_id IS NULL AND authorization_summary IS NULL) OR " +
                "(resource_type <> '' AND resource_id IS NOT NULL AND authorization_summary <> '' AND " +
                "(library_id IS NOT NULL) = (resource_type NOT IN ('AccessKey', 'AssistantConnection')))");
            table.HasCheckConstraint(
                "ck_security_audit_events_library_membership_target",
                "event <> 'LibraryMembershipChanged' OR " +
                "(resource_type IS NOT NULL AND resource_type = 'Library' AND " +
                "resource_id IS NOT NULL AND library_id IS NOT NULL AND resource_id = library_id AND " +
                "authorization_summary IS NOT NULL AND authorization_summary IN ('Owner', 'Admin', 'Editor', 'Viewer'))");
            table.HasCheckConstraint(
                "ck_security_audit_events_library_invitation_target",
                "event <> 'LibraryInvitationChanged' OR " +
                "(resource_type IS NOT NULL AND resource_type = 'LibraryInvitation' AND " +
                "resource_id IS NOT NULL AND library_id IS NOT NULL AND " +
                "authorization_summary IS NOT NULL AND authorization_summary IN ('Admin', 'Editor', 'Viewer'))");
            table.HasCheckConstraint(
                "ck_security_audit_events_invited_account_target",
                "event <> 'InvitedAccountCreated' OR " +
                "(resource_type IS NOT NULL AND resource_type = 'Account' AND " +
                "resource_id IS NOT NULL AND library_id IS NOT NULL AND " +
                "authorization_summary IS NOT NULL AND authorization_summary IN ('Admin', 'Editor', 'Viewer'))");
            table.HasCheckConstraint(
                "ck_security_audit_events_retention_class",
                "retention_class IN ('critical_security_admin', 'standard_account_library', 'pseudonymous_abuse')");
            table.HasCheckConstraint(
                "ck_security_audit_events_retention",
                "retention_policy_version > 0 AND occurred_at < expires_at");
            table.HasCheckConstraint(
                "ck_security_audit_events_correlation_id",
                "correlation_id ~ '^[0-9a-f]{32}$'");
        });
        builder.HasKey(auditEvent => auditEvent.Id)
            .HasName("pk_security_audit_events");
        builder.Property(auditEvent => auditEvent.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();
        builder.Property(auditEvent => auditEvent.Event)
            .HasColumnName("event")
            .HasMaxLength(64)
            .IsRequired();
        builder.Property(auditEvent => auditEvent.Outcome)
            .HasColumnName("outcome")
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(auditEvent => auditEvent.Reason)
            .HasColumnName("reason")
            .HasMaxLength(64)
            .IsRequired();
        builder.Property(auditEvent => auditEvent.ActorAccountId)
            .HasColumnName("actor_account_id");
        builder.Property(auditEvent => auditEvent.SessionId)
            .HasColumnName("session_id");
        builder.Property(auditEvent => auditEvent.ResourceType)
            .HasColumnName("resource_type")
            .HasMaxLength(32);
        builder.Property(auditEvent => auditEvent.ResourceId)
            .HasColumnName("resource_id");
        builder.Property(auditEvent => auditEvent.LibraryId)
            .HasColumnName("library_id");
        builder.Property(auditEvent => auditEvent.AuthorizationSummary)
            .HasColumnName("authorization_summary")
            .HasMaxLength(128);
        builder.Property(auditEvent => auditEvent.AnonymousSubjectDigest)
            .HasColumnName("anonymous_subject_digest");
        builder.Property(auditEvent => auditEvent.OccurredAt)
            .HasColumnName("occurred_at");
        builder.Property(auditEvent => auditEvent.RetentionClass)
            .HasColumnName("retention_class")
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(auditEvent => auditEvent.RetentionPolicyVersion)
            .HasColumnName("retention_policy_version");
        builder.Property(auditEvent => auditEvent.ExpiresAt)
            .HasColumnName("expires_at");
        builder.Property(auditEvent => auditEvent.LegalOrIncidentHold)
            .HasColumnName("legal_or_incident_hold");
        builder.Property(auditEvent => auditEvent.CorrelationId)
            .HasColumnName("correlation_id")
            .HasMaxLength(32)
            .IsRequired();
        builder.HasIndex(auditEvent => auditEvent.OccurredAt)
            .HasDatabaseName("ix_security_audit_events_occurred_at");
        builder.HasIndex(auditEvent => auditEvent.ActorAccountId)
            .HasDatabaseName("ix_security_audit_events_actor_account_id");
        builder.HasIndex(auditEvent => auditEvent.SessionId)
            .HasDatabaseName("ix_security_audit_events_session_id");
        builder.HasIndex(auditEvent => new { auditEvent.LibraryId, auditEvent.OccurredAt })
            .HasDatabaseName("ix_security_audit_events_library_id_occurred_at")
            .HasFilter("library_id IS NOT NULL");
        builder.HasIndex(auditEvent => new { auditEvent.ExpiresAt, auditEvent.Id })
            .HasDatabaseName("ix_security_audit_events_cleanup")
            .HasFilter("NOT legal_or_incident_hold");
        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(auditEvent => auditEvent.ActorAccountId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_security_audit_events_accounts_actor_account_id");
        builder.HasOne<WebSession>()
            .WithMany()
            .HasForeignKey(auditEvent => auditEvent.SessionId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_security_audit_events_web_sessions_session_id");
    }
}
