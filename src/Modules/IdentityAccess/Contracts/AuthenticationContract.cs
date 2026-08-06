namespace Legivum.Modules.IdentityAccess.Contracts;

public sealed record LoginRequest(string Username, string Password);

public sealed record AuthenticatedAccountResponse(
    Guid AccountId,
    string Username,
    bool IsInstanceAdmin,
    string CsrfToken);
