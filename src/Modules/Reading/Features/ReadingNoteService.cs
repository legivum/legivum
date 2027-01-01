using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Reading.Features;

internal sealed class ReadingNoteService(
    LegivumDbContext database,
    ILibraryReadingBookLocator bookLocator,
    ILibraryBookLookReader bookLooks,
    ReadingTitles titles,
    TimeProvider timeProvider)
{
    internal const int MaximumNotesPerWork = 1_000;
    private const int MaximumPageSize = 50;
    private const int MaximumQueryLength = 100;

    /// <summary>Notes on one book, in the book's order; those without a page come last.</summary>
    internal async Task<BookNotesResponse> ListForWorkAsync(
        Guid accountId,
        Guid workId,
        CancellationToken cancellationToken)
    {
        List<ReadingNote> notes = await database.Set<ReadingNote>()
            .AsNoTracking()
            .Where(note => note.AccountId == accountId && note.WorkId == workId)
            .OrderBy(note => note.Page == null)
            .ThenBy(note => note.Page)
            .ThenBy(note => note.CreatedAt)
            .ThenBy(note => note.Id)
            .Take(MaximumNotesPerWork)
            .ToListAsync(cancellationToken);
        return new BookNotesResponse([.. notes.Select(ToResponse)]);
    }

    /// <summary>All notes, or those on one work, newest first. Every word of the query has to be in the note.</summary>
    internal async Task<ReadingNoteResult> ListAsync(
        Guid accountId,
        int limit,
        string? cursorValue,
        string? query,
        Guid? workId,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > MaximumPageSize ||
            query?.Length > MaximumQueryLength ||
            query?.Contains('\0', StringComparison.Ordinal) == true ||
            !ReadingCursorCodec.TryDecode(cursorValue, out ReadingCursor cursor))
        {
            return ReadingNoteResult.Invalid;
        }

        IQueryable<ReadingNote> notes = database.Set<ReadingNote>()
            .AsNoTracking()
            .Where(note => note.AccountId == accountId && (workId == null || note.WorkId == workId));
        foreach (string word in SearchKey.Fold(query ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal))
        {
            notes = notes.Where(note => note.SearchText.Contains(word));
        }
        if (cursorValue is not null)
        {
            notes = notes.Where(note =>
                note.CreatedAt < cursor.At ||
                note.CreatedAt == cursor.At &&
                note.Id.CompareTo(cursor.Id) < 0);
        }
        List<ReadingNote> rows = await notes
            .OrderByDescending(note => note.CreatedAt)
            .ThenByDescending(note => note.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(limit);
        }

        IReadOnlyDictionary<Guid, ReadingBookLocation> books = await LocateAsync(
            accountId,
            rows.Select(note => note.WorkId),
            cancellationToken);
        IReadOnlyDictionary<Guid, CatalogBookProjection> named =
            await titles.ReadBooksAsync(books.Values, cancellationToken);
        IReadOnlyDictionary<LibraryBookKey, LibraryBookLook> looks = books.Count == 0
            ? new Dictionary<LibraryBookKey, LibraryBookLook>()
            : await bookLooks.ReadAsync(
                [.. books.Values.Select(KeyOf).Distinct()],
                cancellationToken);
        return ReadingNoteResult.Listed(new ReadingNoteListResponse(
            [.. rows.Select(note =>
            {
                ReadingBookLocation? book = books.GetValueOrDefault(note.WorkId);
                return new ReadingNoteListItemResponse(
                    ToResponse(note),
                    book is null
                        ? note.TitleSnapshot
                        : named.GetValueOrDefault(book.CatalogEntryId)?.PrintedTitle ?? note.TitleSnapshot,
                    book is null
                        ? null
                        : new ReadingBookResponse(
                            book.LibraryId,
                            book.CopyId,
                            book.CatalogEntryId,
                            looks.GetValueOrDefault(KeyOf(book))?.CoverDesign));
            })],
            hasMore
                ? ReadingCursorCodec.Encode(new ReadingCursor(rows[^1].CreatedAt, rows[^1].Id))
                : null));
    }

    internal async Task<ReadingNoteResult> SetAsync(
        Guid accountId,
        Guid noteId,
        SetReadingNoteRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (noteId == Guid.Empty ||
            request.WorkId == Guid.Empty ||
            request.ExpectedRevision < 1 ||
            !ReadingNoteContent.TryCreate(
                request.Quote, request.Text, request.Page, out ReadingNoteContent? content))
        {
            return ReadingNoteResult.Invalid;
        }

        ReadingNote? note = await FindOwnedAsync(accountId, noteId, cancellationToken);
        if (note is not null && note.WorkId != request.WorkId)
        {
            return ReadingNoteResult.Invalid;
        }
        // What the reader wrote is already there, so a repeated request
        // succeeds whatever revision it still carries.
        if (note?.Says(content!) == true)
        {
            return ReadingNoteResult.Saved(ToResponse(note));
        }
        if (note is null && request.ExpectedRevision is not null)
        {
            return ReadingNoteResult.NotFound;
        }
        if (note?.Revision != request.ExpectedRevision)
        {
            return ReadingNoteResult.RevisionConflict;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (note is null)
        {
            string? title = await FindTitleAsync(accountId, request.WorkId, cancellationToken);
            if (title is null)
            {
                return ReadingNoteResult.NotFound;
            }
            if (await database.Set<ReadingNote>().CountAsync(
                existing => existing.AccountId == accountId && existing.WorkId == request.WorkId,
                cancellationToken) >= MaximumNotesPerWork)
            {
                return ReadingNoteResult.LimitReached;
            }
            note = ReadingNote.Create(noteId, accountId, request.WorkId, title, content!,
                OriginalTime.Of(request.WrittenAt, now));
            database.Add(note);
        }
        else
        {
            note.Change(content!, now);
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsConcurrentChange(exception))
        {
            database.ChangeTracker.Clear();
            ReadingNote? winner = await FindOwnedAsync(accountId, noteId, cancellationToken);
            return winner?.WorkId == request.WorkId && winner.Says(content!)
                ? ReadingNoteResult.Saved(ToResponse(winner))
                : ReadingNoteResult.RevisionConflict;
        }
        return ReadingNoteResult.Saved(ToResponse(note));
    }

    // Removing says the same whether the note is already gone or belongs to
    // somebody else, so it reveals nothing about other accounts.
    internal async Task<ReadingNoteResult> RemoveAsync(
        Guid accountId,
        Guid noteId,
        long expectedRevision,
        CancellationToken cancellationToken)
    {
        if (noteId == Guid.Empty || expectedRevision < 1)
        {
            return ReadingNoteResult.Invalid;
        }
        ReadingNote? note = await FindOwnedAsync(accountId, noteId, cancellationToken);
        if (note is null)
        {
            return ReadingNoteResult.Removed;
        }
        if (note.Revision != expectedRevision)
        {
            return ReadingNoteResult.RevisionConflict;
        }

        database.Remove(note);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            database.ChangeTracker.Clear();
            return await FindOwnedAsync(accountId, noteId, cancellationToken) is null
                ? ReadingNoteResult.Removed
                : ReadingNoteResult.RevisionConflict;
        }
        return ReadingNoteResult.Removed;
    }

    // Null unless one of the reader's libraries holds the work or the reader's
    // own history knows it.
    private async Task<string?> FindTitleAsync(
        Guid accountId,
        Guid workId,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<Guid, ReadingBookLocation> books =
            await LocateAsync(accountId, [workId], cancellationToken);
        if (books.TryGetValue(workId, out ReadingBookLocation? book) &&
            (await titles.ReadBooksAsync([book], cancellationToken))
                .TryGetValue(book.CatalogEntryId, out CatalogBookProjection? named))
        {
            return named.PrintedTitle;
        }
        return await database.Set<ReadingRecord>()
            .AsNoTracking()
            .Where(reading => reading.AccountId == accountId && reading.WorkId == workId)
            .Select(reading => reading.TitleSnapshot)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<IReadOnlyDictionary<Guid, ReadingBookLocation>> LocateAsync(
        Guid accountId,
        IEnumerable<Guid> workIds,
        CancellationToken cancellationToken)
    {
        ReadingBookCandidate[] candidates =
            [.. workIds.Distinct().Select(workId => new ReadingBookCandidate(workId, null))];
        return candidates.Length == 0
            ? new Dictionary<Guid, ReadingBookLocation>()
            : await bookLocator.LocateAsync(accountId, candidates, cancellationToken);
    }

    private Task<ReadingNote?> FindOwnedAsync(
        Guid accountId,
        Guid noteId,
        CancellationToken cancellationToken) =>
        database.Set<ReadingNote>().SingleOrDefaultAsync(
            note => note.AccountId == accountId && note.Id == noteId,
            cancellationToken);

    private static LibraryBookKey KeyOf(ReadingBookLocation book) =>
        new(book.LibraryId, book.CatalogEntryId);

    private static ReadingNoteResponse ToResponse(ReadingNote note) => new(
        note.Id,
        note.WorkId,
        note.Quote,
        note.Text,
        note.Page,
        note.Revision,
        note.CreatedAt,
        note.UpdatedAt);

    private static bool IsConcurrentChange(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException ||
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        };
}

internal sealed record ReadingNoteResult(
    ReadingNoteResultStatus Status,
    ReadingNoteResponse? Note = null,
    ReadingNoteListResponse? List = null)
{
    internal static ReadingNoteResult Invalid { get; } = new(ReadingNoteResultStatus.Invalid);
    internal static ReadingNoteResult NotFound { get; } = new(ReadingNoteResultStatus.NotFound);
    internal static ReadingNoteResult RevisionConflict { get; } = new(ReadingNoteResultStatus.RevisionConflict);
    internal static ReadingNoteResult LimitReached { get; } = new(ReadingNoteResultStatus.LimitReached);
    internal static ReadingNoteResult Removed { get; } = new(ReadingNoteResultStatus.Removed);
    internal static ReadingNoteResult Saved(ReadingNoteResponse note) => new(ReadingNoteResultStatus.Saved, Note: note);
    internal static ReadingNoteResult Listed(ReadingNoteListResponse list) => new(ReadingNoteResultStatus.Listed, List: list);
}

internal enum ReadingNoteResultStatus
{
    Saved,
    Listed,
    Removed,
    Invalid,
    NotFound,
    RevisionConflict,
    LimitReached,
}
