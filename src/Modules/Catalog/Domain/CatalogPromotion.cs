namespace Legivum.Modules.Catalog.Domain;

internal sealed class CatalogWorkPromotion
{
    private CatalogWorkPromotion()
    {
    }

    internal Guid LocalWorkId { get; private set; }
    internal Guid LocalScopeKey { get; private set; }
    internal Guid SharedWorkId { get; private set; }
    internal Guid SharedScopeKey { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }

    internal static CatalogWorkPromotion Create(
        Work localWork,
        Work sharedWork,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(localWork);
        ArgumentNullException.ThrowIfNull(sharedWork);
        CatalogGuard.Utc(now);
        if (localWork.Scope != CatalogScope.Library ||
            sharedWork.Scope != CatalogScope.Shared ||
            localWork.Id == sharedWork.Id)
        {
            throw new ArgumentException("Catalog work promotion scope is invalid.");
        }

        return new CatalogWorkPromotion
        {
            LocalWorkId = localWork.Id,
            LocalScopeKey = localWork.ScopeKey,
            SharedWorkId = sharedWork.Id,
            SharedScopeKey = sharedWork.ScopeKey,
            CreatedAt = now,
        };
    }
}

internal sealed class CatalogEditionPromotion
{
    private CatalogEditionPromotion()
    {
    }

    internal Guid LocalEditionId { get; private set; }
    internal Guid LocalScopeKey { get; private set; }
    internal Guid SharedEditionId { get; private set; }
    internal Guid SharedScopeKey { get; private set; }
    internal Guid LocalWorkId { get; private set; }
    internal Guid SharedWorkId { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }

    internal static CatalogEditionPromotion Create(
        Edition localEdition,
        Edition sharedEdition,
        CatalogWorkPromotion workPromotion,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(localEdition);
        ArgumentNullException.ThrowIfNull(sharedEdition);
        ArgumentNullException.ThrowIfNull(workPromotion);
        CatalogGuard.Utc(now);
        if (localEdition.Scope != CatalogScope.Library ||
            sharedEdition.Scope != CatalogScope.Shared ||
            localEdition.WorkId != workPromotion.LocalWorkId ||
            sharedEdition.WorkId != workPromotion.SharedWorkId ||
            localEdition.Id == sharedEdition.Id)
        {
            throw new ArgumentException("Catalog edition promotion scope is invalid.");
        }

        return new CatalogEditionPromotion
        {
            LocalEditionId = localEdition.Id,
            LocalScopeKey = localEdition.ScopeKey,
            SharedEditionId = sharedEdition.Id,
            SharedScopeKey = sharedEdition.ScopeKey,
            LocalWorkId = workPromotion.LocalWorkId,
            SharedWorkId = workPromotion.SharedWorkId,
            CreatedAt = now,
        };
    }
}
