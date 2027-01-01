using Legivum.Modules.IdentityAccess.Contracts;

namespace Legivum.Modules.Libraries.Contracts;

// Null keeps a value. What is to become empty is named in Clear.
public sealed record BookCorrection(
    string? Title = null,
    string? Subtitle = null,
    string? OriginalTitle = null,
    IReadOnlyList<string>? Authors = null,
    IReadOnlyList<string>? Translators = null,
    string? Publisher = null,
    int? PublicationYear = null,
    int? PageCount = null,
    string? Isbn = null,
    string? Language = null,
    string? SeriesTitle = null,
    string? SeriesNumber = null,
    IReadOnlyList<BookDetail>? Clear = null);

// The details that may be empty.
public enum BookDetail
{
    Subtitle,
    OriginalTitle,
    Authors,
    Translators,
    Publisher,
    PublicationYear,
    PageCount,
    Isbn,
    Language,
    Series,
}

public enum AssistantBookOutcome
{
    Done,
    Unchanged,
    NotFound,
    Forbidden,
    Invalid,
    PlaceNotFound,
    // An archived copy has to come back first.
    Archived,
    Outdated,
}

public sealed record AssistantBookAnswer(
    AssistantBookOutcome Outcome,
    CopyDetailResponse? Before = null,
    CopyDetailResponse? After = null);

// What an assistant may do with a book of a library: correct its details, say
// where the copy stands, and archive it. Whoever may edit the books of the
// library at the time of the call may do it, and nobody else.
public interface IAssistantBookEditor
{
    // The details belong to the library: every member sees the change.
    Task<AssistantBookAnswer> CorrectAsync(
        AssistantActor actor,
        Guid copyId,
        BookCorrection correction,
        CancellationToken cancellationToken);

    // Nowhere without a place.
    Task<AssistantBookAnswer> MoveAsync(
        AssistantActor actor,
        Guid copyId,
        Guid? locationId,
        CancellationToken cancellationToken);

    Task<AssistantBookAnswer> SetArchivedAsync(
        AssistantActor actor,
        Guid copyId,
        bool archived,
        CancellationToken cancellationToken);

    // Empty for a library the account is no member of.
    Task<IReadOnlyList<LocationResponse>> ListPlacesAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken);
}
