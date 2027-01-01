using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Reading.Features;

internal sealed class CopiedReadingRemover(LegivumDbContext database) : ICopiedReadingRemover
{
    public async Task<IReadOnlyDictionary<Guid, HeldReadingParts>> InspectAsync(
        Guid accountId,
        IReadOnlyCollection<CopiedReadingParts> works,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(works);
        Guid[] workIds = [.. works.Select(work => work.WorkId)];
        var readings = (await database.Set<ReadingRecord>()
            .AsNoTracking()
            .Where(reading => workIds.Contains(reading.WorkId))
            .Select(reading => new { reading.Id, reading.WorkId, reading.AccountId })
            .ToListAsync(cancellationToken))
            .ToLookup(reading => reading.WorkId);
        Guid[] own =
            [.. readings.SelectMany(work => work).Where(reading => reading.AccountId == accountId).Select(reading => reading.Id)];
        ILookup<Guid, RecordRevision> attempts = (await database.Set<ReadingAttempt>()
            .AsNoTracking()
            .Where(attempt => own.Contains(attempt.ReadingId))
            .Select(attempt => new { attempt.ReadingId, attempt.Id, attempt.Revision })
            .ToListAsync(cancellationToken))
            .ToLookup(attempt => attempt.ReadingId, attempt => new RecordRevision(attempt.Id, attempt.Revision));
        ILookup<Guid, RecordRevision> sessions = (await database.Set<ReadingSession>()
            .AsNoTracking()
            .Where(session => session.ReadingId != null && own.Contains(session.ReadingId.Value))
            .Select(session => new { ReadingId = session.ReadingId!.Value, session.Id, session.Revision })
            .ToListAsync(cancellationToken))
            .ToLookup(session => session.ReadingId, session => new RecordRevision(session.Id, session.Revision));
        ILookup<Guid, Found> ratings = (await database.Set<WorkRating>()
            .AsNoTracking()
            .Where(rating => workIds.Contains(rating.WorkId))
            .Select(rating => new Found(rating.WorkId, rating.AccountId, rating.Id, rating.Revision))
            .ToListAsync(cancellationToken))
            .ToLookup(rating => rating.WorkId);
        ILookup<Guid, Found> notes = (await database.Set<ReadingNote>()
            .AsNoTracking()
            .Where(note => workIds.Contains(note.WorkId))
            .Select(note => new Found(note.WorkId, note.AccountId, note.Id, note.Revision))
            .ToListAsync(cancellationToken))
            .ToLookup(note => note.WorkId);

        return works.ToDictionary(work => work.WorkId, work =>
        {
            Guid[] readingIds =
                [.. readings[work.WorkId].Where(reading => reading.AccountId == accountId).Select(reading => reading.Id)];
            RecordRevision[] heldAttempts = [.. readingIds.SelectMany(id => attempts[id])];
            RecordRevision[] heldSessions = [.. readingIds.SelectMany(id => sessions[id])];
            RecordRevision[] heldRatings = Own(ratings[work.WorkId]);
            RecordRevision[] heldNotes = Own(notes[work.WorkId]);
            // What the reader took away since leaves nothing to keep; what is new
            // or different does.
            bool isChanged =
                heldAttempts.Except(work.Attempts).Any() ||
                heldSessions.Except(work.Sessions).Any() ||
                heldRatings.Any(rating => rating.Revision != work.RatingRevision) ||
                heldNotes.Except(work.Notes).Any();
            bool isUsed =
                readings[work.WorkId].Any(reading => reading.AccountId != accountId) ||
                ratings[work.WorkId].Concat(notes[work.WorkId]).Any(found => found.AccountId != accountId);
            return new HeldReadingParts(
                isChanged ? AddedReadingUse.Changed : isUsed ? AddedReadingUse.InUse : AddedReadingUse.Unchanged,
                readingIds,
                heldAttempts,
                heldSessions,
                heldRatings,
                heldNotes);
        });

        RecordRevision[] Own(IEnumerable<Found> found) =>
            [.. found.Where(one => one.AccountId == accountId).Select(one => new RecordRevision(one.Id, one.Revision))];
    }

    public async Task<bool> RemoveAsync(
        Guid accountId,
        IReadOnlyCollection<HeldReadingParts> parts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parts);
        RecordRevision[] attempts = [.. parts.SelectMany(part => part.Attempts)];
        RecordRevision[] sessions = [.. parts.SelectMany(part => part.Sessions)];
        RecordRevision[] ratings = [.. parts.SelectMany(part => part.Ratings)];
        RecordRevision[] notes = [.. parts.SelectMany(part => part.Notes)];
        Guid[] attemptIds = [.. attempts.Select(attempt => attempt.Id)];
        Guid[] readingIds = [.. parts.SelectMany(part => part.ReadingIds)];
        // Progress advances the revision of its attempt. Something recorded in
        // this very moment holds its reading by a foreign key.
        await database.Set<ProgressObservation>()
            .Where(progress => attemptIds.Contains(progress.AttemptId))
            .ExecuteDeleteAsync(cancellationToken);
        return await notes.DeleteAsync(
                (revision, ids) => database.Set<ReadingNote>().Where(note =>
                    note.AccountId == accountId && note.Revision == revision && ids.Contains(note.Id)),
                cancellationToken) &&
            await ratings.DeleteAsync(
                (revision, ids) => database.Set<WorkRating>().Where(rating =>
                    rating.AccountId == accountId && rating.Revision == revision && ids.Contains(rating.Id)),
                cancellationToken) &&
            await sessions.DeleteAsync(
                (revision, ids) => database.Set<ReadingSession>().Where(session =>
                    session.AccountId == accountId && session.Revision == revision && ids.Contains(session.Id)),
                cancellationToken) &&
            await attempts.DeleteAsync(
                (revision, ids) => database.Set<ReadingAttempt>().Where(attempt =>
                    readingIds.Contains(attempt.ReadingId) &&
                    attempt.Revision == revision &&
                    ids.Contains(attempt.Id)),
                cancellationToken) &&
            await database.Set<ReadingRecord>()
                .Where(reading => reading.AccountId == accountId && readingIds.Contains(reading.Id))
                .ExecuteDeleteAsync(cancellationToken) == readingIds.Length;
    }

    private sealed record Found(Guid WorkId, Guid AccountId, Guid Id, long Revision);
}
