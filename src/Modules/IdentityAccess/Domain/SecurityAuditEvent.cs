namespace Legivum.Modules.IdentityAccess.Domain;

internal sealed class SecurityAuditEvent
{
    private SecurityAuditEvent()
    {
    }

    private SecurityAuditEvent(
        string reason,
        DateTimeOffset occurredAt)
    {
        Id = Guid.CreateVersion7();
        Event = "InstanceSetupLinkIssued";
        Outcome = "Succeeded";
        Reason = reason;
        OccurredAt = occurredAt;
        CorrelationId = Guid.CreateVersion7();
    }

    private SecurityAuditEvent(
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt)
    {
        Id = Guid.CreateVersion7();
        Event = "InstanceSetupCompleted";
        Outcome = "Succeeded";
        Reason = "FirstAdministratorCreated";
        ActorAccountId = accountId;
        SessionId = sessionId;
        OccurredAt = occurredAt;
        CorrelationId = Guid.CreateVersion7();
    }

    internal Guid Id { get; private set; }

    internal string Event { get; private set; } = string.Empty;

    internal string Outcome { get; private set; } = string.Empty;

    internal string Reason { get; private set; } = string.Empty;

    internal Guid? ActorAccountId { get; private set; }

    internal Guid? SessionId { get; private set; }

    internal byte[]? AnonymousSubjectDigest { get; private set; }

    internal DateTimeOffset OccurredAt { get; private set; }

    internal Guid CorrelationId { get; private set; }

    internal static SecurityAuditEvent SetupLinkIssued(
        bool rotated,
        DateTimeOffset occurredAt)
    {
        if (occurredAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(occurredAt));
        }

        return new SecurityAuditEvent(
            rotated ? "Rotated" : "Created",
            occurredAt);
    }

    internal static SecurityAuditEvent SetupCompleted(
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt)
    {
        if (accountId == Guid.Empty || sessionId == Guid.Empty || occurredAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Setup audit metadata is invalid.");
        }

        return new SecurityAuditEvent(accountId, sessionId, occurredAt);
    }

    internal static SecurityAuditEvent LoginFailed(
        byte[] anonymousSubjectDigest,
        DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(anonymousSubjectDigest);
        if (anonymousSubjectDigest.Length != 32 || occurredAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Login audit metadata is invalid.");
        }

        return new SecurityAuditEvent
        {
            Id = Guid.CreateVersion7(),
            Event = "LocalLogin",
            Outcome = "Failed",
            Reason = "InvalidCredentials",
            AnonymousSubjectDigest = [.. anonymousSubjectDigest],
            OccurredAt = occurredAt,
            CorrelationId = Guid.CreateVersion7(),
        };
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

    private static SecurityAuditEvent ForAuthenticatedSession(
        string eventName,
        string outcome,
        string reason,
        Guid accountId,
        Guid sessionId,
        DateTimeOffset occurredAt)
    {
        if (accountId == Guid.Empty || sessionId == Guid.Empty || occurredAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Session audit metadata is invalid.");
        }

        return new SecurityAuditEvent
        {
            Id = Guid.CreateVersion7(),
            Event = eventName,
            Outcome = outcome,
            Reason = reason,
            ActorAccountId = accountId,
            SessionId = sessionId,
            OccurredAt = occurredAt,
            CorrelationId = Guid.CreateVersion7(),
        };
    }
}
