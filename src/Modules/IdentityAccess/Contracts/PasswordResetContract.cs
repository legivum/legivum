using System.ComponentModel.DataAnnotations;

namespace Legivum.Modules.IdentityAccess.Contracts;

// Issued by the operator from the server console, like the setup link: the
// credential is never sent by email or exposed over HTTP.
public interface IPasswordResetLinkIssuer
{
    Task<PasswordResetLinkCredential> IssueAsync(
        string username,
        CancellationToken cancellationToken);
}

public sealed record PasswordResetLinkCredential(
    short Version,
    string Token,
    string Username,
    DateTimeOffset ExpiresAt);

public sealed class PasswordResetUnavailableException : Exception
{
    public PasswordResetUnavailableException()
        : base("No active account has this username.")
    {
    }
}

// Lets the operator recover a forgotten username from the console.
public interface IAccountListing
{
    Task<IReadOnlyList<AccountListingItem>> ListAsync(CancellationToken cancellationToken);
}

public sealed record AccountListingItem(
    string Username,
    bool IsInstanceAdmin,
    bool IsActive,
    DateTimeOffset CreatedAt);

public sealed record CompletePasswordResetRequest(
    [property: StringLength(46, MinimumLength = 46)] string Credential,
    [property: StringLength(128, MinimumLength = 12)] string Password);
