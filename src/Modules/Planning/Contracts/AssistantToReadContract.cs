using Legivum.Modules.IdentityAccess.Contracts;

namespace Legivum.Modules.Planning.Contracts;

public enum AssistantToReadOutcome
{
    Done,
    // The same book stands on the list; nothing was changed and Entry names it.
    AlreadyListed,
    NotFound,
    TitleInvalid,
    AuthorInvalid,
    NoteInvalid,
    // The entry to stand behind is not another entry of the list.
    NeighbourNotFound,
    Invalid,
    // The list or the entry changed since the assistant read it.
    Outdated,
    // The entry is a book Legivum knows, so its title and author belong to the
    // library. Its note can be changed.
    KnownBook,
    ListFull,
}

public static class AssistantToReadLimits
{
    public const int Title = 500;
    public const int Author = 300;
    public const int Note = 500;
}

public sealed record AssistantToReadAnswer(
    AssistantToReadOutcome Outcome,
    // False when the list already was as asked for.
    bool Changed = false,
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

    // What is wrong with a value, before anything is asked of the list; null
    // when nothing is. A missing value is not looked at.
    AssistantToReadOutcome? FindFault(string? title, string? author, string? note);

    Task<AssistantToReadAnswer> AddAsync(
        AssistantActor actor,
        AddToReadEntryRequest book,
        CancellationToken cancellationToken);

    // Null keeps a value; empty text clears the author or the note. Title and
    // author can be changed on a typed entry only, the note on every entry.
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
