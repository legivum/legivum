using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Domain;
using Legivum.Modules.Reading.Contracts;

namespace Legivum.Modules.Planning.Features.ToRead;

// Adds what other modules know about the listed books: the copy to open, how it
// looks, whether it is being read, and a possible match for a wanted book.
internal sealed class ToReadProjector(
    ILibraryReadingBookLocator bookLocator,
    ILibraryBookLookReader bookLooks,
    ILibraryTitleMatchReader titleMatches,
    IOpenReadingReader openReadings)
{
    // The most books the locator and the look reader take at once.
    private const int ChunkSize = 100;

    internal async Task<IReadOnlyList<ToReadEntryResponse>> ProjectAsync(
        Guid accountId,
        IReadOnlyCollection<BookListEntry> entries,
        IReadOnlyCollection<Guid> listedWorkIds,
        CancellationToken cancellationToken)
    {
        Guid[] workIds = [.. entries
            .Where(entry => entry.WorkId is not null)
            .Select(entry => entry.WorkId!.Value)
            .Distinct()];
        var books = new Dictionary<Guid, ReadingBookLocation>();
        var looks = new Dictionary<LibraryBookKey, LibraryBookLook>();
        foreach (Guid[] chunk in workIds.Chunk(ChunkSize))
        {
            IReadOnlyDictionary<Guid, ReadingBookLocation> located = await bookLocator.LocateAsync(
                accountId,
                [.. chunk.Select(workId => new ReadingBookCandidate(workId, null))],
                cancellationToken);
            foreach ((Guid workId, ReadingBookLocation location) in located)
            {
                books[workId] = location;
            }
            foreach ((LibraryBookKey key, LibraryBookLook look) in await bookLooks.ReadAsync(
                [.. located.Values.Select(KeyOf).Distinct()],
                cancellationToken))
            {
                looks[key] = look;
            }
        }
        IReadOnlyDictionary<Guid, OpenReading> readings = await openReadings.ReadAsync(
            accountId,
            workIds,
            cancellationToken);
        IReadOnlyDictionary<Guid, LibraryTitleMatch> matches = await titleMatches.MatchAsync(
            accountId,
            [.. entries
                .Where(entry => entry.WorkId is null)
                .Select(entry => new LibraryTitleQuery(
                    entry.Id,
                    entry.Title,
                    entry.Author,
                    entry.DeclinedWorkIds))],
            listedWorkIds,
            cancellationToken);

        return [.. entries.Select(entry => new ToReadEntryResponse(
            entry.Id,
            entry.WorkId,
            entry.Title,
            entry.Author,
            entry.Note,
            entry.CreatedAt,
            entry.Revision,
            entry.WorkId is Guid read && readings.TryGetValue(read, out OpenReading? reading)
                ? new ToReadReadingResponse(reading.ReadingId, reading.Status)
                : null,
            entry.WorkId is Guid held && books.TryGetValue(held, out ReadingBookLocation? book)
                ? ToBook(book, looks.GetValueOrDefault(KeyOf(book)))
                : null,
            matches.TryGetValue(entry.Id, out LibraryTitleMatch? match)
                ? new ToReadMatchResponse(
                    match.WorkId,
                    match.LibraryId,
                    match.LibraryName,
                    match.CopyId,
                    match.CatalogEntryId,
                    match.Title,
                    match.Authors)
                : null))];
    }

    private static LibraryBookKey KeyOf(ReadingBookLocation location) =>
        new(location.LibraryId, location.CatalogEntryId);

    private static ToReadBookResponse ToBook(ReadingBookLocation location, LibraryBookLook? look) =>
        new(
            location.LibraryId,
            location.CopyId,
            location.CatalogEntryId,
            look?.CoverDesign,
            look?.HasCover ?? false,
            look?.Revision ?? 0);
}
