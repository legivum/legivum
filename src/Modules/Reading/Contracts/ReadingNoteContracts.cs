namespace Legivum.Modules.Reading.Contracts;

// The quote and the reader's own words are apart; at least one is there.
public sealed record ReadingNoteResponse(
    Guid Id,
    Guid WorkId,
    string? Quote,
    string? Text,
    int? Page,
    long Revision,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record BookNotesResponse(
    IReadOnlyList<ReadingNoteResponse> Items);

public sealed record ReadingNoteListItemResponse(
    ReadingNoteResponse Note,
    string Title,
    // Absent when none of the reader's libraries holds the book any more.
    ReadingBookResponse? Book);

public sealed record ReadingNoteListResponse(
    IReadOnlyList<ReadingNoteListItemResponse> Items,
    string? NextCursor);

// The client creates the note's ID, so repeating a request changes nothing.
// Without an expected revision the note is new.
public sealed record SetReadingNoteRequest(
    Guid WorkId,
    string? Quote = null,
    string? Text = null,
    int? Page = null,
    long? ExpectedRevision = null,
    // When a new note was written elsewhere, for one copied from a phone. A time
    // in the future counts as now.
    DateTimeOffset? WrittenAt = null);

// Reads one account's reading notes for another module.
public interface IAccountReadingNoteReader
{
    // Newest first, of one book when its entry is given. The caller has already
    // proved that the account may see that entry. Null when the query, the limit
    // or the cursor is not valid.
    Task<ReadingNoteListResponse?> ListAsync(
        Guid accountId,
        Guid? catalogEntryId,
        string? query,
        int limit,
        string? cursor,
        CancellationToken cancellationToken);
}
