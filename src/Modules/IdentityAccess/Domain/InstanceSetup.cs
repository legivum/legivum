using System.Security.Cryptography;

namespace Legivum.Modules.IdentityAccess.Domain;

internal sealed class InstanceSetup
{
    internal const short SingletonId = 1;

    private InstanceSetup()
    {
    }

    internal short Id { get; private set; }

    internal SetupStatus Status { get; private set; }

    internal byte[]? CredentialHash { get; private set; }

    internal short? CredentialVersion { get; private set; }

    internal DateTimeOffset? CredentialExpiresAt { get; private set; }

    internal long Generation { get; private set; }

    internal DateTimeOffset? CompletedAt { get; private set; }

    internal Guid? CompletedByAccountId { get; private set; }

    internal void RotateCredential(
        byte[] credentialHash,
        short credentialVersion,
        DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(credentialHash);
        if (Status != SetupStatus.Pending)
        {
            throw new InvalidOperationException("Instance setup is already complete.");
        }
        if (credentialHash.Length != 32)
        {
            throw new ArgumentException("Credential hash must contain 32 bytes.", nameof(credentialHash));
        }
        if (credentialVersion <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(credentialVersion));
        }
        if (expiresAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Expiry must use UTC.", nameof(expiresAt));
        }

        CredentialHash = [.. credentialHash];
        CredentialVersion = credentialVersion;
        CredentialExpiresAt = expiresAt;
        Generation = checked(Generation + 1);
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

        return Status == SetupStatus.Pending &&
            CredentialVersion == credentialVersion &&
            CredentialExpiresAt > now &&
            CredentialHash is { Length: 32 } storedHash &&
            credentialHash.Length == storedHash.Length &&
            CryptographicOperations.FixedTimeEquals(storedHash, credentialHash);
    }

    internal bool HasLiveCredential(short credentialVersion, DateTimeOffset now) =>
        Status == SetupStatus.Pending &&
        CredentialVersion == credentialVersion &&
        CredentialExpiresAt > now;

    internal void Complete(Guid administratorId, DateTimeOffset now)
    {
        if (administratorId == Guid.Empty || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Setup completion metadata is invalid.");
        }
        if (Status != SetupStatus.Pending)
        {
            throw new InvalidOperationException("Instance setup is already complete.");
        }

        Status = SetupStatus.Completed;
        CredentialHash = null;
        CredentialVersion = null;
        CredentialExpiresAt = null;
        CompletedAt = now;
        CompletedByAccountId = administratorId;
    }
}

internal enum SetupStatus
{
    Pending,
    Completed,
}
