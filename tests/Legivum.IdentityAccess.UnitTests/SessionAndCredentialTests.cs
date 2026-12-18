using System.Diagnostics;
using System.Security.Cryptography;
using Legivum.Modules.IdentityAccess.Domain;
using Xunit;

namespace Legivum.IdentityAccess.UnitTests;

public sealed class SessionAndCredentialTests
{
    [Fact]
    public void LibraryCreatorOwnerAudit_CapturesTypedTargetWithoutContent()
    {
        Guid accountId = Guid.CreateVersion7();
        Guid sessionId = Guid.CreateVersion7();
        Guid libraryId = Guid.CreateVersion7();
        DateTimeOffset occurredAt = new(2026, 8, 11, 12, 0, 0, TimeSpan.Zero);

        SecurityAuditEvent auditEvent = SecurityAuditEvent.LibraryCreatorOwnerAssigned(
            accountId,
            sessionId,
            libraryId,
            occurredAt);

        Assert.Equal("LibraryMembershipChanged", auditEvent.Event);
        Assert.Equal("Succeeded", auditEvent.Outcome);
        Assert.Equal("CreatorOwnerAssigned", auditEvent.Reason);
        Assert.Equal(accountId, auditEvent.ActorAccountId);
        Assert.Equal(sessionId, auditEvent.SessionId);
        Assert.Equal("Library", auditEvent.ResourceType);
        Assert.Equal(libraryId, auditEvent.ResourceId);
        Assert.Equal(libraryId, auditEvent.LibraryId);
        Assert.Equal("Owner", auditEvent.AuthorizationSummary);
        Assert.Equal(occurredAt, auditEvent.OccurredAt);
    }

