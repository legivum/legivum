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

    internal static WebSession Create(
        Guid accountId,
        byte[] tokenHash,
        short tokenVersion,
        DateTimeOffset now,
        DateTimeOffset idleExpiresAt,
        DateTimeOffset absoluteExpiresAt)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);
        if (accountId == Guid.Empty || tokenHash.Length != 32 || tokenVersion <= 0)
        {
            throw new ArgumentException("Session identity is invalid.");
        }
        if (now.Offset != TimeSpan.Zero ||
            idleExpiresAt.Offset != TimeSpan.Zero ||
            absoluteExpiresAt.Offset != TimeSpan.Zero ||
            now >= idleExpiresAt ||
            idleExpiresAt > absoluteExpiresAt)
        {
            throw new ArgumentException("Session expiry is invalid.");
        }

        return new WebSession
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            TokenHash = [.. tokenHash],
            TokenVersion = tokenVersion,
            DeviceLabel = "Web",
            CreatedAt = now,
            LastSeenAt = now,
            IdleExpiresAt = idleExpiresAt,
            AbsoluteExpiresAt = absoluteExpiresAt,
        };
    }

    internal bool Touch(DateTimeOffset now, TimeSpan idleLifetime)
    {
        if (now.Offset != TimeSpan.Zero || idleLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentException("Session activity metadata is invalid.");
        }
        if (RevokedAt is not null ||
            now < LastSeenAt ||
            now >= IdleExpiresAt ||
            now >= AbsoluteExpiresAt)
        {
            return false;
        }

        DateTimeOffset nextIdleExpiry = now.Add(idleLifetime);
        LastSeenAt = now;
        IdleExpiresAt = nextIdleExpiry < AbsoluteExpiresAt
            ? nextIdleExpiry
            : AbsoluteExpiresAt;
        return true;
    }

    internal bool Revoke(DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero || now < LastSeenAt)
        {
            throw new ArgumentException("Session revoke timestamp is invalid.", nameof(now));
        }
        if (RevokedAt is not null)
        {
            return false;
        }

        RevokedAt = now;
        return true;
    }
}
