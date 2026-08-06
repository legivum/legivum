namespace Legivum.Modules.IdentityAccess.Domain;

internal sealed class WebSession
{
    private WebSession()
    {
    }

    internal Guid Id { get; private set; }

    internal Guid AccountId { get; private set; }

    internal byte[] TokenHash { get; private set; } = [];

    internal short TokenVersion { get; private set; }

    internal string? DeviceLabel { get; private set; }

    internal DateTimeOffset CreatedAt { get; private set; }

    internal DateTimeOffset LastSeenAt { get; private set; }

    internal DateTimeOffset IdleExpiresAt { get; private set; }

    internal DateTimeOffset AbsoluteExpiresAt { get; private set; }

    internal DateTimeOffset? RevokedAt { get; private set; }
}
