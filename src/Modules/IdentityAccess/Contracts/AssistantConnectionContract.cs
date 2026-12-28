using System.ComponentModel.DataAnnotations;

namespace Legivum.Modules.IdentityAccess.Contracts;

public sealed record AssistantConnectionResponse(
    Guid Id,
    // What the assistant calls itself; the host is what Legivum knows.
    string ClientName,
    string ClientHost,
    IReadOnlyList<string> Permissions,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt);

public sealed record AssistantConnectionListResponse(
    IReadOnlyList<AssistantConnectionResponse> Items);

public sealed record ReviewAssistantRequest(
    [property: StringLength(8192, MinimumLength = 1)] string Request);

public sealed record AssistantRequestResponse(
    string ClientName,
    string ClientHost,
    // Where the browser goes after the answer.
    string ReturnHost,
    bool ReturnsToThisDevice,
    IReadOnlyList<string> RequestedPermissions,
    // The same request as the areas a person chooses from.
    IReadOnlyList<PermissionArea> Areas);

public sealed record AnswerAssistantRequest(
    [property: StringLength(8192, MinimumLength = 1)] string Request,
    bool Allow,
    IReadOnlyList<string>? Permissions = null,
    int? ExpiresInDays = null,
    [property: StringLength(128)] string? Password = null);

public sealed record AssistantAnswerResponse(
    // A path of this instance that finishes the sign-in.
    string ContinueAt);
