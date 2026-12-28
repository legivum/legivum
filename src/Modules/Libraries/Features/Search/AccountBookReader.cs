using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Copies;
using Legivum.Modules.Libraries.Features.Listing;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Search;

internal sealed class AccountBookReader(
    LegivumDbContext database,
    AccessibleBookSearchService search,
    CopyManagementService copies,
    ListLibrariesService libraries,
    ICatalogEditionFactsReader editionFacts) : IAccountBookReader
{
    private const int MaximumListedLibraries = 50;

    public async Task<BookSearchResponse?> SearchAsync(
        Guid accountId,
        AccountBookQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return BookSearchQuery.TryCreate(
            query.Query,
            query.LibraryId,
            locationId: null,
            state: null,
            query.ReadingStatus,
            query.Limit,
            query.Cursor,
            out BookSearchQuery? parsed,
            out _,
            query.Sort,
            query.Category,
            query.WithoutCategory)
            ? await search.SearchAsync(accountId, parsed!, cancellationToken)
            : null;
    }

    public async Task<IReadOnlyDictionary<Guid, AccountBookSeries>> ReadSeriesAsync(
        IReadOnlyCollection<Guid> catalogEntryIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(catalogEntryIds);
        var series = new Dictionary<Guid, AccountBookSeries>();
        foreach (Guid[] page in catalogEntryIds.Distinct().Chunk(CatalogProjectionQuery.MaximumEntryCount))
        {
            IReadOnlyDictionary<Guid, CatalogEditionFacts> facts = await editionFacts.ReadAsync(
                new CatalogProjectionQuery([.. page.Select(id => new CatalogLibraryEditionId(id))]),
                cancellationToken);
            foreach ((Guid entryId, CatalogEditionFacts edition) in facts)
            {
                if (edition.SeriesAndSize.SeriesTitle is { } title)
                {
                    series[entryId] = new AccountBookSeries(title, edition.SeriesAndSize.SeriesNumber);
                }
            }
        }
        return series;
    }

    public async Task<CopyDetailResponse?> FindAsync(
        Guid accountId,
        Guid copyId,
        CancellationToken cancellationToken)
    {
        Guid? libraryId = await (
            from copy in database.Set<Copy>().AsNoTracking()
            join membership in database.Set<LibraryMembership>().AsNoTracking()
                on copy.LibraryId equals membership.LibraryId
            where copy.Id == copyId && membership.AccountId == accountId
            select (Guid?)copy.LibraryId)
            .SingleOrDefaultAsync(cancellationToken);
        if (libraryId is null)
        {
            return null;
        }

        CopyManagementResult result = await copies.GetAsync(
            accountId,
            libraryId.Value,
            copyId,
            cancellationToken);
        return result.Copy;
    }

    public async Task<bool> HasLibraryAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        await libraries.GetAsync(accountId, libraryId, cancellationToken) is not null;

    public Task<LibraryListResponse> ListLibrariesAsync(
        Guid accountId,
        CancellationToken cancellationToken) =>
        libraries.ListAsync(accountId, MaximumListedLibraries, cursor: null, cancellationToken);
}
