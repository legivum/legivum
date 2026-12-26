using System.Security.Cryptography;
using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Planning.Features.ToRead;

internal sealed class ToReadService(
    LegivumDbContext database,
    ToReadStore store,
    ToReadProjector projector,
    ICatalogReadingTargetReader catalogTargets,
    ILibraryReadingAccessReader libraryAccess,
    IAssistantAuditRecorder assistantAudit,
    TimeProvider timeProvider)
{
    private const int MaximumRecentlyFinished = 10;

    // How long an entry taken off can be put back; later it is deleted.
    private static readonly TimeSpan UndoWindow = TimeSpan.FromDays(30);

    internal async Task<ToReadListResponse> ReadAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        BookList? list = await database.Set<BookList>()
            .AsNoTracking()
            .Include(candidate => candidate.Entries.Where(entry => entry.TakenOffAt == null))
            .SingleOrDefaultAsync(
                candidate => candidate.AccountId == accountId && candidate.Kind == BookListKind.ToRead,
                cancellationToken);
        if (list is null)
        {
            return new ToReadListResponse(0, []);
        }
        IReadOnlyList<BookListEntry> entries = list.InOrder();
        return new ToReadListResponse(
            list.Revision,
            await projector.ProjectAsync(
                accountId,
                entries,
                ListedWorks(entries),
                cancellationToken));
    }

    internal async Task<ToReadWorksResponse> ReadWorksAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        IQueryable<BookListEntry> entries = database.Set<BookList>()
            .AsNoTracking()
            .Where(list => list.AccountId == accountId && list.Kind == BookListKind.ToRead)
            .SelectMany(list => list.Entries);
        List<ToReadWorkResponse> works = await entries
            .Where(entry => entry.TakenOffAt == null && entry.WorkId != null)
            .OrderBy(entry => entry.Position)
            .Take(BookList.MaximumEntries)
            .Select(entry => new ToReadWorkResponse(entry.WorkId!.Value, entry.Id, entry.Revision))
            .ToListAsync(cancellationToken);
        DateTimeOffset since = timeProvider.GetUtcNow() - UndoWindow;
        List<ToReadFinishedResponse> finished = await entries
            .Where(entry => entry.TakenOffAt >= since && entry.FinishedAttemptId != null)
            .OrderByDescending(entry => entry.TakenOffAt)
            .Take(MaximumRecentlyFinished)
            .Select(entry => new ToReadFinishedResponse(
                entry.Id,
                entry.FinishedAttemptId!.Value,
                entry.Title))
            .ToListAsync(cancellationToken);
        return new ToReadWorksResponse(works, finished);
    }

    internal async Task<ToReadResult> AddAsync(
        Guid accountId,
        Guid requestId,
        AddToReadEntryRequest request,
        CancellationToken cancellationToken,
        AssistantActor? assistant = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        BookListBook book;
        string? note;
        try
        {
            note = PlanningText.Note(request.Note);
            if (request.TargetKind is null && request.TargetId is null)
            {
                book = BookListBook.Wanted(request.Title, request.Author);
            }
            else if (request.Title is not null || request.Author is not null)
            {
                return ToReadStatus.Invalid;
            }
            else
            {
                (ToReadStatus? failure, BookListBook? known) = await FindBookAsync(
                    accountId,
                    request.TargetKind,
                    request.TargetId,
                    cancellationToken);
                if (known is null)
                {
                    return failure!.Value;
                }
                book = known;
            }
        }
        catch (ArgumentException)
        {
            return ToReadStatus.Invalid;
        }

        byte[] fingerprint = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new AddToReadEntryRequest(
                request.TargetId is null ? null : request.TargetKind?.ToUpperInvariant(),
                request.TargetId,
                book.WorkId is null ? book.Title : null,
                book.WorkId is null ? book.Author : null,
                note)));
        return await ChangeAsync(
            accountId,
            entryId: null,
            async (existing, now) =>
            {
                BookList list = existing ?? BookList.CreateToRead(accountId, now);
                if (existing is null)
                {
                    database.Add(list);
                }
                else
                {
                    BookListEntry? replayed = await database.Set<BookListEntry>()
                        .SingleOrDefaultAsync(
                            entry => entry.ListId == list.Id && entry.CreationRequestId == requestId,
                            cancellationToken);
                    if (replayed is not null)
                    {
                        return CryptographicOperations.FixedTimeEquals(
                            replayed.CreationFingerprint,
                            fingerprint)
                            ? new(ToReadStatus.Ok, list, replayed)
                            : new(ToReadStatus.IdempotencyConflict);
                    }
                    if (book.WorkId is Guid workId && list.FindWork(workId) is BookListEntry listed)
                    {
                        return new(ToReadStatus.Ok, list, listed);
                    }
                    // A reader sees the list and may want the same title twice.
                    // An assistant is told about the first one instead.
                    if (assistant is not null && FindSame(list, book) is BookListEntry same)
                    {
                        return new(ToReadStatus.Ok, list, same);
                    }
                }
                return new(
                    ToReadStatus.Created,
                    list,
                    list.Add(book, note, new BookListRequest(requestId, fingerprint), now));
            },
            Audit.For(assistant, AssistantListChange.Added),
            cancellationToken);
    }

    internal Task<ToReadResult> ChangeNoteAsync(
        Guid accountId,
        Guid entryId,
        ChangeToReadNoteRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ChangeEntryAsync(
            accountId,
            entryId,
            (list, entry, now) =>
            {
                if (!entry.IsListed)
                {
                    return ToReadStatus.NotFound;
                }
                // A repeated request finds its own note and has nothing to do.
                if (entry.Revision != request.ExpectedRevision &&
                    PlanningText.Note(request.Note) != entry.Note)
                {
                    return ToReadStatus.RevisionConflict;
                }
                entry.ChangeNote(request.Note, now);
                return ToReadStatus.Ok;
            },
            cancellationToken);
    }

    internal Task<ToReadResult> MoveAsync(
        Guid accountId,
        Guid entryId,
        MoveToReadEntryRequest request,
        CancellationToken cancellationToken,
        AssistantActor? assistant = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ChangeEntryAsync(
            accountId,
            entryId,
            (list, entry, now) =>
            {
                if (!entry.IsListed)
                {
                    return ToReadStatus.NotFound;
                }
                if (list.Revision != request.ExpectedListRevision)
                {
                    return IsRightAfter(list, entry, request.AfterEntryId)
                        ? ToReadStatus.Ok
                        : ToReadStatus.RevisionConflict;
                }
                list.Move(entry, request.AfterEntryId, now);
                return ToReadStatus.Ok;
            },
            cancellationToken,
            Audit.For(assistant, AssistantListChange.Moved));
    }

    internal Task<ToReadResult> RemoveAsync(
        Guid accountId,
        Guid entryId,
        RemoveToReadEntryRequest request,
        CancellationToken cancellationToken,
        AssistantActor? assistant = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ChangeEntryAsync(
            accountId,
            entryId,
            (list, entry, now) =>
            {
                if (!entry.IsListed)
                {
                    return ToReadStatus.Ok;
                }
                if (entry.Revision != request.ExpectedRevision)
                {
                    return ToReadStatus.RevisionConflict;
                }
                list.TakeOff(entry, TakenOffReason.Removed, null, now);
                return ToReadStatus.Ok;
            },
            cancellationToken,
            Audit.For(assistant, AssistantListChange.Removed));
    }

    internal Task<ToReadResult> PutBackAsync(
        Guid accountId,
        Guid entryId,
        CancellationToken cancellationToken,
        AssistantActor? assistant = null) =>
        ChangeEntryAsync(
            accountId,
            entryId,
            (list, entry, now) =>
            {
                if (entry.TakenOffAt < now - UndoWindow)
                {
                    return ToReadStatus.NotFound;
                }
                if (!entry.IsListed)
                {
                    list.PutBack(entry, now);
                }
                return ToReadStatus.Ok;
            },
            cancellationToken,
            Audit.For(assistant, AssistantListChange.PutBack));

    // Mends the title and author of a book that was typed by name, or the note
    // of any book on the list.
    internal Task<ToReadResult> CorrectAsync(
        AssistantActor assistant,
        Guid entryId,
        long expectedRevision,
        string? title,
        string? author,
        string? note,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        return ChangeEntryAsync(
            assistant.AccountId,
            entryId,
            (list, entry, now) =>
            {
                if (!entry.IsListed)
                {
                    return ToReadStatus.NotFound;
                }
                if (entry.WorkId is not null && (title is not null || author is not null))
                {
                    return ToReadStatus.StateConflict;
                }
                if (entry.Revision != expectedRevision)
                {
                    return ToReadStatus.RevisionConflict;
                }
                if (title is null && author is null)
                {
                    entry.ChangeNote(note ?? entry.Note, now);
                    return ToReadStatus.Ok;
                }
                BookListBook book = BookListBook.Wanted(title ?? entry.Title, author ?? entry.Author);
                if (FindSame(list, book, entry) is not null)
                {
                    return ToReadStatus.AlreadyListed;
                }
                entry.Correct(book, note ?? entry.Note, now);
                return ToReadStatus.Ok;
            },
            cancellationToken,
            Audit.For(assistant, AssistantListChange.Corrected));
    }

    internal async Task<ToReadResult> ConnectAsync(
        Guid accountId,
        Guid entryId,
        ConnectToReadEntryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        (ToReadStatus? failure, BookListBook? book) = await FindBookAsync(
            accountId,
            request.TargetKind,
            request.TargetId,
            cancellationToken);
        if (book is null)
        {
            return failure!.Value;
        }
        return await ChangeEntryAsync(
            accountId,
            entryId,
            (list, entry, now) =>
            {
                if (!entry.IsListed)
                {
                    return ToReadStatus.NotFound;
                }
                if (entry.WorkId is not null)
                {
                    return entry.WorkId == book.WorkId
                        ? ToReadStatus.Ok
                        : ToReadStatus.StateConflict;
                }
                if (entry.Revision != request.ExpectedRevision)
                {
                    return ToReadStatus.RevisionConflict;
                }
                list.Connect(entry, book, now);
                return ToReadStatus.Ok;
            },
            cancellationToken);
    }

    internal Task<ToReadResult> DeclineMatchAsync(
        Guid accountId,
        Guid entryId,
        DeclineToReadMatchRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ChangeEntryAsync(
            accountId,
            entryId,
            (list, entry, now) =>
            {
                if (!entry.IsListed)
                {
                    return ToReadStatus.NotFound;
                }
                entry.Decline(request.WorkId, now);
                return ToReadStatus.Ok;
            },
            cancellationToken);
    }

    // The same rule as starting a reading: a library's book for its members, a
    // shared edition for everyone.
    private async Task<(ToReadStatus? Failure, BookListBook? Book)> FindBookAsync(
        Guid accountId,
        string? targetKind,
        Guid? targetId,
        CancellationToken cancellationToken)
    {
        if (targetId is not Guid id || id == Guid.Empty ||
            !Enum.TryParse(targetKind, ignoreCase: true, out CatalogReadingTargetKind kind) ||
            !Enum.IsDefined(kind))
        {
            return (ToReadStatus.Invalid, null);
        }
        CatalogReadingTarget? target = await catalogTargets.ReadAsync(
            new CatalogReadingTargetQuery(kind, id),
            cancellationToken);
        if (target is null ||
            target.LibraryId is Guid libraryId &&
            !await libraryAccess.CanAccessAsync(
                new LibraryReadingAccessQuery(accountId, libraryId, id, null),
                cancellationToken))
        {
            return (ToReadStatus.NotFound, null);
        }
        return (null, BookListBook.Known(target.WorkId, target.Title, target.Authors));
    }

    private Task<ToReadResult> ChangeEntryAsync(
        Guid accountId,
        Guid entryId,
        Func<BookList, BookListEntry, DateTimeOffset, ToReadStatus> change,
        CancellationToken cancellationToken,
        Audit? audit = null) =>
        ChangeAsync(
            accountId,
            entryId,
            (list, now) =>
            {
                BookListEntry? entry = list?.Entries.FirstOrDefault(candidate => candidate.Id == entryId);
                return Task.FromResult<Change>(list is null || entry is null
                    ? new(ToReadStatus.NotFound)
                    : new(change(list, entry, now), list, entry));
            },
            audit,
            cancellationToken);

    private async Task<ToReadResult> ChangeAsync(
        Guid accountId,
        Guid? entryId,
        Func<BookList?, DateTimeOffset, Task<Change>> change,
        Audit? audit,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await store.LockAsync(accountId, cancellationToken);
        BookList? list = await store.LoadAsync(accountId, entryId, cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        Change changed;
        try
        {
            changed = await change(list, now);
        }
        catch (AlreadyListedException)
        {
            return ToReadStatus.AlreadyListed;
        }
        catch (ListFullException)
        {
            return ToReadStatus.ListFull;
        }
        catch (ArgumentException)
        {
            return ToReadStatus.Invalid;
        }
        if (changed is not
            {
                Status: ToReadStatus.Ok or ToReadStatus.Created,
                List: BookList owner,
                Entry: BookListEntry entry,
            })
        {
            return changed.Status;
        }

        // In the same transaction as the change, and only when there is one.
        bool hasChanged = database.ChangeTracker.HasChanges();
        if (audit is not null && hasChanged)
        {
            assistantAudit.RecordReadingListChange(audit.Assistant, audit.Change);
        }
        await database.SaveChangesAsync(cancellationToken);
        DateTimeOffset expired = now - UndoWindow;
        await database.Set<BookListEntry>()
            .Where(candidate => candidate.ListId == owner.Id && candidate.TakenOffAt < expired)
            .ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        IReadOnlyList<ToReadEntryResponse> responses = await projector.ProjectAsync(
            accountId,
            [entry],
            ListedWorks(owner.InOrder()),
            cancellationToken);
        return new ToReadResult(
            changed.Status,
            new ToReadChangeResponse(owner.Revision, responses[0]),
            hasChanged);
    }

    // The same title, as the search compares it, unless two named authors differ.
    private static BookListEntry? FindSame(
        BookList list,
        BookListBook book,
        BookListEntry? except = null)
    {
        string title = Key(book.Title);
        string author = Key(book.Author);
        return list.InOrder().FirstOrDefault(entry =>
        {
            string listedAuthor = Key(entry.Author);
            return entry != except &&
                Key(entry.Title) == title &&
                (author.Length == 0 ||
                 listedAuthor.Length == 0 ||
                 author.Contains(listedAuthor, StringComparison.Ordinal) ||
                 listedAuthor.Contains(author, StringComparison.Ordinal));
        });

        static string Key(string? text) => string.Join(
            ' ',
            SearchKey.Fold(text ?? string.Empty)
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool IsRightAfter(BookList list, BookListEntry entry, Guid? afterEntryId)
    {
        IReadOnlyList<BookListEntry> order = list.InOrder();
        int index = order.ToList().IndexOf(entry);
        return (index == 0 ? null : order[index - 1].Id) == afterEntryId;
    }

    private static Guid[] ListedWorks(IReadOnlyCollection<BookListEntry> entries) =>
        [.. entries.Where(entry => entry.WorkId is not null).Select(entry => entry.WorkId!.Value)];

    private sealed record Audit(AssistantActor Assistant, AssistantListChange Change)
    {
        internal static Audit? For(AssistantActor? assistant, AssistantListChange change) =>
            assistant is null ? null : new(assistant, change);
    }

    private sealed record Change(
        ToReadStatus Status,
        BookList? List = null,
        BookListEntry? Entry = null);
}

internal sealed record ToReadResult(
    ToReadStatus Status,
    ToReadChangeResponse? Change = null,
    // Whether anything was stored; a repeated request can succeed without.
    bool HasChanged = false)
{
    public static implicit operator ToReadResult(ToReadStatus status) => new(status);
}

internal enum ToReadStatus
{
    Ok,
    Created,
    Invalid,
    NotFound,
    RevisionConflict,
    StateConflict,
    AlreadyListed,
    ListFull,
    IdempotencyConflict,
}
