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
}

internal enum SetupStatus
{
    Pending,
    Completed,
}
