using System.ComponentModel.DataAnnotations;

namespace Legivum.Modules.IdentityAccess.Contracts;

public sealed record LoginRequest(
    [property: StringLength(64, MinimumLength = 3)] string Username,
    [property: StringLength(128, MinimumLength = 1)] string Password);

public sealed record AuthenticatedAccountResponse(
    Guid AccountId,
    string Username,
    bool IsInstanceAdmin,
    string CsrfToken);
