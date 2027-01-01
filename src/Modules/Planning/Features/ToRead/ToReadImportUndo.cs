using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Planning.Features.ToRead;

internal sealed class ToReadImportUndo(
    LegivumDbContext database,
    ToReadStore store,
    TimeProvider timeProvider) : IToReadImportUndo
{
    public Task LockAsync(Guid accountId, CancellationToken cancellationToken) =>
        store.LockAsync(accountId, cancellationToken);

    public async Task<AddedToReadState> InspectAsync(
        Guid accountId,
        AddedToRead added,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(added);
        Guid[] entryIds = [.. added.EntryIds];
        Guid[] workIds = [.. added.RemovedWorkIds];
        HashSet<Guid> attemptIds = [.. added.AttemptIds];
        List<BookListEntry> entries = await Entries(accountId)
            .Where(entry => entryIds.Contains(entry.Id))
            .ToListAsync(cancellationToken);
        var others = await (
            from list in database.Set<BookList>().AsNoTracking()
            from entry in list.Entries
            where entry.TakenOffAt == null &&
                entry.WorkId != null &&
                workIds.Contains(entry.WorkId.Value) &&
                !entryIds.Contains(entry.Id)
            select new { list.AccountId, WorkId = entry.WorkId!.Value })
            .ToListAsync(cancellationToken);
        return new AddedToReadState(
            entries.Where(entry => entry.IsListed).Select(entry => entry.Id).ToHashSet(),
            entries.Where(IsChanged).Select(entry => entry.Id).ToHashSet(),
            others.Where(entry => entry.AccountId == accountId).Select(entry => entry.WorkId).ToHashSet(),
            others.Where(entry => entry.AccountId != accountId).Select(entry => entry.WorkId).ToHashSet());

        // Taking an entry off is one step. What the reader took off needs no
        // keeping, unless they had changed it before.
        bool IsChanged(BookListEntry entry) => entry.Revision != 1 && !(
            entry.Revision == 2 &&
            (entry.TakenOffReason == TakenOffReason.Removed ||
             entry.FinishedAttemptId is Guid attemptId && attemptIds.Contains(attemptId)));
    }

    public async Task<IReadOnlyList<Guid>> FindReturningAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> attemptIds,
        IReadOnlyCollection<Guid> removedEntryIds,
        CancellationToken cancellationToken)
    {
        Guid[] attempts = [.. attemptIds];
        Guid[] removed = [.. removedEntryIds];
        List<BookListEntry> finished = await Entries(accountId)
            .Where(entry =>
                entry.FinishedAttemptId != null &&
                attempts.Contains(entry.FinishedAttemptId.Value) &&
                !removed.Contains(entry.Id))
            .ToListAsync(cancellationToken);
        Guid[] workIds = [.. finished.Where(entry => entry.WorkId is not null).Select(entry => entry.WorkId!.Value)];
        HashSet<Guid> listedAgain = await Entries(accountId)
            .Where(entry =>
                entry.TakenOffAt == null &&
                entry.WorkId != null &&
                workIds.Contains(entry.WorkId.Value) &&
                !removed.Contains(entry.Id))
            .Select(entry => entry.WorkId!.Value)
            .ToHashSetAsync(cancellationToken);
        return [.. finished
            .Where(entry => entry.WorkId is not Guid workId || listedAgain.Add(workId))
            .Select(entry => entry.Id)];
    }

    public async Task StageAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> removedEntryIds,
        IReadOnlyCollection<Guid> returningEntryIds,
        CancellationToken cancellationToken)
    {
        Guid[] removed = [.. removedEntryIds];
        Guid[] returning = [.. returningEntryIds];
        if (removed.Length + returning.Length == 0)
        {
            return;
        }
        BookList list = await database.Set<BookList>()
            .Include(candidate => candidate.Entries.Where(entry =>
                entry.TakenOffAt == null || removed.Contains(entry.Id) || returning.Contains(entry.Id)))
            .SingleAsync(
                candidate => candidate.AccountId == accountId && candidate.Kind == BookListKind.ToRead,
                cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        list.Delete(removed.ToHashSet(), now);
        foreach (Guid entryId in returning)
        {
            list.PutBack(list.Entries.Single(entry => entry.Id == entryId), now);
        }
    }

    private IQueryable<BookListEntry> Entries(Guid accountId) =>
        database.Set<BookList>()
            .AsNoTracking()
            .Where(list => list.AccountId == accountId && list.Kind == BookListKind.ToRead)
            .SelectMany(list => list.Entries);
}
