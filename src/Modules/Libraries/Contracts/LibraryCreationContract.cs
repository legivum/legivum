namespace Legivum.Modules.Libraries.Contracts;

public sealed record CreateLibraryRequest(
    string Name,
    string? Description = null,
    bool IsVisibleOnProfile = false);

public sealed record LibraryResponse(
    Guid Id,
    string Name,
    string? Description,
    bool IsVisibleOnProfile,
    string Role,
    DateTimeOffset CreatedAt);

public sealed record LibraryListItemResponse(
    Guid Id,
    string Name,
    string? Description,
    bool IsVisibleOnProfile,
    string Role,
    DateTimeOffset CreatedAt,
    DateTimeOffset JoinedAt);

public sealed record LibraryListResponse(
    IReadOnlyList<LibraryListItemResponse> Items,
    string? NextCursor);
