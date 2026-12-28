using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Reading.Contracts;

namespace Legivum.Modules.Reading.Features;

internal sealed class AccountReadingNoteReader(
    ReadingNoteService notes,
    ICatalogReadingTargetReader targetReader) : IAccountReadingNoteReader
{
    public async Task<ReadingNoteListResponse?> ListAsync(
        Guid accountId,
        Guid? catalogEntryId,
        string? query,
        int limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        Guid? workId = null;
        if (catalogEntryId is Guid entryId)
        {
            // Notes belong to the work, so another edition of it has the same.
            CatalogReadingTarget? target = await targetReader.ReadAsync(
                new CatalogReadingTargetQuery(CatalogReadingTargetKind.LibraryCatalogEntry, entryId),
                cancellationToken);
            if (target is null)
            {
                return new ReadingNoteListResponse([], null);
            }
            workId = target.WorkId;
        }
        return (await notes.ListAsync(accountId, limit, cursor, query, workId, cancellationToken)).List;
    }
}
