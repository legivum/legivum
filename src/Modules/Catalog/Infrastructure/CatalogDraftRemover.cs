using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogDraftRemover(LegivumDbContext database) : ICatalogDraftRemover
{
    public async Task<IReadOnlyDictionary<Guid, CatalogDraftUse>> InspectAsync(
        Guid libraryId,
        IReadOnlyCollection<CatalogAddedDraft> drafts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        Guid[] entryIds = [.. drafts.Select(draft => draft.CatalogEntryId)];
        Guid[] editionIds = [.. drafts.Select(draft => draft.EditionId)];
        Guid[] workIds = [.. drafts.Select(draft => draft.WorkId)];
        var found = await (
            from binding in database.Set<LibraryEditionBinding>().AsNoTracking()
            join edition in database.Set<Edition>().AsNoTracking() on binding.EditionId equals edition.Id
            join work in database.Set<Work>().AsNoTracking() on edition.WorkId equals work.Id
            where binding.LibraryId == libraryId && entryIds.Contains(binding.Id)
            select new
            {
                binding.Id,
                binding.EditionId,
                edition.WorkId,
                binding.Revision,
                HasLaterTimes = edition.UpdatedAt != edition.CreatedAt ||
                    work.UpdatedAt != work.CreatedAt,
            })
            .ToDictionaryAsync(row => row.Id, cancellationToken);
        HashSet<Guid> usedWorks = await database.Set<Edition>()
            .AsNoTracking()
            .Where(edition => workIds.Contains(edition.WorkId) && !editionIds.Contains(edition.Id))
            .Select(edition => edition.WorkId)
            .Union(database.Set<CatalogWorkPromotion>()
                .Where(promotion => workIds.Contains(promotion.LocalWorkId))
                .Select(promotion => promotion.LocalWorkId))
            .ToHashSetAsync(cancellationToken);
        HashSet<Guid> usedEditions = await database.Set<LibraryEditionBinding>()
            .AsNoTracking()
            .Where(binding => editionIds.Contains(binding.EditionId) && !entryIds.Contains(binding.Id))
            .Select(binding => binding.EditionId)
            .ToHashSetAsync(cancellationToken);
        return drafts.ToDictionary(
            draft => draft.CatalogEntryId,
            draft => !found.TryGetValue(draft.CatalogEntryId, out var row)
                ? CatalogDraftUse.Missing
                : row.EditionId != draft.EditionId || row.WorkId != draft.WorkId ||
                    usedWorks.Contains(draft.WorkId) || usedEditions.Contains(draft.EditionId)
                    ? CatalogDraftUse.InUse
                    // Every edit of a book advances its entry, also one of its authors.
                    : row.Revision != draft.Revision || draft.Revision == 1 && row.HasLaterTimes
                        ? CatalogDraftUse.Edited : CatalogDraftUse.Unchanged);
    }

    public async Task<bool> RemoveAsync(
        Guid libraryId,
        IReadOnlyCollection<CatalogAddedDraft> drafts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Books must be removed in a transaction.");
        }
        Guid[] editionIds = [.. drafts.Select(draft => draft.EditionId)];
        Guid[] workIds = [.. drafts.Select(draft => draft.WorkId)];
        Guid[] editedEditionIds =
            [.. drafts.Where(draft => draft.Revision > 1).Select(draft => draft.EditionId)];
        Guid[] editedWorkIds = [.. drafts.Where(draft => draft.Revision > 1).Select(draft => draft.WorkId)];
        // Every book has records of its own for its authors and translators.
        Guid[] contributorIds = await database.Set<WorkContribution>()
            .Where(author => workIds.Contains(author.WorkId) && author.ScopeKey == libraryId)
            .Select(author => author.ContributorId)
            .Union(database.Set<EditionContribution>()
                .Where(other => editionIds.Contains(other.EditionId) && other.ScopeKey == libraryId)
                .Select(other => other.ContributorId))
            .ToArrayAsync(cancellationToken);

        // The conditions are checked again by the statement that removes: an
        // edit that was faster keeps its book and stops everything.
        RecordRevision[] entries =
            [.. drafts.Select(draft => new RecordRevision(draft.CatalogEntryId, draft.Revision))];
        if (!await entries.DeleteAsync(
            (revision, ids) => database.Set<LibraryEditionBinding>().Where(binding =>
                binding.LibraryId == libraryId &&
                binding.EditionScopeKey == libraryId &&
                binding.Revision == revision &&
                ids.Contains(binding.Id)),
            cancellationToken))
        {
            return false;
        }
        int editions = await database.Set<Edition>()
            .Where(edition =>
                edition.ScopeKey == libraryId &&
                (edition.UpdatedAt == edition.CreatedAt || editedEditionIds.Contains(edition.Id)) &&
                editionIds.Contains(edition.Id))
            .ExecuteDeleteAsync(cancellationToken);
        if (editions != editionIds.Length)
        {
            return false;
        }
        int works = await database.Set<Work>()
            .Where(work =>
                work.ScopeKey == libraryId &&
                (work.UpdatedAt == work.CreatedAt || editedWorkIds.Contains(work.Id)) &&
                workIds.Contains(work.Id))
            .ExecuteDeleteAsync(cancellationToken);
        if (works != workIds.Length)
        {
            return false;
        }
        await UnusedNames(libraryId)
            .Where(contributor => contributorIds.Contains(contributor.Id))
            .ExecuteDeleteAsync(cancellationToken);
        return true;
    }

    public Task RemoveUnusedNamesAsync(Guid libraryId, CancellationToken cancellationToken) =>
        UnusedNames(libraryId).ExecuteDeleteAsync(cancellationToken);

    private IQueryable<Contributor> UnusedNames(Guid libraryId) =>
        database.Set<Contributor>().Where(contributor =>
            contributor.ScopeKey == libraryId &&
            !database.Set<WorkContribution>().Any(author => author.ContributorId == contributor.Id) &&
            !database.Set<EditionContribution>().Any(other => other.ContributorId == contributor.Id));
}
