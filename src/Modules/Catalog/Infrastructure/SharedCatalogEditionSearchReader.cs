using System.Collections.Immutable;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class SharedCatalogEditionSearchReader(LegivumDbContext database)
    : ISharedCatalogEditionSearchReader
{
    public async Task<IReadOnlyList<SharedCatalogEditionSearchItem>> SearchAsync(
        SharedCatalogEditionSearchQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        List<SharedCatalogSearchCandidate> candidates =
            await CreateCandidateQuery(database, query).ToListAsync(cancellationToken);
        if (candidates.Count == 0)
        {
            return [];
        }

        Guid[] editionIds = [.. candidates.Select(candidate => candidate.EditionId)];
        Guid[] workIds = [.. candidates.Select(candidate => candidate.WorkId).Distinct()];
        List<SharedCatalogContributorRow> authors = await (
            from contribution in database.Set<WorkContribution>().AsNoTracking()
            where workIds.Contains(contribution.WorkId) &&
                contribution.ScopeKey == Guid.Empty &&
                contribution.Role == ContributionRole.Author
            orderby contribution.WorkId, contribution.Position
            select new SharedCatalogContributorRow(
                contribution.WorkId,
                contribution.CreditedAs,
                contribution.Position))
            .ToListAsync(cancellationToken);
        List<SharedCatalogContributorRow> translators = await (
            from contribution in database.Set<EditionContribution>().AsNoTracking()
            where editionIds.Contains(contribution.EditionId) &&
                contribution.ScopeKey == Guid.Empty &&
                contribution.Role == ContributionRole.Translator
            orderby contribution.EditionId, contribution.Position
            select new SharedCatalogContributorRow(
                contribution.EditionId,
                contribution.CreditedAs,
                contribution.Position))
            .ToListAsync(cancellationToken);

        return Assemble(candidates, authors, translators);
    }

    internal static IQueryable<SharedCatalogSearchCandidate> CreateCandidateQuery(
        LegivumDbContext database,
        SharedCatalogEditionSearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(query);

        IQueryable<Edition> sharedEditions = database.Set<Edition>()
            .AsNoTracking()
            .Where(edition => edition.Scope == CatalogScope.Shared);
        IQueryable<Edition> matches = query.Kind == SharedCatalogSearchKind.Isbn
            ? from edition in sharedEditions
              join identifier in database.Set<EditionIdentifier>().AsNoTracking()
                  on new { EditionId = edition.Id, edition.ScopeKey }
                  equals new { identifier.EditionId, identifier.ScopeKey }
              where identifier.Value == query.Value
              select edition
            : sharedEditions.Where(edition =>
                EF.Functions.Like(
                    EF.Property<string>(edition, "SearchTitle"),
                    EscapeLikePattern(query.Value.ToLowerInvariant()) + "%",
                    "\\"));

        return matches
            .OrderBy(edition => edition.PrintedTitle)
            .ThenBy(edition => edition.Id)
            .Select(edition => new SharedCatalogSearchCandidate(
                edition.Id,
                edition.WorkId,
                database.Set<CatalogEditionPromotion>()
                    .AsNoTracking()
                    .Where(promotion => promotion.SharedEditionId == edition.Id)
                    .Select(promotion => (Guid?)promotion.LocalWorkId)
                    .FirstOrDefault() ?? edition.WorkId,
                edition.PrintedTitle,
                edition.Subtitle,
                database.Set<EditionIdentifier>()
                    .AsNoTracking()
                    .Where(identifier =>
                        identifier.EditionId == edition.Id &&
                        identifier.ScopeKey == edition.ScopeKey)
                    .OrderByDescending(identifier =>
                        identifier.Type == EditionIdentifierType.Isbn13)
                    .ThenBy(identifier => identifier.Value)
                    .Select(identifier => identifier.Value)
                    .FirstOrDefault(),
                edition.Format))
            .Take(query.Limit);
    }

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    internal static IReadOnlyList<SharedCatalogEditionSearchItem> Assemble(
        IReadOnlyCollection<SharedCatalogSearchCandidate> candidates,
        IReadOnlyCollection<SharedCatalogContributorRow> authors,
        IReadOnlyCollection<SharedCatalogContributorRow> translators)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(authors);
        ArgumentNullException.ThrowIfNull(translators);
        ILookup<Guid, SharedCatalogContributorRow> authorsByWork =
            authors.ToLookup(row => row.ParentId);
        ILookup<Guid, SharedCatalogContributorRow> translatorsByEdition =
            translators.ToLookup(row => row.ParentId);

        return [.. candidates.Select(candidate =>
            new SharedCatalogEditionSearchItem(
                candidate.EditionId,
                candidate.ReadingWorkId,
                candidate.Title,
                candidate.Subtitle,
                candidate.Isbn,
                candidate.Format,
                ContributorNames(authorsByWork[candidate.WorkId]),
                ContributorNames(translatorsByEdition[candidate.EditionId])))];
    }

    private static ImmutableArray<string> ContributorNames(
        IEnumerable<SharedCatalogContributorRow> rows) =>
        [.. rows.OrderBy(row => row.Position).Select(row => row.CreditedAs)];

}

internal sealed record SharedCatalogSearchCandidate(
    Guid EditionId,
    Guid WorkId,
    Guid ReadingWorkId,
    string Title,
    string? Subtitle,
    string? Isbn,
    string Format);

internal sealed record SharedCatalogContributorRow(
    Guid ParentId,
    string CreditedAs,
    int Position);