    [Fact]
    public void LibraryCreatorOwnerAudit_WhenLibraryIdIsEmpty_RejectsMetadata()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            SecurityAuditEvent.LibraryCreatorOwnerAssigned(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                Guid.Empty,
                DateTimeOffset.UtcNow));

        Assert.Equal("Library audit metadata is invalid.", exception.Message);
    }

    [Fact]
    public void LibraryInvitationAudit_CapturesOnlyTypedSafeMetadata()
    {
        Guid accountId = Guid.CreateVersion7();
        Guid sessionId = Guid.CreateVersion7();
        Guid libraryId = Guid.CreateVersion7();
        Guid invitationId = Guid.CreateVersion7();
        DateTimeOffset occurredAt = new(2026, 8, 24, 12, 0, 0, TimeSpan.Zero);

        SecurityAuditEvent auditEvent = SecurityAuditEvent.LibraryInvitationChanged(
            accountId,
            sessionId,
            libraryId,
            invitationId,
            "Editor",
            "InvitationCreated",
            occurredAt);

        Assert.Equal("LibraryInvitationChanged", auditEvent.Event);
        Assert.Equal("Succeeded", auditEvent.Outcome);
        Assert.Equal("InvitationCreated", auditEvent.Reason);
        Assert.Equal(accountId, auditEvent.ActorAccountId);
        Assert.Equal(sessionId, auditEvent.SessionId);
        Assert.Equal("LibraryInvitation", auditEvent.ResourceType);
        Assert.Equal(invitationId, auditEvent.ResourceId);
        Assert.Equal(libraryId, auditEvent.LibraryId);
        Assert.Equal("Editor", auditEvent.AuthorizationSummary);
        Assert.Null(auditEvent.AnonymousSubjectDigest);
    }

    [Theory]
    [InlineData("Owner", "InvitationCreated")]
    [InlineData("Editor", "UnknownReason")]
    public void LibraryInvitationAudit_RejectsUnsafeMetadata(
        string role,
        string reason)
    {
        Assert.Throws<ArgumentException>(() =>
            SecurityAuditEvent.LibraryInvitationChanged(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                role,
                reason,
                DateTimeOffset.UtcNow));
    }

    [Fact]
    public void InvitedAccountAudit_CapturesTypedTargetWithoutUserContent()
    {
        Guid accountId = Guid.CreateVersion7();
        Guid libraryId = Guid.CreateVersion7();
        Guid invitationId = Guid.CreateVersion7();
        DateTimeOffset occurredAt = new(2026, 8, 24, 12, 0, 0, TimeSpan.Zero);

        SecurityAuditEvent auditEvent = SecurityAuditEvent.InvitedAccountCreated(
            accountId,
            libraryId,
            invitationId,
            "Viewer",
            occurredAt);

        Assert.Equal("InvitedAccountCreated", auditEvent.Event);
        Assert.Equal("InvitationAccepted", auditEvent.Reason);
        Assert.Null(auditEvent.ActorAccountId);
        Assert.Null(auditEvent.SessionId);
        Assert.Equal("Account", auditEvent.ResourceType);
        Assert.Equal(accountId, auditEvent.ResourceId);
        Assert.Equal(libraryId, auditEvent.LibraryId);
        Assert.Equal("Viewer", auditEvent.AuthorizationSummary);
        Assert.Null(auditEvent.AnonymousSubjectDigest);
    }

    [Fact]
    public void InvitationRateLimitAudit_CapturesOnlyPseudonymousDigest()
    {
        byte[] digest = SHA256.HashData("invitation-subject"u8);
        DateTimeOffset occurredAt = new(2026, 8, 24, 12, 0, 0, TimeSpan.Zero);

        SecurityAuditEvent auditEvent = SecurityAuditEvent.InvitationRateLimited(
            digest,
            occurredAt);

        Assert.Equal("LibraryInvitationAbuse", auditEvent.Event);
        Assert.Equal("Denied", auditEvent.Outcome);
        Assert.Equal("RateLimited", auditEvent.Reason);
        Assert.Equal(digest, auditEvent.AnonymousSubjectDigest);
        Assert.Null(auditEvent.ActorAccountId);
        Assert.Null(auditEvent.ResourceType);
        Assert.Null(auditEvent.LibraryId);
    }

    [Fact]
    public void InvitationManagementDenialAudit_CapturesTypedSafeMetadata()
    {
        Guid actorId = Guid.NewGuid();
        Guid sessionId = Guid.NewGuid();
        Guid libraryId = Guid.NewGuid();

        SecurityAuditEvent auditEvent =
            SecurityAuditEvent.LibraryInvitationManagementDenied(
                actorId,
                sessionId,
                libraryId,
                "Create",
                DateTimeOffset.UtcNow);

        Assert.Equal("LibraryInvitationManagement", auditEvent.Event);
        Assert.Equal("Denied", auditEvent.Outcome);
        Assert.Equal("CreateForbidden", auditEvent.Reason);
        Assert.Equal(actorId, auditEvent.ActorAccountId);
        Assert.Equal(sessionId, auditEvent.SessionId);
        Assert.Equal(libraryId, auditEvent.LibraryId);
        Assert.Equal("Forbidden", auditEvent.AuthorizationSummary);
        Assert.Null(auditEvent.AnonymousSubjectDigest);
    }

    [Fact]
    public void LibraryMemberAudit_CapturesActorTargetAndLibraryWithoutContent()
    {
        Guid actorId = Guid.CreateVersion7();
        Guid sessionId = Guid.CreateVersion7();
        Guid libraryId = Guid.CreateVersion7();
        Guid targetAccountId = Guid.CreateVersion7();

        SecurityAuditEvent auditEvent = SecurityAuditEvent.LibraryMemberManaged(
            actorId,
            sessionId,
            libraryId,
            targetAccountId,
            "Admin",
            "MemberRoleChanged",
            DateTimeOffset.UtcNow);

        Assert.Equal("LibraryMemberChanged", auditEvent.Event);
        Assert.Equal("MemberRoleChanged", auditEvent.Reason);
        Assert.Equal(actorId, auditEvent.ActorAccountId);
        Assert.Equal(sessionId, auditEvent.SessionId);
        Assert.Equal("Account", auditEvent.ResourceType);
        Assert.Equal(targetAccountId, auditEvent.ResourceId);
        Assert.Equal(libraryId, auditEvent.LibraryId);
        Assert.Equal("Admin", auditEvent.AuthorizationSummary);
        Assert.Null(auditEvent.AnonymousSubjectDigest);
    }

    [Fact]
    public void WebSession_TouchAndRevoke_EnforceLifecycle()
    {
        DateTimeOffset createdAt = new(2026, 8, 6, 12, 0, 0, TimeSpan.Zero);
        Guid stamp = Guid.NewGuid();
        WebSession session = WebSession.Create(
            Guid.CreateVersion7(),
            stamp,
            SHA256.HashData("session"u8),
            tokenVersion: 1,
            createdAt,
            createdAt.AddDays(30),
            createdAt.AddDays(90));
        Assert.Equal(stamp, session.SecurityStamp);
        Assert.Throws<ArgumentException>(() => WebSession.Create(
            Guid.CreateVersion7(),
            Guid.Empty,
            SHA256.HashData("session"u8),
            tokenVersion: 1,
            createdAt,
            createdAt.AddDays(30),
            createdAt.AddDays(90)));

        DateTimeOffset activityAt = createdAt.AddMinutes(10);
        Assert.True(session.Touch(activityAt, TimeSpan.FromDays(30)));
        Assert.Equal(activityAt, session.LastSeenAt);
        Assert.Equal(activityAt.AddDays(30), session.IdleExpiresAt);
        Assert.True(session.Revoke(activityAt.AddMinutes(1)));
        Assert.False(session.Revoke(activityAt.AddMinutes(2)));
        Assert.False(session.Touch(activityAt.AddMinutes(2), TimeSpan.FromDays(30)));
    }

    [Fact]
    public void SecurityAuditEvents_ApplyRetentionAndCurrentTraceCorrelation()
    {
        DateTimeOffset occurredAt = new(2026, 8, 6, 12, 0, 0, TimeSpan.Zero);
        using var activity = new Activity("audit-retention-test").Start();
        Assert.NotNull(activity);

        SecurityAuditEvent setup = SecurityAuditEvent.SetupLinkIssued(false, occurredAt);
        SecurityAuditEvent login = SecurityAuditEvent.LoginSucceeded(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            occurredAt);
        SecurityAuditEvent failure = SecurityAuditEvent.LoginFailed(
            SHA256.HashData("anonymous-subject"u8),
            occurredAt);

        Assert.Equal("critical_security_admin", setup.RetentionClass);
        Assert.Equal(occurredAt.AddDays(730), setup.ExpiresAt);
        Assert.Equal("standard_account_library", login.RetentionClass);
        Assert.Equal(occurredAt.AddDays(365), login.ExpiresAt);
        Assert.Equal("pseudonymous_abuse", failure.RetentionClass);
        Assert.Equal(occurredAt.AddDays(90), failure.ExpiresAt);
        Assert.All([setup, login, failure], auditEvent =>
        {
            Assert.Equal(1, auditEvent.RetentionPolicyVersion);
            Assert.False(auditEvent.LegalOrIncidentHold);
            Assert.Equal(activity.TraceId.ToString(), auditEvent.CorrelationId);
        });
    }

    [Fact]
    public void LocalCredential_Upgrade_ReplacesVersionedHashWithoutChangingCreationTime()
    {
        DateTimeOffset createdAt = new(2026, 8, 6, 12, 0, 0, TimeSpan.Zero);
        LocalCredential credential = LocalCredential.Create(
            Guid.CreateVersion7(),
            "legacy-hash",
            createdAt);

        DateTimeOffset upgradedAt = createdAt.AddDays(1);
        credential.UpgradePasswordHash("current-hash", upgradedAt);

        Assert.Equal("current-hash", credential.PasswordHash);
        Assert.Equal("AspNetIdentityV3-PBKDF2-SHA512", credential.HashAlgorithm);
        Assert.Equal(1, credential.HashVersion);
        Assert.Equal(createdAt, credential.CreatedAt);
        Assert.Equal(upgradedAt, credential.UpdatedAt);
    }
}
