namespace Legivum.Modules.IdentityAccess.Domain;

// A personal key an account gives to an assistant, a program or a device. It is
// accepted on the assistant endpoint and on the API endpoints open to keys, and
// stores a keyed hash of its secret, never the secret itself.
internal sealed class AccessKey
{
    internal const int MaximumNameLength = 64;
    internal const int PublicIdLength = 16;
    internal const short CurrentHashVersion = 1;

    private AccessKey()
    {
    }

    internal Guid Id { get; private set; }

    internal Guid AccountId { get; private set; }

    // Finds the record; it proves nothing.
    internal string PublicId { get; private set; } = string.Empty;

    internal byte[] SecretHash { get; private set; } = [];

    internal short HashVersion { get; private set; }

    internal string Name { get; private set; } = string.Empty;

    internal string[] Permissions { get; private set; } = [];

    // The account's stamp when the key was made. A password reset rotates the
    // stamp and so ends the keys together with the sessions.
    internal Guid SecurityStamp { get; private set; }

    internal DateTimeOffset CreatedAt { get; private set; }

    internal DateTimeOffset ExpiresAt { get; private set; }

    internal DateTimeOffset? LastUsedAt { get; private set; }

    internal DateTimeOffset? RevokedAt { get; private set; }

    internal static AccessKey Create(
        Guid accountId,
        Guid securityStamp,
        string publicId,
        byte[] secretHash,
        string name,
        IReadOnlyList<string> permissions,
        DateTimeOffset now,
        DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(publicId);
        ArgumentNullException.ThrowIfNull(secretHash);
        ArgumentNullException.ThrowIfNull(permissions);
        if (accountId == Guid.Empty ||
            securityStamp == Guid.Empty ||
            publicId.Length != PublicIdLength ||
            secretHash.Length != 32 ||
            permissions.Count == 0)
        {
            throw new ArgumentException("Access key identity is invalid.");
        }
        if (!TryNormalizeName(name, out string normalizedName))
        {
            throw new ArgumentException("Access key name is invalid.", nameof(name));
        }
        if (now.Offset != TimeSpan.Zero ||
            expiresAt.Offset != TimeSpan.Zero ||
            now >= expiresAt)
        {
            throw new ArgumentException("Access key expiry is invalid.");
        }

        return new AccessKey
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            SecurityStamp = securityStamp,
            PublicId = publicId,
            SecretHash = [.. secretHash],
            HashVersion = CurrentHashVersion,
            Name = normalizedName,
            Permissions = [.. permissions],
            CreatedAt = now,
            ExpiresAt = expiresAt,
        };
    }

    internal static bool TryNormalizeName(string? name, out string normalized)
    {
        normalized = name?.Trim() ?? string.Empty;
        return normalized.Length is > 0 and <= MaximumNameLength &&
            !normalized.Any(char.IsControl);
    }

    internal bool Revoke(DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero || now < CreatedAt)
        {
            throw new ArgumentException("Access key revoke timestamp is invalid.", nameof(now));
        }
        if (RevokedAt is not null)
        {
            return false;
        }

        RevokedAt = now;
        return true;
    }
}
