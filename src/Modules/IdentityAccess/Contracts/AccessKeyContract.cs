using System.ComponentModel.DataAnnotations;

namespace Legivum.Modules.IdentityAccess.Contracts;

public sealed record CreateAccessKeyRequest(
    [property: StringLength(64, MinimumLength = 1)] string Name,
    IReadOnlyList<string> Permissions,
    int ExpiresInDays,
    [property: StringLength(128, MinimumLength = 1)] string Password);

public sealed record AccessKeyResponse(
    Guid Id,
    string Name,
    // The public part of the key, so its owner can tell two keys apart.
    string Hint,
    IReadOnlyList<string> Permissions,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt);

public sealed record AccessKeyListResponse(
    // Where assistants connect, under the instance's canonical origin.
    string Endpoint,
    IReadOnlyList<AccessKeyResponse> Items,
    // What a new key can be allowed to do on this server.
    IReadOnlyList<PermissionArea> Areas);

public sealed record CreatedAccessKeyResponse(
    AccessKeyResponse Key,
    // Returned by this one response and never again.
    string Secret);
