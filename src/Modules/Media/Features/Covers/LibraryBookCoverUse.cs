using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Media.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Media.Features.Covers;

// A cover that was removed again counts too: its record keeps the revision.
internal sealed class LibraryBookCoverUse(LegivumDbContext database) : ILibraryBookCoverUse
{
    public async Task<IReadOnlySet<Guid>> FindTouchedAsync(
        Guid libraryId,
        IReadOnlyCollection<Guid> catalogEntryIds,
        CancellationToken cancellationToken)
    {
        Guid[] ids = [.. catalogEntryIds];
        return await database.Set<BookCover>()
            .AsNoTracking()
            .Where(cover => cover.LibraryId == libraryId && ids.Contains(cover.CatalogEntryId))
            .Select(cover => cover.CatalogEntryId)
            .ToHashSetAsync(cancellationToken);
    }
}
