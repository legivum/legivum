namespace Legivum.Modules.Libraries.Contracts;

public sealed record CreateLibraryRequest(
    string Name,
    string? Description = null);

public sealed record LibraryResponse(
    Guid Id,
    string Name,
    string? Description,
    string Role,
    DateTimeOffset CreatedAt);

public sealed record LibraryListItemResponse(
    Guid Id,
    string Name,
    string? Description,
    string Role,
    DateTimeOffset CreatedAt,
    DateTimeOffset JoinedAt);

public sealed record LibraryListResponse(
    IReadOnlyList<LibraryListItemResponse> Items,
    string? NextCursor);
