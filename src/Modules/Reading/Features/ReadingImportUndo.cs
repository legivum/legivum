using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Reading.Features;

internal sealed class ReadingImportUndo(LegivumDbContext database) : IReadingImportUndo
{
    public async Task<IReadOnlyDictionary<Guid, PresentReadingParts>> InspectAsync(
        Guid accountId,
        IReadOnlyCollection<AddedReadingParts> works,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(works);
        Guid[] workIds = [.. works.Select(work => work.WorkId)];
        ILookup<Guid, Found> readings = (await database.Set<ReadingRecord>()
            .AsNoTracking()
            .Where(reading => workIds.Contains(reading.WorkId))
            .Select(reading => new Found(
                reading.Id,
                reading.WorkId,
                reading.AccountId,
                reading.UpdatedAt != reading.CreatedAt ||
                    // An import records one reading, and one that ended carries the
                    // time of the import.
                    reading.Attempts.Count != 1 ||
                    reading.Attempts.Any(attempt =>
                        attempt.UpdatedAt != attempt.CreatedAt ||
                        attempt.TrashedAt != null ||
                        attempt.ProgressSequence != 0) ||
                    database.Set<ReadingSession>().Any(session => session.ReadingId == reading.Id)))
            .ToListAsync(cancellationToken))
            .ToLookup(reading => reading.WorkId);
        ILookup<Guid, Found> ratings = (await database.Set<WorkRating>()
            .AsNoTracking()
            .Where(rating => workIds.Contains(rating.WorkId))
            .Select(rating => new Found(
                rating.Id, rating.WorkId, rating.AccountId, rating.Revision != 1))
            .ToListAsync(cancellationToken))
            .ToLookup(rating => rating.WorkId);
        ILookup<Guid, Found> notes = (await database.Set<ReadingNote>()
            .AsNoTracking()
            .Where(note => workIds.Contains(note.WorkId))
            .Select(note => new Found(
                note.Id, note.WorkId, note.AccountId, note.Revision != 1))
            .ToListAsync(cancellationToken))
            .ToLookup(note => note.WorkId);
        Guid[] addedReadings = [.. works.SelectMany(work => work.ReadingIds)];
        ILookup<Guid, Guid> attempts = (await database.Set<ReadingAttempt>()
            .AsNoTracking()
            .Where(attempt => addedReadings.Contains(attempt.ReadingId))
            .Select(attempt => new { attempt.ReadingId, attempt.Id })
            .ToListAsync(cancellationToken))
            .ToLookup(attempt => attempt.ReadingId, attempt => attempt.Id);

        return works.ToDictionary(work => work.WorkId, work =>
        {
            HashSet<Guid> added = [.. work.ReadingIds, .. work.RatingIds, .. work.NoteIds];
            Found[] all = [.. readings[work.WorkId], .. ratings[work.WorkId], .. notes[work.WorkId]];
            bool isChanged = all.Any(found => found.AccountId == accountId &&
                (added.Contains(found.Id) ? found.IsChanged : work.WorkGoes));
            bool isUsed = work.WorkGoes && all.Any(found => found.AccountId != accountId);
            Guid[] readingIds = Present(readings[work.WorkId]);
            return new PresentReadingParts(
                isChanged ? AddedReadingUse.Changed : isUsed ? AddedReadingUse.InUse : AddedReadingUse.Unchanged,
                readingIds,
                [.. readingIds.SelectMany(id => attempts[id])],
                Present(ratings[work.WorkId]),
                Present(notes[work.WorkId]));

            Guid[] Present(IEnumerable<Found> found) =>
                [.. found.Where(one => one.AccountId == accountId && added.Contains(one.Id)).Select(one => one.Id)];
        });
    }

    public async Task<bool> RemoveAsync(
        Guid accountId,
        IReadOnlyCollection<PresentReadingParts> parts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parts);
        Guid[] noteIds = [.. parts.SelectMany(part => part.NoteIds)];
        Guid[] ratingIds = [.. parts.SelectMany(part => part.RatingIds)];
        Guid[] attemptIds = [.. parts.SelectMany(part => part.AttemptIds)];
        Guid[] readingIds = [.. parts.SelectMany(part => part.ReadingIds)];
        // Each statement asks again whether its rows are as they were; progress
        // and sessions that were faster hold their reading by a foreign key.
        return await database.Set<ReadingNote>()
                .Where(note => note.AccountId == accountId && note.Revision == 1 && noteIds.Contains(note.Id))
                .ExecuteDeleteAsync(cancellationToken) == noteIds.Length &&
            await database.Set<WorkRating>()
                .Where(rating => rating.AccountId == accountId && rating.Revision == 1 && ratingIds.Contains(rating.Id))
                .ExecuteDeleteAsync(cancellationToken) == ratingIds.Length &&
            await database.Set<ReadingAttempt>()
                .Where(attempt =>
                    attempt.UpdatedAt == attempt.CreatedAt &&
                    attemptIds.Contains(attempt.Id) &&
                    readingIds.Contains(attempt.ReadingId))
                .ExecuteDeleteAsync(cancellationToken) == attemptIds.Length &&
            await database.Set<ReadingRecord>()
                .Where(reading =>
                    reading.AccountId == accountId &&
                    reading.UpdatedAt == reading.CreatedAt &&
                    readingIds.Contains(reading.Id))
                .ExecuteDeleteAsync(cancellationToken) == readingIds.Length;
    }

    private sealed record Found(Guid Id, Guid WorkId, Guid AccountId, bool IsChanged);
}
