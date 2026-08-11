using System.ComponentModel.DataAnnotations;

namespace Legivum.Modules.IdentityAccess.Contracts;

public sealed record CompleteSetupRequest(
    [property: StringLength(46, MinimumLength = 46)] string Credential,
    [property: StringLength(64, MinimumLength = 3)] string Username,
    [property: StringLength(128, MinimumLength = 12)] string Password);

public sealed record CompleteSetupResponse(
    Guid AccountId,
    string Username,
    bool IsInstanceAdmin,
    string CsrfToken);
