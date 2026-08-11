namespace Legivum.Modules.IdentityAccess.Contracts;

public interface ISetupLinkIssuer
{
    Task<SetupLinkCredential> IssueAsync(CancellationToken cancellationToken);
}

public sealed record SetupLinkCredential(
    short Version,
    string Token,
    DateTimeOffset ExpiresAt);

public sealed class SetupLinkUnavailableException : Exception
{
    public SetupLinkUnavailableException()
        : base("Instance setup is already complete.")
    {
    }
}
