using System.Security.Cryptography;

namespace Legivum.Modules.IdentityAccess.Domain;

// One outstanding password reset credential per account. Only the SHA-256 of
// the 32-byte secret is stored; issuing a new link replaces the previous one,
// and consuming the credential deletes the row.
internal sealed class PasswordReset
{
    private PasswordReset()
    {
    }

    internal Guid AccountId { get; private set; }

    internal byte[] CredentialHash { get; private set; } = [];

    internal short CredentialVersion { get; private set; }

    internal DateTimeOffset IssuedAt { get; private set; }

    internal DateTimeOffset ExpiresAt { get; private set; }

    internal static PasswordReset Issue(
        Guid accountId,
        byte[] credentialHash,
        short credentialVersion,
        DateTimeOffset now,
        DateTimeOffset expiresAt)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Account ID is required.", nameof(accountId));
        }

        var reset = new PasswordReset { AccountId = accountId };
        reset.Rotate(credentialHash, credentialVersion, now, expiresAt);
        return reset;
    }

    internal void Rotate(
        byte[] credentialHash,
        short credentialVersion,
        DateTimeOffset now,
        DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(credentialHash);
        if (credentialHash.Length != 32)
        {
            throw new ArgumentException("Credential hash must contain 32 bytes.", nameof(credentialHash));
        }
        if (credentialVersion <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(credentialVersion));
        }
        if (now.Offset != TimeSpan.Zero || expiresAt.Offset != TimeSpan.Zero || expiresAt <= now)
        {
            throw new ArgumentException("Reset timestamps are invalid.", nameof(expiresAt));
        }

        CredentialHash = [.. credentialHash];
        CredentialVersion = credentialVersion;
        IssuedAt = now;
        ExpiresAt = expiresAt;
    }

    internal bool CanConsume(
        short credentialVersion,
        ReadOnlySpan<byte> credentialHash,
        DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(now));
        }

        return CredentialVersion == credentialVersion &&
            ExpiresAt > now &&
            CredentialHash is { Length: 32 } storedHash &&
            credentialHash.Length == storedHash.Length &&
            CryptographicOperations.FixedTimeEquals(storedHash, credentialHash);
    }
}
