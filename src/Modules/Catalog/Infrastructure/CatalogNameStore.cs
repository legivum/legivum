using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogNameStore(
    LegivumDbContext database,
    TimeProvider timeProvider) : ICatalogNameStore
{
    public async Task<IReadOnlyList<CatalogName>> ListAsync(
        Guid libraryId,
        CatalogNameKind kind,
        int limit,
        CancellationToken cancellationToken)
    {
        IQueryable<NamedBook> named = kind == CatalogNameKind.Publisher
            ? OwnEditions(libraryId)
                .Where(edition => edition.Publisher != null)
                .Select(edition => new NamedBook { Name = edition.Publisher!, EditionId = edition.Id })
            : from author in database.Set<WorkContribution>()
              join edition in OwnEditions(libraryId) on author.WorkId equals edition.WorkId
              where author.ScopeKey == libraryId
              select new NamedBook { Name = author.CreditedAs, EditionId = edition.Id };
        return await named
            .GroupBy(book => book.Name)
            .Select(group => new
            {
                Name = group.Key,
                BookCount = group.Select(book => book.EditionId).Distinct().Count(),
            })
            .OrderBy(item => item.Name)
            .Take(limit)
            .Select(item => new CatalogName(item.Name, item.BookCount))
            .ToListAsync(cancellationToken);
    }

    public async Task<int> RenameAsync(
        Guid libraryId,
        CatalogNameKind kind,
        IReadOnlyCollection<string> names,
        string newName,
        CancellationToken cancellationToken)
    {
        string canonical = CatalogText.OptionalSingleLine(newName, 300, nameof(newName)) ??
            throw new ArgumentException("A name is needed.", nameof(newName));
        string[] replaced = [.. names.Where(name => name != canonical).Distinct(StringComparer.Ordinal)];
        if (replaced.Length == 0)
        {
            return 0;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        int changed = kind == CatalogNameKind.Publisher
            ? await RenamePublishersAsync(libraryId, replaced, canonical, cancellationToken)
            : await RenameAuthorsAsync(libraryId, replaced, canonical, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return changed;
    }

    private async Task<int> RenamePublishersAsync(
        Guid libraryId,
        string[] replaced,
        string canonical,
        CancellationToken cancellationToken)
    {
        Guid[] editionIds = await AdvanceBooksAsync(
            libraryId,
            OwnEditions(libraryId).Where(edition =>
                edition.Publisher != null && replaced.Contains(edition.Publisher)),
            cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        return await OwnEditions(libraryId)
            .Where(edition =>
                editionIds.Contains(edition.Id) &&
                edition.Publisher != null &&
                replaced.Contains(edition.Publisher))
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(edition => edition.Publisher, canonical)
                    .SetProperty(edition => edition.UpdatedAt, now),
                cancellationToken);
    }

    private async Task<int> RenameAuthorsAsync(
        Guid libraryId,
        string[] replaced,
        string canonical,
        CancellationToken cancellationToken)
    {
        Guid[] editionIds = await AdvanceBooksAsync(
            libraryId,
            OwnEditions(libraryId).Where(edition =>
                database.Set<WorkContribution>().Any(author =>
                    author.WorkId == edition.WorkId &&
                    author.ScopeKey == libraryId &&
                    replaced.Contains(author.CreditedAs))),
            cancellationToken);
        var authors = await (
            from edition in OwnEditions(libraryId)
            join author in database.Set<WorkContribution>() on edition.WorkId equals author.WorkId
            where editionIds.Contains(edition.Id) &&
                author.ScopeKey == libraryId &&
                (author.CreditedAs == canonical || replaced.Contains(author.CreditedAs))
            select new { edition.Id, author.WorkId, author.ContributorId, author.Position, author.CreditedAs })
            .ToListAsync(cancellationToken);

        // A book may credit one person under two spellings; it keeps the first.
        Guid[] extra =
        [
            .. authors
                .GroupBy(author => author.WorkId)
                .SelectMany(work => work
                    .DistinctBy(author => author.ContributorId)
                    .OrderBy(author => author.Position)
                    .Skip(1))
                .Select(author => author.ContributorId),
        ];
        Guid[] renamed =
        [
            .. authors
                .Where(author => author.CreditedAs != canonical)
                .Select(author => author.ContributorId)
                .Except(extra),
        ];
        Guid[] workIds = [.. authors.Select(author => author.WorkId).Distinct()];
        DateTimeOffset now = timeProvider.GetUtcNow();
        await database.Set<WorkContribution>()
            .Where(author => workIds.Contains(author.WorkId) && extra.Contains(author.ContributorId))
            .ExecuteDeleteAsync(cancellationToken);
        await database.Set<Contributor>()
            .Where(contributor =>
                contributor.ScopeKey == libraryId &&
                extra.Contains(contributor.Id) &&
                !database.Set<WorkContribution>().Any(author => author.ContributorId == contributor.Id) &&
                !database.Set<EditionContribution>().Any(other => other.ContributorId == contributor.Id))
            .ExecuteDeleteAsync(cancellationToken);
        await database.Set<WorkContribution>()
            .Where(author => workIds.Contains(author.WorkId) && renamed.Contains(author.ContributorId))
            .ExecuteUpdateAsync(
                update => update.SetProperty(author => author.CreditedAs, canonical),
                cancellationToken);
        // Every record has a contributor of its own, so its name follows.
        await database.Set<ContributorName>()
            .Where(name =>
                name.ScopeKey == libraryId &&
                name.IsPreferred &&
                renamed.Contains(name.ContributorId))
            .ExecuteUpdateAsync(
                update => update.SetProperty(name => name.DisplayName, canonical),
                cancellationToken);
        await database.Set<Contributor>()
            .Where(contributor => contributor.ScopeKey == libraryId && renamed.Contains(contributor.Id))
            .ExecuteUpdateAsync(
                update => update.SetProperty(contributor => contributor.UpdatedAt, now),
                cancellationToken);
        await database.Set<Work>()
            .Where(work => work.ScopeKey == libraryId && workIds.Contains(work.Id))
            .ExecuteUpdateAsync(
                update => update.SetProperty(work => work.UpdatedAt, now),
                cancellationToken);
        return authors
            .Where(author => author.CreditedAs != canonical)
            .Select(author => author.Id)
            .Distinct()
            .Count();
    }

    // In the order of a single book's update, binding before edition, and with
    // its new revision: a form opened before this change is refused instead of
    // bringing the old name back.
    private async Task<Guid[]> AdvanceBooksAsync(
        Guid libraryId,
        IQueryable<Edition> editions,
        CancellationToken cancellationToken)
    {
        var bindings = await (
            from binding in database.Set<LibraryEditionBinding>()
            join edition in editions on binding.EditionId equals edition.Id
            where binding.LibraryId == libraryId && binding.EditionScopeKey == libraryId
            orderby binding.Id
            select new { binding.Id, binding.EditionId })
            .ToArrayAsync(cancellationToken);
        Guid[] bindingIds = [.. bindings.Select(binding => binding.Id)];
        await database.Set<LibraryEditionBinding>()
            .Where(binding => bindingIds.Contains(binding.Id))
            .ExecuteUpdateAsync(
                update => update.SetProperty(binding => binding.Revision, binding => binding.Revision + 1),
                cancellationToken);
        return [.. bindings.Select(binding => binding.EditionId).Distinct()];
    }

    private IQueryable<Edition> OwnEditions(Guid libraryId) =>
        database.Set<Edition>().Where(edition =>
            edition.ScopeKey == libraryId &&
            edition.Scope == CatalogScope.Library);

    // Member-initialised, so EF Core can group after the projection.
    private sealed class NamedBook
    {
        internal required string Name { get; init; }

        internal required Guid EditionId { get; init; }
    }
}
