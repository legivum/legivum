using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogPublisherNameStore(
    LegivumDbContext database,
    TimeProvider timeProvider) : ICatalogPublisherNameStore
{
    public async Task<IReadOnlyList<CatalogPublisherName>> ListAsync(
        Guid libraryId,
        int limit,
        CancellationToken cancellationToken) =>
        await OwnEditions(libraryId)
            .AsNoTracking()
            .Where(edition => edition.Publisher != null)
            .GroupBy(edition => edition.Publisher!)
            .Select(group => new { Name = group.Key, BookCount = group.Count() })
            .OrderBy(item => item.Name)
            .Take(limit)
            .Select(item => new CatalogPublisherName(item.Name, item.BookCount))
            .ToListAsync(cancellationToken);

    public async Task<int> RenameAsync(
        Guid libraryId,
        IReadOnlyCollection<string> names,
        string newName,
        CancellationToken cancellationToken)
    {
        string canonical = CatalogText.OptionalSingleLine(newName, 300, nameof(newName)) ??
            throw new ArgumentException("A publisher needs a name.", nameof(newName));
        string[] replaced = [.. names.Where(name => name != canonical).Distinct(StringComparer.Ordinal)];
        if (replaced.Length == 0)
        {
            return 0;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // In the order of a single book's update, binding before edition, and
        // with its new revision: a form opened before this change is refused
        // instead of bringing the old name back.
        Guid[] bindingIds = await (
            from binding in database.Set<LibraryEditionBinding>()
            join edition in OwnEditions(libraryId) on binding.EditionId equals edition.Id
            where binding.LibraryId == libraryId &&
                binding.EditionScopeKey == libraryId &&
                edition.Publisher != null &&
                replaced.Contains(edition.Publisher)
            orderby binding.Id
            select binding.Id)
            .ToArrayAsync(cancellationToken);
        await database.Set<LibraryEditionBinding>()
            .Where(binding => bindingIds.Contains(binding.Id))
            .ExecuteUpdateAsync(
                update => update.SetProperty(binding => binding.Revision, binding => binding.Revision + 1),
                cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        int changed = await OwnEditions(libraryId)
            .Where(edition =>
                edition.Publisher != null &&
                replaced.Contains(edition.Publisher) &&
                database.Set<LibraryEditionBinding>().Any(binding =>
                    bindingIds.Contains(binding.Id) && binding.EditionId == edition.Id))
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(edition => edition.Publisher, canonical)
                    .SetProperty(edition => edition.UpdatedAt, now),
                cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return changed;
    }

    private IQueryable<Edition> OwnEditions(Guid libraryId) =>
        database.Set<Edition>().Where(edition =>
            edition.ScopeKey == libraryId &&
            edition.Scope == CatalogScope.Library);
}
