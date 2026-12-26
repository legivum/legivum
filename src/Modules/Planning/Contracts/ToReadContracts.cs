namespace Legivum.Modules.Planning.Contracts;

// Either a book Legivum knows (TargetKind and TargetId, as when a reading is
// started) or the title, and optionally the author, of one the reader does not
// have yet.
public sealed record AddToReadEntryRequest(
    string? TargetKind = null,
    Guid? TargetId = null,
    string? Title = null,
    string? Author = null,
    string? Note = null);

public sealed record ChangeToReadNoteRequest(
    long ExpectedRevision,
    string? Note);

// The revision of the whole list: an order is chosen by looking at all of it.
public sealed record MoveToReadEntryRequest(
    long ExpectedListRevision,
    // The entry to stand behind; null puts it first.
    Guid? AfterEntryId);

public sealed record RemoveToReadEntryRequest(long ExpectedRevision);

public sealed record ConnectToReadEntryRequest(
    long ExpectedRevision,
    string TargetKind,
    Guid TargetId);

public sealed record DeclineToReadMatchRequest(Guid WorkId);

// The copy this account can open; null when none of its libraries holds the
// work.
public sealed record ToReadBookResponse(
    Guid LibraryId,
    Guid CopyId,
    Guid CatalogEntryId,
    string? CoverDesign,
    bool HasCover,
    long CoverRevision);

// The reading in progress or paused.
public sealed record ToReadReadingResponse(Guid ReadingId, string Status);

// A book with the same title that has since come into one of the account's
// libraries. Whether it is the same book is for the reader to say.
public sealed record ToReadMatchResponse(
    Guid WorkId,
    Guid LibraryId,
    string LibraryName,
    Guid CopyId,
    Guid CatalogEntryId,
    string Title,
    IReadOnlyList<string> Authors);

public sealed record ToReadEntryResponse(
    Guid Id,
    Guid? WorkId,
    string Title,
    string? Author,
    string? Note,
    DateTimeOffset AddedAt,
    long Revision,
    ToReadReadingResponse? Reading,
    ToReadBookResponse? Book,
    ToReadMatchResponse? Match);

// The whole list in the reader's order. The revision is 0 before the first
// book is added.
public sealed record ToReadListResponse(
    long Revision,
    IReadOnlyList<ToReadEntryResponse> Items);

public sealed record ToReadChangeResponse(
    long ListRevision,
    ToReadEntryResponse Entry);

public sealed record ToReadWorkResponse(
    Guid WorkId,
    Guid EntryId,
    long EntryRevision);

// An entry that finishing a reading took off the list, while it can be put back.
public sealed record ToReadFinishedResponse(
    Guid EntryId,
    Guid AttemptId,
    string Title);

public sealed record ToReadWorksResponse(
    IReadOnlyList<ToReadWorkResponse> Works,
    IReadOnlyList<ToReadFinishedResponse> RecentlyFinished);
