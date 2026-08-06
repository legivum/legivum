namespace Legivum.Modules.IdentityAccess.Contracts;

public sealed record CompleteSetupRequest(
    string Credential,
    string Username,
    string Password);

public sealed record CompleteSetupResponse(
    Guid AccountId,
    string Username,
    bool IsInstanceAdmin,
    string CsrfToken);
