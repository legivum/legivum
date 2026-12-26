using Legivum.Modules.IdentityAccess.Contracts;

namespace Legivum.Modules.Planning.Contracts;

public enum AssistantToReadOutcome
{
    Done,
    // The same book stands on the list; nothing was changed and Entry names it.
    AlreadyListed,
    NotFound,
    Invalid,
    // The list or the entry changed since the assistant read it.
    Outdated,
    // The entry is a book Legivum knows, so its title belongs to the library.
    KnownBook,
    ListFull,
}

public sealed record AssistantToReadAnswer(
    AssistantToReadOutcome Outcome,
    long ListRevision = 0,
    ToReadEntryResponse? Entry = null);

// What an assistant may do with the account's list of books to read: one entry
// at a time, by the same rules as the reader. There is no way to clear or
// replace the list, and an entry taken off can be put back.
public interface IAssistantToReadList
{
    Task<ToReadListResponse> ReadAsync(
        Guid accountId,
        CancellationToken cancellationToken);

    Task<AssistantToReadAnswer> AddAsync(
        AssistantActor actor,
        AddToReadEntryRequest book,
        CancellationToken cancellationToken);

    // Null keeps a value; empty text clears the author or the note.
    Task<AssistantToReadAnswer> CorrectAsync(
        AssistantActor actor,
        Guid entryId,
        long expectedRevision,
        string? title,
        string? author,
        string? note,
        CancellationToken cancellationToken);

    Task<AssistantToReadAnswer> MoveAsync(
        AssistantActor actor,
        Guid entryId,
        MoveToReadEntryRequest move,
        CancellationToken cancellationToken);

    Task<AssistantToReadAnswer> RemoveAsync(
        AssistantActor actor,
        Guid entryId,
        long expectedRevision,
        CancellationToken cancellationToken);

    Task<AssistantToReadAnswer> PutBackAsync(
        AssistantActor actor,
        Guid entryId,
        CancellationToken cancellationToken);
}
