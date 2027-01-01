using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Reading.Features;

internal sealed class ReadingImporter(
    LegivumDbContext database,
    IEnumerable<IReadingCompletionHandler> completionHandlers,
    TimeProvider timeProvider) : IReadingImporter
{
    public bool IsValid(ReadingImport import)
    {
        ArgumentNullException.ThrowIfNull(import);
        DateOnly today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        ImportedReading? reading = import.Reading;
        bool validReading = reading is null ||
            (reading.Status != ImportedReadingStatus.Reading ||
             reading is { FinishedOn: null, FinishedYear: null }) &&
            (reading.FinishedOn is null || reading.FinishedYear is null) &&
            (reading.FinishedOn is null || reading.FinishedOn <= today) &&
            (reading.FinishedYear is not int year ||
             year >= ReadingAttempt.EarliestFinishedYear && year <= today.Year);
        return validReading &&
            (import.Stars is not decimal stars || WorkRating.TryParseStars(stars, out _)) &&
            import.Notes.All(text => ReadingNoteContent.TryCreate(null, text, null, out _));
    }

    public async Task<IReadOnlyList<ReadingImportParts>> FindMissingAsync(
        Guid accountId,
        IReadOnlyList<(Guid WorkId, ReadingImport Import)> books,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);
        if (books.Count == 0)
        {
            return [];
        }
        Guid[] workIds = [.. books.Select(book => book.WorkId).Distinct()];
        HashSet<Guid> read = await database.Set<ReadingRecord>()
            .AsNoTracking()
            .Where(reading => reading.AccountId == accountId && workIds.Contains(reading.WorkId))
            .Select(reading => reading.WorkId)
            .ToHashSetAsync(cancellationToken);
        HashSet<Guid> rated = await database.Set<WorkRating>()
            .AsNoTracking()
            .Where(rating => rating.AccountId == accountId && workIds.Contains(rating.WorkId))
            .Select(rating => rating.WorkId)
            .ToHashSetAsync(cancellationToken);
        HashSet<Guid> written = await FindNotesAsync(
            accountId,
            books.SelectMany(book => NoteIds(accountId, book.Import)),
            cancellationToken);
        return [.. books.Select(book =>
            Parts(
                book.Import,
                read.Contains(book.WorkId),
                rated.Contains(book.WorkId),
                NoteIds(accountId, book.Import).All(written.Contains)))];
    }

    public async Task<StagedReadingImport> StageAsync(
        Guid accountId,
        ReadingImportBook book,
        ReadingImport import,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(import);
        ReadingImportParts parts = book.IsNew
            ? Parts(import, isRead: false, isRated: false, hasNotes: false)
            : (await FindMissingAsync(accountId, [(book.WorkId, import)], cancellationToken))[0];
        DateTimeOffset now = timeProvider.GetUtcNow();
        Guid? readingId = null;
        Guid? ratingId = null;
        IReadOnlyList<Guid> noteIds = [];
        if (parts.HasFlag(ReadingImportParts.Reading))
        {
            readingId = await StageReadingAsync(accountId, book, import.Reading!, now, cancellationToken);
        }
        if (parts.HasFlag(ReadingImportParts.Rating) &&
            WorkRating.TryParseStars(import.Stars!.Value, out short quarterStars))
        {
            var rating = WorkRating.Create(accountId, book.WorkId, quarterStars, now);
            database.Add(rating);
            ratingId = rating.Id;
        }
        if (parts.HasFlag(ReadingImportParts.Notes))
        {
            noteIds = await StageNotesAsync(accountId, book, import, now, cancellationToken);
        }
        return new(readingId, ratingId, noteIds);
    }

    private async Task<Guid> StageReadingAsync(
        Guid accountId,
        ReadingImportBook book,
        ImportedReading imported,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var reading = ReadingRecord.Create(accountId, book.WorkId, book.Title, now);
        database.Add(reading);
        if (imported.Status == ImportedReadingStatus.Reading)
        {
            reading.RecordOpen(book.EditionId, book.CopyId, now);
            return reading.Id;
        }
        bool isFinished = imported.Status == ImportedReadingStatus.Finished;
        ReadingAttempt attempt = reading.RecordEnded(
            isFinished ? ReadingAttemptStatus.Completed : ReadingAttemptStatus.Abandoned,
            book.EditionId,
            book.CopyId,
            startedOn: null,
            imported.FinishedOn,
            imported.FinishedYear,
            now);
        if (book.IsNew || !isFinished)
        {
            // Nothing else can refer to a work this transaction makes, and a
            // book set aside is not finished.
            return reading.Id;
        }
        var completed = new ReadingCompleted(accountId, book.WorkId, attempt.Id, now);
        foreach (IReadingCompletionHandler handler in completionHandlers)
        {
            await handler.StageAsync(completed, cancellationToken);
        }
        return reading.Id;
    }

    private async Task<IReadOnlyList<Guid>> StageNotesAsync(
        Guid accountId,
        ReadingImportBook book,
        ReadingImport import,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        Guid[] ids = [.. NoteIds(accountId, import)];
        HashSet<Guid> written = book.IsNew
            ? []
            : await FindNotesAsync(accountId, ids, cancellationToken);
        var staged = new List<Guid>(ids.Length);
        for (int index = 0; index < ids.Length; index++)
        {
            if (!written.Contains(ids[index]) &&
                ReadingNoteContent.TryCreate(null, import.Notes[index], null, out ReadingNoteContent? content))
            {
                database.Add(ReadingNote.Create(
                    ids[index],
                    accountId,
                    book.WorkId,
                    book.Title,
                    content!,
                    now));
                staged.Add(ids[index]);
            }
        }
        return staged;
    }

    private Task<HashSet<Guid>> FindNotesAsync(
        Guid accountId,
        IEnumerable<Guid> noteIds,
        CancellationToken cancellationToken)
    {
        Guid[] ids = [.. noteIds];
        return database.Set<ReadingNote>()
            .AsNoTracking()
            .Where(note => note.AccountId == accountId && ids.Contains(note.Id))
            .Select(note => note.Id)
            .ToHashSetAsync(cancellationToken);
    }

    private static ReadingImportParts Parts(
        ReadingImport import,
        bool isRead,
        bool isRated,
        bool hasNotes) =>
        (import.Reading is null || isRead ? ReadingImportParts.None : ReadingImportParts.Reading) |
        (import.Stars is null || isRated ? ReadingImportParts.None : ReadingImportParts.Rating) |
        (import.Notes.Count == 0 || hasNotes ? ReadingImportParts.None : ReadingImportParts.Notes);

    private static IEnumerable<Guid> NoteIds(Guid accountId, ReadingImport import) =>
        import.Notes.Select((_, index) => DerivedId.From("imported-note", accountId, import.Key, index));
}
