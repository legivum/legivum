using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed class PromoteLibraryCatalogEntryService(
    LegivumDbContext database,
    ICatalogPromotionService catalogPromotionService)
{
    internal async Task<PromoteLibraryCatalogEntryResult> PromoteAsync(
        AuthenticatedRequestActor actor,
        Guid libraryId,
        Guid catalogEntryId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (libraryId == Guid.Empty || catalogEntryId == Guid.Empty)
        {
            throw new ArgumentException("Catalog promotion identity is invalid.");
        }

        LibraryRole? role = await database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.AccountId == actor.AccountId &&
                membership.LibraryId == libraryId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return PromoteLibraryCatalogEntryResult.NotFound;
        }
        if (!actor.IsInstanceAdmin || !LibraryBookAccessPolicy.CanAdd(role.Value))
        {
            return PromoteLibraryCatalogEntryResult.Forbidden;
        }

        CatalogPromotionResult result = await catalogPromotionService.PromoteAsync(
            new CatalogPromotionRequest(
                libraryId,
                new CatalogLibraryEditionId(catalogEntryId)),
            cancellationToken);
        return result.Status switch
        {
            CatalogPromotionStatus.Promoted =>
                PromoteLibraryCatalogEntryResult.Promoted(Response(result)),
            CatalogPromotionStatus.AlreadyPromoted =>
                PromoteLibraryCatalogEntryResult.Replayed(Response(result)),
            CatalogPromotionStatus.SourceNotFound or CatalogPromotionStatus.SourceNotLocal =>
                PromoteLibraryCatalogEntryResult.NotFound,
            _ => throw new InvalidOperationException("The catalog promotion result is invalid."),
        };

        CatalogPromotionResponse Response(CatalogPromotionResult promotion) => new(
            catalogEntryId,
            promotion.SharedEditionId?.Value ?? throw MissingIdentity(),
            promotion.SharedWorkId?.Value ?? throw MissingIdentity());
    }

    private static InvalidOperationException MissingIdentity() =>
        new("A successful catalog promotion identity is missing.");
}

internal sealed record PromoteLibraryCatalogEntryResult(
    PromoteLibraryCatalogEntryStatus Status,
    CatalogPromotionResponse? Response)
{
    internal static PromoteLibraryCatalogEntryResult NotFound { get; } =
        new(PromoteLibraryCatalogEntryStatus.NotFound, null);
    internal static PromoteLibraryCatalogEntryResult Forbidden { get; } =
        new(PromoteLibraryCatalogEntryStatus.Forbidden, null);
    internal static PromoteLibraryCatalogEntryResult Promoted(CatalogPromotionResponse response) =>
        new(PromoteLibraryCatalogEntryStatus.Promoted, response);
    internal static PromoteLibraryCatalogEntryResult Replayed(CatalogPromotionResponse response) =>
        new(PromoteLibraryCatalogEntryStatus.Replayed, response);
}

internal enum PromoteLibraryCatalogEntryStatus
{
    Promoted,
    Replayed,
    NotFound,
    Forbidden,
}
