namespace Legivum.Modules.IdentityAccess.Domain;

internal sealed class LocalCredential
{
    private LocalCredential()
    {
    }

    internal Guid AccountId { get; private set; }

    internal string PasswordHash { get; private set; } = string.Empty;

    internal string HashAlgorithm { get; private set; } = string.Empty;

    internal int HashVersion { get; private set; }

    internal const string CurrentHashAlgorithm = "AspNetIdentityV3-PBKDF2-SHA512";
    internal const int CurrentHashVersion = 1;

    internal DateTimeOffset CreatedAt { get; private set; }

    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static LocalCredential Create(
        Guid accountId,
        string passwordHash,
        DateTimeOffset now)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Account ID is required.", nameof(accountId));
        }
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new ArgumentException("Password hash is required.", nameof(passwordHash));
        }
        if (now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(now));
        }

        return new LocalCredential
        {
            AccountId = accountId,
            PasswordHash = passwordHash,
            HashAlgorithm = "AspNetIdentityV3-PBKDF2-SHA512",
            HashVersion = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    // A reset replaces the secret itself; the hashing scheme is the same one a
    // hash upgrade writes.
    internal void ReplacePassword(string passwordHash, DateTimeOffset now) =>
        UpgradePasswordHash(passwordHash, now);

    internal void UpgradePasswordHash(string passwordHash, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new ArgumentException("Password hash is required.", nameof(passwordHash));
        }
        if (now.Offset != TimeSpan.Zero || now < UpdatedAt)
        {
            throw new ArgumentException("Password hash timestamp is invalid.", nameof(now));
        }

        PasswordHash = passwordHash;
        HashAlgorithm = CurrentHashAlgorithm;
        HashVersion = CurrentHashVersion;
        UpdatedAt = now;
    }
}
