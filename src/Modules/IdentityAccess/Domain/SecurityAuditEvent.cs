using System.Diagnostics;
using Legivum.Modules.IdentityAccess.Contracts;

namespace Legivum.Modules.IdentityAccess.Domain;

internal sealed class SecurityAuditEvent
{
    private SecurityAuditEvent()
    {
    }

    internal Guid Id { get; private set; }

    internal string Event { get; private set; } = string.Empty;

    internal string Outcome { get; private set; } = string.Empty;

    internal string Reason { get; private set; } = string.Empty;

    internal Guid? ActorAccountId { get; private set; }

    internal Guid? SessionId { get; private set; }

    internal string? ResourceType { get; private set; }

    internal Guid? ResourceId { get; private set; }

    internal Guid? LibraryId { get; private set; }

    internal string? AuthorizationSummary { get; private set; }

    internal byte[]? AnonymousSubjectDigest { get; private set; }

    internal string RetentionClass { get; private set; } = string.Empty;

    internal int RetentionPolicyVersion { get; private set; }

    internal DateTimeOffset OccurredAt { get; private set; }

    internal DateTimeOffset ExpiresAt { get; private set; }

    internal bool LegalOrIncidentHold { get; private set; }

    internal string CorrelationId { get; private set; } = string.Empty;

    internal static SecurityAuditEvent SetupLinkIssued(
        bool rotated,
        DateTimeOffset occurredAt) =>
        Create(
            "InstanceSetupLinkIssued",
            "Succeeded",
            rotated ? "Rotated" : "Created",
            AuditRetentionClass.CriticalSecurityAdmin,
            occurredAt);

    internal static SecurityAuditEvent SetupCompleted(
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Setup audit metadata is invalid.");
        return Create(
            "InstanceSetupCompleted",
            "Succeeded",
            "FirstAdministratorCreated",
            AuditRetentionClass.CriticalSecurityAdmin,
            occurredAt,
            accountId,
            sessionId);
    }

