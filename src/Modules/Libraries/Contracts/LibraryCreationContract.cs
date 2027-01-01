namespace Legivum.Modules.Libraries.Contracts;

public sealed record CreateLibraryRequest(
    string Name,
    string? Description = null,
    bool IsVisibleOnProfile = false,
    // Names the copying of a phone's books that makes this library. Only such a
    // library can be taken back.
    Guid? PhoneCopyId = null);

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
    DateTimeOffset JoinedAt,
    // Active copies; absent from the sync feed, where it would change with
    // every book added.
    int? ActiveBookCount = null);

public sealed record LibraryListResponse(
    IReadOnlyList<LibraryListItemResponse> Items,
    string? NextCursor);
