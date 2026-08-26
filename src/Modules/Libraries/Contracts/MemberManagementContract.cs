using System.ComponentModel.DataAnnotations;

namespace Legivum.Modules.Libraries.Contracts;

public sealed record LibraryMemberListItemResponse(
    Guid AccountId,
    string Username,
    string Role,
    DateTimeOffset JoinedAt);

public sealed record LibraryMemberListResponse(
    IReadOnlyList<LibraryMemberListItemResponse> Items,
    string? NextCursor);

public sealed record ChangeLibraryMemberRoleRequest(
    [property: StringLength(16, MinimumLength = 5)] string Role);
