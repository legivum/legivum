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
}
