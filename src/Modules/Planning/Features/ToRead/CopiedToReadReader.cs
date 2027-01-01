using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Planning.Features.ToRead;

internal sealed class CopiedToReadReader(LegivumDbContext database) : ICopiedToReadReader
{
    public async Task<IReadOnlyDictionary<Guid, HeldToRead>> InspectAsync(
        Guid accountId,
        IReadOnlyCollection<CopiedToRead> works,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(works);
        Guid[] workIds = [.. works.Select(work => work.WorkId)];
        var entries = (await (
            from list in database.Set<BookList>().AsNoTracking()
            from entry in list.Entries
            where entry.WorkId != null && workIds.Contains(entry.WorkId.Value)
            select new
            {
                list.AccountId,
                WorkId = entry.WorkId!.Value,
                entry.Id,
                entry.Revision,
                IsListed = entry.TakenOffAt == null,
            })
            .ToListAsync(cancellationToken))
            .ToLookup(entry => entry.WorkId);
        return works.ToDictionary(work => work.WorkId, work =>
        {
            var held = entries[work.WorkId].SingleOrDefault(entry =>
                entry.AccountId == accountId && entry.Id == work.Entry?.Id);
            // An entry that was taken off the list leaves nothing to keep.
            CopiedToReadUse use = entries[work.WorkId].Any(entry =>
                entry.AccountId == accountId &&
                entry.IsListed &&
                new RecordRevision(entry.Id, entry.Revision) != work.Entry)
                ? CopiedToReadUse.Changed
                : entries[work.WorkId].Any(entry => entry.AccountId != accountId && entry.IsListed)
                    ? CopiedToReadUse.InUse
                    : CopiedToReadUse.Unchanged;
            return new HeldToRead(use, held?.Id, held?.IsListed ?? false);
        });
    }
}
