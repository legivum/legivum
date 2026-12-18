using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Media.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Media.Features.Covers;

internal sealed class LibraryCoverDesignReader(LegivumDbContext database) : ILibraryCoverDesignReader
{
    internal const int MaximumKeys = 200;

    public async Task<IReadOnlyDictionary<LibraryBookKey, string>> ReadAsync(
        IReadOnlyCollection<LibraryBookKey> keys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            return new Dictionary<LibraryBookKey, string>();
        }
        if (keys.Count > MaximumKeys)
        {
            throw new ArgumentOutOfRangeException(nameof(keys), "Too many books to read at once.");
        }
        Guid[] libraryIds = [.. keys.Select(key => key.LibraryId).Distinct()];
        Guid[] entryIds = [.. keys.Select(key => key.CatalogEntryId).Distinct()];
        var rows = await database.Set<BookCover>()
            .AsNoTracking()
            .Where(cover =>
                cover.Design != null &&
                libraryIds.Contains(cover.LibraryId) &&
                entryIds.Contains(cover.CatalogEntryId))
            .Select(cover => new { cover.LibraryId, cover.CatalogEntryId, cover.Design })
            .ToListAsync(cancellationToken);
        var wanted = keys.ToHashSet();
        return rows
            .Select(row => (Key: new LibraryBookKey(row.LibraryId, row.CatalogEntryId), row.Design))
            .Where(row => wanted.Contains(row.Key))
            .ToDictionary(row => row.Key, row => row.Design!);
    }
}
