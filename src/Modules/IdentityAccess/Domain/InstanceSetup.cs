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
}

internal enum SetupStatus
{
    Pending,
    Completed,
}
