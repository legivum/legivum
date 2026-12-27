using System.Data;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogPromotionService(
    LegivumDbContext database,
    TimeProvider timeProvider) : ICatalogPromotionService
{
    private const int MaximumAttempts = 4;

    public async Task<CatalogPromotionResult> PromoteAsync(
        CatalogPromotionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SourceLibraryId == Guid.Empty ||
            request.SourceCatalogEntryId.Value == Guid.Empty)
        {
            throw new ArgumentException("Catalog promotion source is invalid.", nameof(request));
        }

        for (int attempt = 1; attempt <= MaximumAttempts; attempt++)
        {
            await using var transaction = await database.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);
            try
            {
                CatalogPromotionResult result = await PromoteOnceAsync(request, cancellationToken);
                if (result.Status is CatalogPromotionStatus.SourceNotFound or CatalogPromotionStatus.SourceNotLocal)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return result;
                }

                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return result;
            }
            catch (Exception exception) when (attempt < MaximumAttempts && IsPromotionRace(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                DetachPendingPromotionGraph();
            }
        }

        throw new InvalidOperationException("Catalog promotion retry budget was exhausted.");
    }

    private async Task<CatalogPromotionResult> PromoteOnceAsync(
        CatalogPromotionRequest request,
        CancellationToken cancellationToken)
    {
        Edition? localEdition = await (
            from binding in database.Set<LibraryEditionBinding>().AsNoTracking()
            join edition in database.Set<Edition>().AsNoTracking()
                on new { binding.EditionId, ScopeKey = binding.EditionScopeKey }
                equals new { EditionId = edition.Id, ScopeKey = edition.ScopeKey }
            where binding.Id == request.SourceCatalogEntryId.Value &&
                  binding.LibraryId == request.SourceLibraryId
            select edition)
            .SingleOrDefaultAsync(cancellationToken);
        if (localEdition is null)
        {
            return new CatalogPromotionResult(CatalogPromotionStatus.SourceNotFound, null, null);
        }
        if (localEdition.Scope != CatalogScope.Library ||
            localEdition.ScopeKey != request.SourceLibraryId)
        {
            return new CatalogPromotionResult(CatalogPromotionStatus.SourceNotLocal, null, null);
        }

        CatalogEditionPromotion? existingEditionPromotion = await database
            .Set<CatalogEditionPromotion>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                value => value.LocalEditionId == localEdition.Id,
                cancellationToken);
        if (existingEditionPromotion is not null)
        {
            return Existing(existingEditionPromotion);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        CatalogWorkPromotion? workPromotion = await database
            .Set<CatalogWorkPromotion>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                value => value.LocalWorkId == localEdition.WorkId,
                cancellationToken);
        Work sharedWork;
        if (workPromotion is null)
        {
            (sharedWork, workPromotion) = await StageSharedWorkAsync(
                localEdition.WorkId,
                localEdition.ScopeKey,
                now,
                cancellationToken);
        }
        else
        {
            sharedWork = await database.Set<Work>().AsNoTracking().SingleAsync(
                value => value.Id == workPromotion.SharedWorkId &&
                         value.ScopeKey == Guid.Empty,
                cancellationToken);
        }

        Edition sharedEdition = Edition.Create(
            sharedWork.Id,
            CatalogOwnership.Shared,
            localEdition.PrintedTitle,
            ParseFormat(localEdition.Format),
            localEdition.PageCount,
            localEdition.DurationSeconds,
            now,
            localEdition.Subtitle,
            localEdition.Language,
            localEdition.Publisher,
            localEdition.PublicationPlace,
            localEdition.PublicationYear,
            localEdition.EditionNumber,
            localEdition.EditionStatement,
            localEdition.SeriesAndSize);
        database.Add(sharedEdition);

        EditionIdentifier[] identifiers = await database.Set<EditionIdentifier>()
            .AsNoTracking()
            .Where(value => value.EditionId == localEdition.Id)
            .ToArrayAsync(cancellationToken);
        foreach (EditionIdentifier identifier in identifiers)
        {
            database.Add(EditionIdentifier.CreateIsbn(
                sharedEdition.Id,
                sharedEdition.ScopeKey,
                identifier.Value));
        }

        await StageTranslatorsAsync(localEdition.Id, sharedEdition, now, cancellationToken);
        database.Add(CatalogEditionPromotion.Create(
            localEdition,
            sharedEdition,
            workPromotion,
            now));

        return new CatalogPromotionResult(
            CatalogPromotionStatus.Promoted,
            new CatalogEditionId(sharedEdition.Id),
            new CatalogWorkId(sharedWork.Id));
    }

    private async Task<(Work SharedWork, CatalogWorkPromotion Promotion)> StageSharedWorkAsync(
        Guid localWorkId,
        Guid localScopeKey,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        Work localWork = await database.Set<Work>()
            .AsNoTracking()
            .Include(value => value.Titles)
            .SingleAsync(
                value => value.Id == localWorkId && value.ScopeKey == localScopeKey,
                cancellationToken);
        WorkTitle preferred = localWork.Titles
            .Where(value => value.Kind == WorkTitleKind.Preferred)
            .OrderBy(value => value.Position)
            .First();
        Work sharedWork = Work.Create(
            CatalogOwnership.Shared,
            preferred.Value,
            preferred.Language,
            now);
        foreach (WorkTitle title in localWork.Titles.Where(value => value.Id != preferred.Id))
        {
            sharedWork.AddTitle(title.Kind, title.Value, title.Language, title.Position);
        }

        var promotion = CatalogWorkPromotion.Create(localWork, sharedWork, now);
        database.Add(sharedWork);
        database.Add(promotion);
        await StageAuthorsAsync(localWork.Id, sharedWork, now, cancellationToken);
        return (sharedWork, promotion);
    }

    private async Task StageAuthorsAsync(
        Guid localWorkId,
        Work sharedWork,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ContributionSnapshot[] authors = await (
            from contribution in database.Set<WorkContribution>().AsNoTracking()
            join name in database.Set<ContributorName>().AsNoTracking()
                on contribution.ContributorId equals name.ContributorId
            where contribution.WorkId == localWorkId && name.IsPreferred
            orderby contribution.Position
            select new ContributionSnapshot(contribution.CreditedAs, name.DisplayName, contribution.Position))
            .ToArrayAsync(cancellationToken);
        foreach (ContributionSnapshot author in authors)
        {
            Contributor sharedContributor = Contributor.Create(
                CatalogOwnership.Shared,
                author.DisplayName,
                now);
            database.Add(sharedContributor);
            database.Add(WorkContribution.CreateAuthor(
                sharedWork.Id,
                sharedContributor.Id,
                sharedWork.ScopeKey,
                author.CreditedAs,
                author.Position));
        }
    }

    private async Task StageTranslatorsAsync(
        Guid localEditionId,
        Edition sharedEdition,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ContributionSnapshot[] translators = await (
            from contribution in database.Set<EditionContribution>().AsNoTracking()
            join name in database.Set<ContributorName>().AsNoTracking()
                on contribution.ContributorId equals name.ContributorId
            where contribution.EditionId == localEditionId && name.IsPreferred
            orderby contribution.Position
            select new ContributionSnapshot(contribution.CreditedAs, name.DisplayName, contribution.Position))
            .ToArrayAsync(cancellationToken);
        foreach (ContributionSnapshot translator in translators)
        {
            Contributor sharedContributor = Contributor.Create(
                CatalogOwnership.Shared,
                translator.DisplayName,
                now);
            database.Add(sharedContributor);
            database.Add(EditionContribution.CreateTranslator(
                sharedEdition.Id,
                sharedContributor.Id,
                sharedEdition.ScopeKey,
                translator.CreditedAs,
                translator.Position));
        }
    }

    private static CatalogPromotionResult Existing(CatalogEditionPromotion promotion) =>
        new(
            CatalogPromotionStatus.AlreadyPromoted,
            new CatalogEditionId(promotion.SharedEditionId),
            new CatalogWorkId(promotion.SharedWorkId));

    private static EditionFormat ParseFormat(string format) =>
        Enum.TryParse(format, out EditionFormat value) && Enum.IsDefined(value)
            ? value
            : throw new InvalidOperationException("Catalog edition format is invalid.");

    private static bool IsPromotionRace(Exception exception)
    {
        PostgresException? postgres = null;
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException candidate)
            {
                postgres = candidate;
                break;
            }
        }
        return postgres is not null &&
            (postgres.SqlState == PostgresErrorCodes.SerializationFailure ||
             postgres.SqlState == PostgresErrorCodes.DeadlockDetected ||
             (postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
              postgres.ConstraintName is "pk_work_promotions" or
                  "pk_edition_promotions" or
                  "ux_work_promotions_shared_work" or
                  "ux_edition_promotions_shared_edition"));
    }

    private void DetachPendingPromotionGraph()
    {
        foreach (var entry in database.ChangeTracker.Entries().Where(value => value.State == EntityState.Added))
        {
            entry.State = EntityState.Detached;
        }
    }

    private sealed record ContributionSnapshot(string CreditedAs, string DisplayName, int Position);
}
