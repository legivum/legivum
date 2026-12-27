using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogEditionFactsReader(LegivumDbContext database)
    : ICatalogEditionFactsReader
{
    public async Task<IReadOnlyDictionary<Guid, CatalogEditionFacts>> ReadAsync(
        CatalogProjectionQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Guid[] entryIds = [.. query.CatalogEntryIds.Select(entry => entry.Value)];
        var rows = await (
            from binding in database.Set<LibraryEditionBinding>().AsNoTracking()
            join edition in database.Set<Edition>().AsNoTracking()
                on new { Id = binding.EditionId, ScopeKey = binding.EditionScopeKey }
                equals new { edition.Id, edition.ScopeKey }
            where entryIds.Contains(binding.Id)
            select new
            {
                EntryId = binding.Id,
                OriginalTitle = database.Set<WorkTitle>()
                    .Where(title => title.WorkId == edition.WorkId && title.Kind == WorkTitleKind.Original)
                    .OrderBy(title => title.Position)
                    .Select(title => title.Value)
                    .FirstOrDefault(),
                edition.Language,
                edition.Publisher,
                edition.PublicationPlace,
                edition.EditionNumber,
                edition.EditionStatement,
                edition.SeriesTitle,
                edition.SeriesNumber,
                edition.HeightMillimetres,
            }).ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.EntryId, row => new CatalogEditionFacts(
            row.OriginalTitle,
            row.Language,
            row.Publisher,
            row.PublicationPlace,
            row.EditionNumber,
            row.EditionStatement,
            CatalogSeriesAndSize.Create(row.SeriesTitle, row.SeriesNumber, row.HeightMillimetres)));
    }
}
