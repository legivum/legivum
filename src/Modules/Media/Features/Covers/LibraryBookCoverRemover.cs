using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Media.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Media.Features.Covers;

// The files themselves go later, by the cleanup that also removes replaced ones.
internal sealed class LibraryBookCoverRemover(LegivumDbContext database) : ILibraryBookCoverRemover
{
    public Task LockAsync(CancellationToken cancellationToken) =>
        CoverStorageBarrier.AcquireAsync(database, cancellationToken);

    public async Task<IReadOnlyList<HeldBookCover>> ReadAsync(
        Guid libraryId,
        CancellationToken cancellationToken) =>
        await database.Set<BookCover>()
            .AsNoTracking()
            .Where(cover => cover.LibraryId == libraryId)
            .Select(cover => new HeldBookCover(
                cover.CatalogEntryId,
                cover.Revision,
                (cover.ObjectId == null ? 0 : 1) + (cover.SpineObjectId == null ? 0 : 1)))
            .ToListAsync(cancellationToken);

    public async Task<bool> RemoveAsync(
        Guid libraryId,
        IReadOnlyCollection<HeldBookCover> covers,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(covers);
        Guid[] entryIds = [.. covers.Select(cover => cover.CatalogEntryId)];
        var photos = await database.Set<BookCover>()
            .Where(cover => cover.LibraryId == libraryId && entryIds.Contains(cover.CatalogEntryId))
            .Select(cover => new { cover.ObjectId, cover.SpineObjectId })
            .ToListAsync(cancellationToken);
        Guid[] objectIds =
            [.. photos.SelectMany(photo => new[] { photo.ObjectId, photo.SpineObjectId }).OfType<Guid>()];
        await database.Set<CoverOperation>()
            .Where(operation => operation.LibraryId == libraryId && entryIds.Contains(operation.CatalogEntryId))
            .ExecuteDeleteAsync(cancellationToken);
        RecordRevision[] looks =
            [.. covers.Select(cover => new RecordRevision(cover.CatalogEntryId, cover.Revision))];
        if (!await looks.DeleteAsync(
            (revision, ids) => database.Set<BookCover>().Where(cover =>
                cover.LibraryId == libraryId &&
                cover.Revision == revision &&
                ids.Contains(cover.CatalogEntryId)),
            cancellationToken))
        {
            return false;
        }
        return await database.Set<CoverObject>()
            .Where(item => objectIds.Contains(item.Id))
            .ExecuteUpdateAsync(
                update => update.SetProperty(item => item.State, CoverObjectState.PendingDelete),
                cancellationToken) == objectIds.Length;
    }
}
