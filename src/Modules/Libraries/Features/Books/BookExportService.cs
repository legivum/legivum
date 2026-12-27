using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Books;

/// <summary>Reads a library's books, active and archived, in pages for a file.</summary>
internal sealed class BookExportService(
    LegivumDbContext database,
    ICatalogBookProjectionReader catalogReader,
    ICatalogEditionFactsReader factsReader)
{
    internal const int MaximumPageSize = CatalogProjectionQuery.MaximumEntryCount;

    internal async Task<BookExportResult> ReadAsync(
        Guid accountId,
        Guid libraryId,
        int limit,
        string? cursorValue,
        CancellationToken cancellationToken)
    {
        BookCursor cursor = default;
        if (libraryId == Guid.Empty ||
            limit is < 1 or > MaximumPageSize ||
            cursorValue is not null && !BookCursorCodec.TryDecode(cursorValue, out cursor))
        {
            return new(BookExportStatus.Invalid);
        }
        LibraryRole? role = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership => membership.LibraryId == libraryId && membership.AccountId == accountId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return new(BookExportStatus.NotFound);
        }
        if (!LibraryBookAccessPolicy.CanExport(role.Value))
        {
            return new(BookExportStatus.Forbidden);
        }

        IQueryable<Copy> query = database.Set<Copy>()
            .AsNoTracking()
            .Where(copy => copy.LibraryId == libraryId);
        if (cursorValue is not null)
        {
            query = query.Where(copy =>
                copy.CreatedAt < cursor.CreatedAt ||
                copy.CreatedAt == cursor.CreatedAt && copy.Id.CompareTo(cursor.CopyId) < 0);
        }
        List<Copy> copies = await query
            .OrderByDescending(copy => copy.CreatedAt)
            .ThenByDescending(copy => copy.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        bool hasMore = copies.Count > limit;
        if (hasMore)
        {
            copies.RemoveAt(limit);
        }
        return new(BookExportStatus.Found, new BookExportResponse(
            await DescribeAsync(libraryId, copies, cancellationToken),
            hasMore ? BookCursorCodec.Encode(new BookCursor(copies[^1].CreatedAt, copies[^1].Id)) : null));
    }

    private async Task<IReadOnlyList<ExportedBookResponse>> DescribeAsync(
        Guid libraryId,
        List<Copy> copies,
        CancellationToken cancellationToken)
    {
        if (copies.Count == 0)
        {
            return [];
        }
        Guid[] entryIds = [.. copies.Select(copy => copy.CatalogEntryId).Distinct()];
        var entries = new CatalogProjectionQuery(
            [.. entryIds.Select(id => new CatalogLibraryEditionId(id))]);
        Dictionary<Guid, CatalogBookProjection> books =
            (await catalogReader.ReadAsync(entries, cancellationToken))
            .ToDictionary(book => book.CatalogEntryId.Value);
        IReadOnlyDictionary<Guid, CatalogEditionFacts> facts =
            await factsReader.ReadAsync(entries, cancellationToken);
        Dictionary<Guid, (Guid? Parent, string Name)> places = await database.Set<Location>()
            .AsNoTracking()
            .Where(location => location.LibraryId == libraryId)
            .Select(location => new { location.Id, location.ParentLocationId, location.Name })
            .ToDictionaryAsync(
                location => location.Id,
                location => (location.ParentLocationId, location.Name),
                cancellationToken);
        ILookup<Guid, string> categories = (await (
            from assignment in database.Set<BookCategoryAssignment>().AsNoTracking()
            join category in database.Set<BookCategory>().AsNoTracking()
                on assignment.CategoryId equals category.Id
            where assignment.LibraryId == libraryId && entryIds.Contains(assignment.CatalogEntryId)
            orderby category.Name
            select new { assignment.CatalogEntryId, category.Name })
            .ToListAsync(cancellationToken))
            .ToLookup(item => item.CatalogEntryId, item => item.Name);

        return [.. copies.Select(copy =>
        {
            CatalogBookProjection book = books[copy.CatalogEntryId];
            CatalogEditionFacts fact = facts[copy.CatalogEntryId];
            return new ExportedBookResponse(
                copy.Id,
                book.WorkId.Value,
                book.PrintedTitle,
                book.Subtitle,
                fact.OriginalTitle,
                book.Authors,
                book.Translators,
                fact.Publisher,
                fact.PublicationPlace,
                book.PublicationYear,
                fact.EditionNumber,
                fact.EditionStatement,
                fact.SeriesAndSize.SeriesTitle,
                fact.SeriesAndSize.SeriesNumber,
                book.Isbn,
                fact.Language,
                book.PageCount,
                book.DurationSeconds,
                fact.SeriesAndSize.HeightMillimetres,
                book.Format.ToString(),
                copy.Medium.ToString(),
                copy.Binding?.ToString(),
                copy.Condition,
                Path(places, copy.LocationId),
                [.. categories[copy.CatalogEntryId]],
                copy.AcquiredOn,
                copy.AcquisitionSource,
                copy.Note,
                copy.State.ToString(),
                copy.CreatedAt);
        })];
    }

    private static List<string> Path(
        Dictionary<Guid, (Guid? Parent, string Name)> places,
        Guid? locationId)
    {
        var path = new List<string>();
        // Bounded by the number of places, should two ever contain each other.
        while (locationId is Guid id && places.TryGetValue(id, out var place) && path.Count < places.Count)
        {
            path.Insert(0, place.Name);
            locationId = place.Parent;
        }
        return path;
    }
}

internal sealed record BookExportResult(BookExportStatus Status, BookExportResponse? Page = null);

internal enum BookExportStatus
{
    Found,
    Invalid,
    NotFound,
    Forbidden,
}