    internal static SecurityAuditEvent PasswordResetLinkIssued(
        Guid accountId,
        bool rotated,
        DateTimeOffset occurredAt)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Password reset audit metadata is invalid.", nameof(accountId));
        }

        return Create(
            "PasswordResetLinkIssued",
            "Succeeded",
            rotated ? "Rotated" : "Created",
            AuditRetentionClass.CriticalSecurityAdmin,
            occurredAt,
            accountId);
    }

    internal static SecurityAuditEvent PasswordResetCompleted(
        Guid accountId,
        int revokedSessionCount,
        DateTimeOffset occurredAt)
    {
        if (accountId == Guid.Empty || revokedSessionCount < 0)
        {
            throw new ArgumentException("Password reset audit metadata is invalid.", nameof(accountId));
        }

        return Create(
            "PasswordResetCompleted",
            "Succeeded",
            revokedSessionCount > 0 ? "PasswordReplacedSessionsRevoked" : "PasswordReplaced",
            AuditRetentionClass.CriticalSecurityAdmin,
            occurredAt,
            accountId);
    }

    internal static SecurityAuditEvent LoginFailed(
        byte[] anonymousSubjectDigest,
        DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(anonymousSubjectDigest);
        if (anonymousSubjectDigest.Length != 32)
        {
            throw new ArgumentException("Login audit metadata is invalid.");
        }

        return Create(
            "LocalLogin",
            "Failed",
            "InvalidCredentials",
            AuditRetentionClass.PseudonymousAbuse,
            occurredAt,
            anonymousSubjectDigest: anonymousSubjectDigest);
    }

    internal static SecurityAuditEvent LoginSucceeded(
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt) =>
        ForAuthenticatedSession(
            "LocalLogin",
            "Succeeded",
            "ValidCredentials",
            accountId,
            sessionId,
            occurredAt);

    internal static SecurityAuditEvent LogoutSucceeded(
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt) =>
        ForAuthenticatedSession(
            "LocalLogout",
            "Succeeded",
            "SessionRevoked",
            accountId,
            sessionId,
            occurredAt);

    // The native OAuth lifecycle is audited by event name and reason only. No
    // authorization code, verifier, access token or refresh token value is ever
    // written to an audit record. These are authentication events, so they use
    // the critical security retention class.
    internal static SecurityAuditEvent NativeAuthorizationGranted(
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt) =>
        ForNativeGrant(
            "OAuthAuthorizationGranted",
            "Succeeded",
            "NativeGrantIssued",
            accountId,
            sessionId,
            occurredAt);

    internal static SecurityAuditEvent NativeTokenIssued(
        Guid accountId,
        Guid sessionId,
        string reason,
        DateTimeOffset occurredAt)
    {
        if (reason is not ("AuthorizationCodeRedeemed" or "RefreshTokenRotated"))
        {
            throw new ArgumentException("Token audit metadata is invalid.", nameof(reason));
        }

        return ForNativeGrant(
            "OAuthTokenIssued",
            "Succeeded",
            reason,
            accountId,
            sessionId,
            occurredAt);
    }

    internal static SecurityAuditEvent NativeGrantRevoked(
        Guid accountId,
        Guid sessionId,
        string reason,
        DateTimeOffset occurredAt)
    {
        if (reason is not ("ClientRequested" or "RefreshTokenReuseDetected"))
        {
            throw new ArgumentException("Revocation audit metadata is invalid.", nameof(reason));
        }

        bool reuse = reason == "RefreshTokenReuseDetected";
        return ForNativeGrant(
            reuse ? "OAuthTokenReuseDetected" : "OAuthTokenRevoked",
            reuse ? "Denied" : "Succeeded",
            reason,
            accountId,
            sessionId,
            occurredAt);
    }

    internal static SecurityAuditEvent PasswordConfirmationFailed(
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt) =>
        ForAuthenticatedSession(
            "PasswordConfirmation",
            "Failed",
            "InvalidCredentials",
            accountId,
            sessionId,
            occurredAt);

    // A key is audited by its record id and how much it opens. Neither its
    // name nor any part of its secret is written here.
    internal static SecurityAuditEvent AccessKeyCreated(
        Guid accountId,
        Guid sessionId,
        Guid accessKeyId,
        IReadOnlyList<string> permissions,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Access key audit metadata is invalid.");
        return ForAccessKey("AccessKeyCreated", accountId, sessionId, accessKeyId, permissions, occurredAt);
    }

    internal static SecurityAuditEvent AccessKeyRevoked(
        Guid accountId,
        Guid sessionId,
        Guid accessKeyId,
        IReadOnlyList<string> permissions,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Access key audit metadata is invalid.");
        return ForAccessKey("AccessKeyRevoked", accountId, sessionId, accessKeyId, permissions, occurredAt);
    }

    internal static SecurityAuditEvent AccessKeyUsed(
        Guid accountId,
        Guid accessKeyId,
        IReadOnlyList<string> permissions,
        DateTimeOffset occurredAt) =>
        ForAccessKey("AccessKeyUsed", accountId, null, accessKeyId, permissions, occurredAt);

    private static SecurityAuditEvent ForAccessKey(
        string eventName,
        Guid accountId,
        Guid? sessionId,
        Guid accessKeyId,
        IReadOnlyList<string> permissions,
        DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (accountId == Guid.Empty || accessKeyId == Guid.Empty)
        {
            throw new ArgumentException("Access key audit metadata is invalid.");
        }

        return Create(
            eventName,
            "Succeeded",
            eventName == "AccessKeyUsed" ? "FirstUseOfDay" : "OwnerRequested",
            eventName == "AccessKeyUsed"
                ? AuditRetentionClass.StandardAccountLibrary
                : AuditRetentionClass.CriticalSecurityAdmin,
            occurredAt,
            accountId,
            sessionId,
            resourceType: "AccessKey",
            resourceId: accessKeyId,
            authorizationSummary: SummarizePermissions(permissions));
    }

    // A connected assistant is audited like a key: by record id and breadth.
    internal static SecurityAuditEvent AssistantConnectionAllowed(
        Guid accountId,
        Guid sessionId,
        Guid connectionId,
        IReadOnlyList<string> permissions,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Assistant audit metadata is invalid.");
        return ForAssistantConnection(
            "AssistantConnectionAllowed",
            "Succeeded",
            "OwnerRequested",
            AuditRetentionClass.CriticalSecurityAdmin,
            accountId,
            sessionId,
            connectionId,
            permissions,
            occurredAt);
    }

    internal static SecurityAuditEvent AssistantConnectionEnded(
        Guid accountId,
        Guid? sessionId,
        Guid connectionId,
        IReadOnlyList<string> permissions,
        string reason,
        DateTimeOffset occurredAt)
    {
        if (reason is not ("OwnerRequested" or "ClientRequested" or "RefreshTokenReuseDetected"))
        {
            throw new ArgumentException("Assistant audit metadata is invalid.", nameof(reason));
        }

        return ForAssistantConnection(
            "AssistantConnectionEnded",
            reason == "RefreshTokenReuseDetected" ? "Denied" : "Succeeded",
            reason,
            AuditRetentionClass.CriticalSecurityAdmin,
            accountId,
            sessionId,
            connectionId,
            permissions,
            occurredAt);
    }

    internal static SecurityAuditEvent AssistantConnectionUsed(
        Guid accountId,
        Guid connectionId,
        IReadOnlyList<string> permissions,
        DateTimeOffset occurredAt) =>
        ForAssistantConnection(
            "AssistantConnectionUsed",
            "Succeeded",
            "FirstUseOfDay",
            AuditRetentionClass.StandardAccountLibrary,
            accountId,
            null,
            connectionId,
            permissions,
            occurredAt);

    private static SecurityAuditEvent ForAssistantConnection(
        string eventName,
        string outcome,
        string reason,
        string retentionClass,
        Guid accountId,
        Guid? sessionId,
        Guid connectionId,
        IReadOnlyList<string> permissions,
        DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (accountId == Guid.Empty || connectionId == Guid.Empty)
        {
            throw new ArgumentException("Assistant audit metadata is invalid.");
        }

        return Create(
            eventName,
            outcome,
            reason,
            retentionClass,
            occurredAt,
            accountId,
            sessionId,
            resourceType: "AssistantConnection",
            resourceId: connectionId,
            authorizationSummary: SummarizePermissions(permissions));
    }

    internal static SecurityAuditEvent AssistantChangedReadingList(
        Guid accountId,
        AssistantCredentialKind credentialKind,
        Guid credentialId,
        IReadOnlyList<string> permissions,
        AssistantListChange change,
        DateTimeOffset occurredAt) =>
        ForAssistantChange(
            "AssistantReadingListChanged",
            accountId,
            credentialKind,
            credentialId,
            permissions,
            change,
            occurredAt);

    internal static SecurityAuditEvent AssistantChangedCategories(
        Guid accountId,
        AssistantCredentialKind credentialKind,
        Guid credentialId,
        IReadOnlyList<string> permissions,
        AssistantCategoryChange change,
        DateTimeOffset occurredAt) =>
        ForAssistantChange(
            "AssistantCategoriesChanged",
            accountId,
            credentialKind,
            credentialId,
            permissions,
            change,
            occurredAt);

    internal static SecurityAuditEvent AssistantChangedData(
        Guid accountId,
        AssistantCredentialKind credentialKind,
        Guid credentialId,
        IReadOnlyList<string> permissions,
        AssistantDataChange change,
        DateTimeOffset occurredAt) =>
        ForAssistantChange(
            "AssistantDataChanged",
            accountId,
            credentialKind,
            credentialId,
            permissions,
            change,
            occurredAt);

    private static SecurityAuditEvent ForAssistantChange<TChange>(
        string eventName,
        Guid accountId,
        AssistantCredentialKind credentialKind,
        Guid credentialId,
        IReadOnlyList<string> permissions,
        TChange change,
        DateTimeOffset occurredAt)
        where TChange : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (accountId == Guid.Empty ||
            credentialId == Guid.Empty ||
            !Enum.IsDefined(credentialKind) ||
            !Enum.IsDefined(change))
        {
            throw new ArgumentException("Assistant audit metadata is invalid.");
        }

        return Create(
            eventName,
            "Succeeded",
            change.ToString(),
            AuditRetentionClass.StandardAccountLibrary,
            occurredAt,
            accountId,
            resourceType: credentialKind == AssistantCredentialKind.AccessKey
                ? "AccessKey"
                : "AssistantConnection",
            resourceId: credentialId,
            authorizationSummary: SummarizePermissions(permissions));
    }

    private static readonly (string Permission, string Name)[] ChangeNames =
    [
        (AccessPermissions.ListsWrite, "List"),
        (AccessPermissions.CategoriesWrite, "Categories"),
        (AccessPermissions.BooksWrite, "Books"),
        (AccessPermissions.LocationsWrite, "Places"),
        (AccessPermissions.ReadingWrite, "Readings"),
        (AccessPermissions.SessionsWrite, "Timer"),
        (AccessPermissions.GoalsWrite, "Goal"),
        (AccessPermissions.ReadingNotesWrite, "Notes"),
    ];

    // At most 128 characters, the width of the column.
    private static string SummarizePermissions(IReadOnlyList<string> permissions)
    {
        string changes = string.Concat(ChangeNames
            .Where(change => permissions.Contains(change.Permission))
            .Select(change => change.Name));
        bool sensitive = permissions.Any(AccessPermissions.IsSensitive);
        return (changes.Length == 0 ? string.Empty : "Write" + changes) +
            (sensitive ? "ReadSensitive" : changes.Length == 0 ? "Read" : string.Empty);
    }

    private static SecurityAuditEvent ForNativeGrant(
        string eventName,
        string outcome,
        string reason,
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Native grant audit metadata is invalid.");
        return Create(
            eventName,
            outcome,
            reason,
            AuditRetentionClass.CriticalSecurityAdmin,
            occurredAt,
            accountId,
            sessionId);
    }

    internal static SecurityAuditEvent LibraryCreatorOwnerAssigned(
        Guid accountId,
        Guid sessionId,
        Guid libraryId,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Library audit metadata is invalid.");
        if (libraryId == Guid.Empty)
        {
            throw new ArgumentException("Library audit metadata is invalid.");
        }

        return Create(
            "LibraryMembershipChanged",
            "Succeeded",
            "CreatorOwnerAssigned",
            AuditRetentionClass.StandardAccountLibrary,
            occurredAt,
            accountId,
            sessionId,
            resourceType: "Library",
            resourceId: libraryId,
            libraryId: libraryId,
            authorizationSummary: "Owner");
    }

    internal static SecurityAuditEvent LibraryInvitationChanged(
        Guid accountId,
        Guid sessionId,
        Guid libraryId,
        Guid invitationId,
        string role,
        string reason,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Invitation audit metadata is invalid.");
        if (libraryId == Guid.Empty ||
            invitationId == Guid.Empty ||
            role is not ("Admin" or "Editor" or "Viewer") ||
            reason is not ("InvitationCreated" or "InvitationRevoked" or "InvitationAccepted"))
        {
            throw new ArgumentException("Invitation audit metadata is invalid.");
        }

        return Create(
            "LibraryInvitationChanged",
            "Succeeded",
            reason,
            AuditRetentionClass.StandardAccountLibrary,
            occurredAt,
            accountId,
            sessionId,
            resourceType: "LibraryInvitation",
            resourceId: invitationId,
            libraryId: libraryId,
            authorizationSummary: role);
    }

    internal static SecurityAuditEvent LibraryMembershipAssigned(
        Guid accountId,
        Guid sessionId,
        Guid libraryId,
        string role,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Membership audit metadata is invalid.");
        if (libraryId == Guid.Empty ||
            role is not ("Admin" or "Editor" or "Viewer"))
        {
            throw new ArgumentException("Membership audit metadata is invalid.");
        }

        return Create(
            "LibraryMembershipChanged",
            "Succeeded",
            "InvitedRoleAssigned",
            AuditRetentionClass.StandardAccountLibrary,
            occurredAt,
            accountId,
            sessionId,
            resourceType: "Library",
            resourceId: libraryId,
            libraryId: libraryId,
            authorizationSummary: role);
    }

    internal static SecurityAuditEvent LibraryMemberManaged(
        Guid accountId,
        Guid sessionId,
        Guid libraryId,
        Guid targetAccountId,
        string role,
        string reason,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Membership audit metadata is invalid.");
        if (libraryId == Guid.Empty || targetAccountId == Guid.Empty ||
            role is not ("Admin" or "Editor" or "Viewer") ||
            reason is not ("MemberRoleChanged" or "MemberRemoved"))
        {
            throw new ArgumentException("Membership audit metadata is invalid.");
        }

        return Create(
            "LibraryMemberChanged",
            "Succeeded",
            reason,
            AuditRetentionClass.StandardAccountLibrary,
            occurredAt,
            accountId,
            sessionId,
            resourceType: "Account",
            resourceId: targetAccountId,
            libraryId: libraryId,
            authorizationSummary: role);
    }

    internal static SecurityAuditEvent InvitedAccountCreated(
        Guid accountId,
        Guid libraryId,
        Guid invitationId,
        string role,
        DateTimeOffset occurredAt)
    {
        if (accountId == Guid.Empty || libraryId == Guid.Empty || invitationId == Guid.Empty ||
            role is not ("Admin" or "Editor" or "Viewer") ||
            occurredAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Invited account audit metadata is invalid.");
        }

        return Create(
            "InvitedAccountCreated",
            "Succeeded",
            "InvitationAccepted",
            AuditRetentionClass.StandardAccountLibrary,
            occurredAt,
            resourceType: "Account",
            resourceId: accountId,
            libraryId: libraryId,
            authorizationSummary: role);
    }

    internal static SecurityAuditEvent InvitationRateLimited(
        byte[] anonymousSubjectDigest,
        DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(anonymousSubjectDigest);
        if (anonymousSubjectDigest.Length != 32 || occurredAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Invitation abuse audit metadata is invalid.");
        }

        return Create(
            "LibraryInvitationAbuse",
            "Denied",
            "RateLimited",
            AuditRetentionClass.PseudonymousAbuse,
            occurredAt,
            anonymousSubjectDigest: anonymousSubjectDigest);
    }

    internal static SecurityAuditEvent LibraryInvitationManagementDenied(
        Guid accountId,
        Guid sessionId,
        Guid libraryId,
        string operation,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Invitation audit metadata is invalid.");
        if (libraryId == Guid.Empty || operation is not ("Create" or "List" or "Revoke"))
        {
            throw new ArgumentException("Invitation audit metadata is invalid.");
        }

        return Create(
            "LibraryInvitationManagement",
            "Denied",
            operation + "Forbidden",
            AuditRetentionClass.StandardAccountLibrary,
            occurredAt,
            accountId,
            sessionId,
            resourceType: "Library",
            resourceId: libraryId,
            libraryId: libraryId,
            authorizationSummary: "Forbidden");
    }

    internal static SecurityAuditEvent LibraryMembershipManagementDenied(
        Guid accountId,
        Guid sessionId,
        Guid libraryId,
        string operation,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Membership audit metadata is invalid.");
        if (libraryId == Guid.Empty || operation is not ("List" or "ChangeRole" or "Remove"))
        {
            throw new ArgumentException("Membership audit metadata is invalid.");
        }

        return Create(
            "LibraryMembershipManagement",
            "Denied",
            operation + "Forbidden",
            AuditRetentionClass.StandardAccountLibrary,
            occurredAt,
            accountId,
            sessionId,
            resourceType: "Library",
            resourceId: libraryId,
            libraryId: libraryId,
            authorizationSummary: "Forbidden");
    }

    // Every access key, connected assistant and signed-in phone ended with them.
    internal static SecurityAuditEvent SignInKeysReplaced(DateTimeOffset occurredAt) =>
        Create(
            "SignInKeysReplaced",
            "Succeeded",
            "KeyRingLost",
            AuditRetentionClass.CriticalSecurityAdmin,
            occurredAt);

    internal static SecurityAuditEvent RetentionCleanup(DateTimeOffset occurredAt) =>
        Create(
            "SecurityAuditRetentionCleanup",
            "Succeeded",
            "ExpiredEventsRemoved",
            AuditRetentionClass.CriticalSecurityAdmin,
            occurredAt);

    private static SecurityAuditEvent ForAuthenticatedSession(
        string eventName,
        string outcome,
        string reason,
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt)
    {
        ValidateSession(accountId, sessionId, occurredAt, "Session audit metadata is invalid.");
        return Create(
            eventName,
            outcome,
            reason,
            AuditRetentionClass.StandardAccountLibrary,
            occurredAt,
            accountId,
            sessionId);
    }

    private static SecurityAuditEvent Create(
        string eventName,
        string outcome,
        string reason,
        string retentionClass,
        DateTimeOffset occurredAt,
        Guid? actorAccountId = null,
        Guid? sessionId = null,
        byte[]? anonymousSubjectDigest = null,
        string? resourceType = null,
        Guid? resourceId = null,
        Guid? libraryId = null,
        string? authorizationSummary = null)
    {
        if (occurredAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(occurredAt));
        }

        return new SecurityAuditEvent
        {
            Id = Guid.CreateVersion7(),
            Event = eventName,
            Outcome = outcome,
            Reason = reason,
            ActorAccountId = actorAccountId,
            SessionId = sessionId,
            ResourceType = resourceType,
            ResourceId = resourceId,
            LibraryId = libraryId,
            AuthorizationSummary = authorizationSummary,
            AnonymousSubjectDigest = anonymousSubjectDigest is null
                ? null
                : [.. anonymousSubjectDigest],
            RetentionClass = retentionClass,
            RetentionPolicyVersion = AuditRetentionPolicy.Version,
            OccurredAt = occurredAt,
            ExpiresAt = occurredAt.Add(AuditRetentionPolicy.Lifetime(retentionClass)),
            LegalOrIncidentHold = false,
            CorrelationId = Activity.Current?.TraceId.ToString()
                ?? ActivityTraceId.CreateRandom().ToString(),
        };
    }

    private static void ValidateSession(
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt,
        string message)
    {
        if (accountId == Guid.Empty || sessionId == Guid.Empty || occurredAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException(message);
        }
    }
}

internal static class AuditRetentionClass
{
    internal const string CriticalSecurityAdmin = "critical_security_admin";
    internal const string StandardAccountLibrary = "standard_account_library";
    internal const string PseudonymousAbuse = "pseudonymous_abuse";
}

internal static class AuditRetentionPolicy
{
    internal const int Version = 1;

    internal static TimeSpan Lifetime(string retentionClass) => retentionClass switch
    {
        AuditRetentionClass.CriticalSecurityAdmin => TimeSpan.FromDays(730),
        AuditRetentionClass.StandardAccountLibrary => TimeSpan.FromDays(365),
        AuditRetentionClass.PseudonymousAbuse => TimeSpan.FromDays(90),
        _ => throw new ArgumentOutOfRangeException(
            nameof(retentionClass),
            "The audit retention class is unsupported."),
    };
}
