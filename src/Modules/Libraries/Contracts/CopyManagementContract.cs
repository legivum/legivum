namespace Legivum.Modules.Libraries.Contracts;

public sealed record CreateLocationRequest(
    string Name,
    Guid? ParentLocationId = null,
    string? Type = null,
    string? Description = null,
    int SortOrder = 0);

public sealed record LocationResponse(
    Guid Id,
    Guid LibraryId,
    Guid? ParentLocationId,
    string Name,
    string? Type,
    string? Description,
    int Depth,
    int SortOrder);

public sealed record LocationListResponse(
    IReadOnlyList<LocationResponse> Items,
    bool IsTruncated);

public sealed record CopyLocationResponse(
    Guid Id,
    string Name,
    string? Type,
    int Depth);

public sealed record CopyDetailResponse(
    Guid Id,
    Guid LibraryId,
    Guid CatalogEntryId,
    string Title,
    string? Subtitle,
    string? Isbn,
    string Format,
    string Medium,
    string State,
    CopyLocationResponse? Location,
    string? Binding,
    string? Condition,
    DateOnly? AcquiredOn,
    string? AcquisitionSource,
    string? Note,
    bool HideFromPublic,
    bool CanEdit,
    long Revision,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Translators,
    string? CoverDesign = null,
    // The edition's details (publisher, year, pages, original title), so the
    // book page needs no second request; null when the catalog has none.
    BookMetadataResponse? Edition = null);

public sealed record UpdateCopyRequest(
    long ExpectedRevision,
    Guid? LocationId = null,
    string? Condition = null,
    DateOnly? AcquiredOn = null,
    string? AcquisitionSource = null,
    string? Note = null,
    bool? HideFromPublic = null,
    // Missing keeps the binding, so an older app cannot lose it; empty clears it.
    string? Binding = null);

public sealed record CopyLifecycleRequest(long ExpectedRevision);
