namespace Legivum.Modules.IdentityAccess.Contracts;

public interface IInvitedAccountProvisioner
{
    Task<InvitedAccountProvisioningResult> ProvisionAsync(
        InvitedAccountProvisioningRequest request,
        CancellationToken cancellationToken);
}

public sealed record InvitedAccountProvisioningRequest(
    string Username,
    string Password,
    Guid LibraryId,
    Guid InvitationId,
    string Role);

public sealed record InvitedAccountProvisioningResult(
    InvitedAccountProvisioningStatus Status,
    Guid AccountId,
    string Username,
    Guid SessionId,
    string SessionToken,
    DateTimeOffset SessionExpiresAt)
{
    public static InvitedAccountProvisioningResult Invalid { get; } =
        Empty(InvitedAccountProvisioningStatus.Invalid);
    public static InvitedAccountProvisioningResult UsernameUnavailable { get; } =
        Empty(InvitedAccountProvisioningStatus.UsernameUnavailable);

    public static InvitedAccountProvisioningResult Success(
        Guid accountId,
        string username,
        Guid sessionId,
        string sessionToken,
        DateTimeOffset sessionExpiresAt) =>
        new(
            InvitedAccountProvisioningStatus.Success,
            accountId,
            username,
            sessionId,
            sessionToken,
            sessionExpiresAt);

    private static InvitedAccountProvisioningResult Empty(
        InvitedAccountProvisioningStatus status) =>
        new(status, Guid.Empty, string.Empty, Guid.Empty, string.Empty, default);
}

public enum InvitedAccountProvisioningStatus
{
    Success,
    Invalid,
    UsernameUnavailable,
}

public interface IWebSessionResponseWriter
{
    string Write(
        IWebSessionResponseContext context,
        string sessionToken,
        DateTimeOffset sessionExpiresAt);
}

public interface IWebSessionResponseContext
{
    bool IsHttps { get; }

    string Issue(
        string cookieName,
        string sessionToken,
        WebSessionCookieInstruction instruction);
}

public sealed record WebSessionCookieInstruction(
    bool HttpOnly,
    bool Secure,
    bool SameSiteStrict,
    string Path,
    DateTimeOffset ExpiresAt);
