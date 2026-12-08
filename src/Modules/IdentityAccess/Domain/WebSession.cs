using System.Security.Cryptography;

namespace Legivum.Modules.IdentityAccess.Domain;

internal sealed class WebSession
{
    // Native grant sessions are versioned apart from browser cookie sessions so
    // the cookie authenticator can never resolve one by accident.
    internal const short NativeTokenVersion = 100;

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

    // The account's security stamp when this session was created. A request
    // is accepted only while it still matches, so rotating the stamp (a
    // password reset) ends every session, including one created concurrently
    // from the credential the reset replaced.
    internal Guid SecurityStamp { get; private set; }

    internal static WebSession Create(
        Guid accountId,
        Guid securityStamp,
        byte[] tokenHash,
        short tokenVersion,
        DateTimeOffset now,
        DateTimeOffset idleExpiresAt,
        DateTimeOffset absoluteExpiresAt)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);
        if (accountId == Guid.Empty ||
            securityStamp == Guid.Empty ||
            tokenHash.Length != 32 ||
            tokenVersion <= 0)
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
            SecurityStamp = securityStamp,
            TokenHash = [.. tokenHash],
            TokenVersion = tokenVersion,
            DeviceLabel = "Web",
            CreatedAt = now,
            LastSeenAt = now,
            IdleExpiresAt = idleExpiresAt,
            AbsoluteExpiresAt = absoluteExpiresAt,
        };
    }

    // A native OAuth grant is a real, individually revocable device session, so
    // it gets a session record like any other. It differs in one way: the
    // session secret is generated and discarded here and is never handed to a
    // client. Nothing can therefore present this session as a browser cookie;
    // the OAuth refresh token is the only credential bound to the grant, and
    // revoking this record revokes the device (D-057).
    internal static WebSession CreateForNativeGrant(
        Guid accountId,
        Guid securityStamp,
        string deviceLabel,
        DateTimeOffset now,
        DateTimeOffset expiresAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceLabel);
        byte[] unissuedSecret = RandomNumberGenerator.GetBytes(32);
        try
        {
            WebSession session = Create(
                accountId,
                securityStamp,
                SHA256.HashData(unissuedSecret),
                NativeTokenVersion,
                now,
                expiresAt,
                expiresAt);
            session.DeviceLabel = deviceLabel;
            return session;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(unissuedSecret);
        }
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
