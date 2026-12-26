using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Reading.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Reading.Features;

// A reading shows the name its book has now. The name kept when the reading
// began is only for a book that no library of the account holds any more.
internal sealed class ReadingTitles(
    LegivumDbContext database,
    ILibraryReadingBookLocator bookLocator,
    ICatalogBookProjectionReader catalogReader)
{
    // Keyed by catalog entry; the caller has already located the books.
    internal async Task<IReadOnlyDictionary<Guid, CatalogBookProjection>> ReadBooksAsync(
        IEnumerable<ReadingBookLocation> books,
        CancellationToken cancellationToken)
    {
        CatalogLibraryEditionId[] entries =
        [
            .. books.Select(book => new CatalogLibraryEditionId(book.CatalogEntryId)).Distinct(),
        ];
        return entries.Length == 0
            ? new Dictionary<Guid, CatalogBookProjection>()
            : (await catalogReader.ReadAsync(new CatalogProjectionQuery(entries), cancellationToken))
                .ToDictionary(book => book.CatalogEntryId.Value);
    }

    // Keyed by reading. Books that cannot be located are absent.
    internal async Task<IReadOnlyDictionary<Guid, string>> ReadForReadingsAsync(
        Guid accountId,
        IEnumerable<Guid> readingIds,
        CancellationToken cancellationToken)
    {
        Guid[] ids = [.. readingIds.Distinct()];
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, string>();
        }
        Dictionary<Guid, Guid> workByReading = await database.Set<ReadingRecord>()
            .AsNoTracking()
            .Where(reading => reading.AccountId == accountId && ids.Contains(reading.Id))
            .ToDictionaryAsync(reading => reading.Id, reading => reading.WorkId, cancellationToken);
        IReadOnlyDictionary<Guid, ReadingBookLocation> located = await bookLocator.LocateAsync(
            accountId,
            [.. workByReading.Values.Select(workId => new ReadingBookCandidate(workId, null))],
            cancellationToken);
        IReadOnlyDictionary<Guid, CatalogBookProjection> books = await ReadBooksAsync(
            located.Values,
            cancellationToken);

        var titles = new Dictionary<Guid, string>(workByReading.Count);
        foreach ((Guid readingId, Guid workId) in workByReading)
        {
            if (located.TryGetValue(workId, out ReadingBookLocation? location) &&
                books.TryGetValue(location.CatalogEntryId, out CatalogBookProjection? book))
            {
                titles[readingId] = book.PrintedTitle;
            }
        }
        return titles;
    }
}
