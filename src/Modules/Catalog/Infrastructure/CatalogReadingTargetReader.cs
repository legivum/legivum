using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogReadingTargetReader(LegivumDbContext database)
    : ICatalogReadingTargetReader
{
    public Task<CatalogReadingTarget?> ReadAsync(
        CatalogReadingTargetQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.TargetId == Guid.Empty || !Enum.IsDefined(query.Kind))
        {
            throw new ArgumentException("Catalog reading target is invalid.", nameof(query));
        }

        return query.Kind switch
        {
            CatalogReadingTargetKind.LibraryCatalogEntry =>
                ReadLibraryEntryAsync(query.TargetId, cancellationToken),
            CatalogReadingTargetKind.SharedEdition =>
                ReadSharedEditionAsync(query.TargetId, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(query)),
        };
    }

    private Task<CatalogReadingTarget?> ReadLibraryEntryAsync(
        Guid catalogEntryId,
        CancellationToken cancellationToken) =>
        (from binding in database.Set<LibraryEditionBinding>().AsNoTracking()
         join edition in database.Set<Edition>().AsNoTracking()
             on new { binding.EditionId, ScopeKey = binding.EditionScopeKey }
             equals new { EditionId = edition.Id, edition.ScopeKey }
         join promotionCandidate in database.Set<CatalogEditionPromotion>().AsNoTracking()
             on edition.Id equals promotionCandidate.SharedEditionId into promotions
         from promotion in promotions.DefaultIfEmpty()
         where binding.Id == catalogEntryId
         select new CatalogReadingTarget(
             promotion == null ? edition.WorkId : promotion.LocalWorkId,
             edition.Id,
             binding.LibraryId,
             edition.PrintedTitle,
             database.Set<WorkContribution>()
                 .Where(author => author.WorkId == edition.WorkId)
                 .OrderBy(author => author.Position)
                 .Select(author => author.CreditedAs)
                 .ToList()))
        .SingleOrDefaultAsync(cancellationToken);

    private Task<CatalogReadingTarget?> ReadSharedEditionAsync(
        Guid editionId,
        CancellationToken cancellationToken) =>
        (from edition in database.Set<Edition>().AsNoTracking()
         join promotionCandidate in database.Set<CatalogEditionPromotion>().AsNoTracking()
             on edition.Id equals promotionCandidate.SharedEditionId into promotions
         from promotion in promotions.DefaultIfEmpty()
         where edition.Id == editionId && edition.Scope == CatalogScope.Shared
         select new CatalogReadingTarget(
             promotion == null ? edition.WorkId : promotion.LocalWorkId,
             edition.Id,
             null,
             edition.PrintedTitle,
             database.Set<WorkContribution>()
                 .Where(author => author.WorkId == edition.WorkId)
                 .OrderBy(author => author.Position)
                 .Select(author => author.CreditedAs)
                 .ToList()))
        .SingleOrDefaultAsync(cancellationToken);
}
