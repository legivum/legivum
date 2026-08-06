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

    internal byte[]? AnonymousSubjectDigest { get; private set; }

    internal DateTimeOffset OccurredAt { get; private set; }

    internal Guid CorrelationId { get; private set; }
}
