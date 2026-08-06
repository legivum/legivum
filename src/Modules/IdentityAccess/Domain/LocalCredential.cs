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

    internal DateTimeOffset CreatedAt { get; private set; }

    internal DateTimeOffset UpdatedAt { get; private set; }
}
