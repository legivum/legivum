using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Media.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Media.Features.Covers;

internal sealed class LibraryBookLookReader(LegivumDbContext database) : ILibraryBookLookReader
{
    internal const int MaximumKeys = 200;

    public async Task<IReadOnlyDictionary<LibraryBookKey, LibraryBookLook>> ReadAsync(
        IReadOnlyCollection<LibraryBookKey> keys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            return new Dictionary<LibraryBookKey, LibraryBookLook>();
        }
        if (keys.Count > MaximumKeys)
        {
            throw new ArgumentOutOfRangeException(nameof(keys), "Too many books to read at once.");
        }
        Guid[] libraryIds = [.. keys.Select(key => key.LibraryId).Distinct()];
        Guid[] entryIds = [.. keys.Select(key => key.CatalogEntryId).Distinct()];
        var rows = await (
            from cover in database.Set<BookCover>().AsNoTracking()
            join spine in database.Set<CoverObject>().AsNoTracking() on cover.SpineObjectId equals spine.Id into spines
            from spine in spines.DefaultIfEmpty()
            where (cover.Design != null || cover.ObjectId != null || cover.SpineObjectId != null) &&
                libraryIds.Contains(cover.LibraryId) &&
                entryIds.Contains(cover.CatalogEntryId)
            select new
            {
                cover.LibraryId,
                cover.CatalogEntryId,
                cover.Design,
                HasCover = cover.ObjectId != null,
                cover.Revision,
                Width = (int?)spine.Width,
                Height = (int?)spine.Height,
            })
            .ToListAsync(cancellationToken);
        var wanted = keys.ToHashSet();
        return rows
            .Select(row => (
                Key: new LibraryBookKey(row.LibraryId, row.CatalogEntryId),
                Look: new LibraryBookLook(
                    row.Design,
                    row.Width / (double?)row.Height is double aspect ? Math.Round(aspect, 3) : null,
                    row.HasCover,
                    row.Revision)))
            .Where(row => wanted.Contains(row.Key))
            .ToDictionary(row => row.Key, row => row.Look);
    }
}
