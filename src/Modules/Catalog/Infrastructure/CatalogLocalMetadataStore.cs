using System.Collections.Immutable;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogLocalMetadataStore(
    LegivumDbContext database,
    TimeProvider timeProvider) : ICatalogLocalMetadataStore
{
    public async Task<CatalogLocalMetadata?> ReadAsync(
        CatalogLocalMetadataQuery query,
        CancellationToken cancellationToken)
    {
        if (query.LibraryId == Guid.Empty || query.CatalogEntryId.Value == Guid.Empty)
        {
            throw new ArgumentException("Catalog metadata identity is invalid.", nameof(query));
        }

        LocalMetadataHeader? header = await ReadHeader(query)
            .SingleOrDefaultAsync(cancellationToken);
        if (header is null)
        {
            return null;
        }

        WorkTitle[] titles = await database.Set<WorkTitle>()
            .AsNoTracking()
            .Where(title => title.WorkId == header.WorkId)
            .OrderBy(title => title.Position)
            .ToArrayAsync(cancellationToken);
        string? isbn = await database.Set<EditionIdentifier>()
            .AsNoTracking()
            .Where(identifier => identifier.EditionId == header.EditionId)
            .OrderBy(identifier => identifier.Type)
            .Select(identifier => identifier.Value)
            .FirstOrDefaultAsync(cancellationToken);
        ImmutableArray<string> authors = await ReadAuthorsAsync(
            header.WorkId,
            cancellationToken);
        ImmutableArray<string> translators = await ReadTranslatorsAsync(
            header.EditionId,
            cancellationToken);

        WorkTitle preferred = titles.Single(title =>
            title.Kind == WorkTitleKind.Preferred && title.Position == 0);
        WorkTitle? original = titles.SingleOrDefault(title =>
            title.Kind == WorkTitleKind.Original);
        return new CatalogLocalMetadata(
            query.CatalogEntryId,
            new CatalogEditionId(header.EditionId),
            new CatalogWorkId(header.WorkId),
            header.Revision,
            header.PrintedTitle,
            preferred.Language,
            original?.Value,
            original?.Language,
            header.Subtitle,
            header.EditionLanguage,
            header.Publisher,
            header.PublicationPlace,
            header.PublicationYear,
            header.EditionNumber,
            header.EditionStatement,
            isbn,
            header.PageCount,
            header.DurationSeconds,
            authors,
            translators,
            MapFormat(header.Format),
            CatalogSeriesAndSize.Create(
                header.SeriesTitle,
                header.SeriesNumber,
                header.HeightMillimetres));
    }

    public async Task<CatalogLocalMetadataUpdateResult> UpdateAsync(
        CatalogLocalMetadataUpdate update,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(update.Draft);
        if (update.CatalogEntryId.Value == Guid.Empty ||
            update.ExpectedRevision <= 0)
        {
            throw new ArgumentException("Catalog metadata update is invalid.", nameof(update));
        }

        await using var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken);
        LibraryEditionBinding? binding = await database.Set<LibraryEditionBinding>()
            .FromSqlInterpolated($$"""
                SELECT *
                FROM catalog.library_editions
                WHERE id = {{update.CatalogEntryId.Value}}
                  AND library_id = {{update.Draft.LibraryId}}
                  AND edition_scope_key = {{update.Draft.LibraryId}}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (binding is null)
        {
            return new(CatalogLocalMetadataUpdateStatus.NotFound, null);
        }
        if (!string.Equals(
                binding.EditionFormat,
                update.Draft.Format.ToString(),
                StringComparison.Ordinal))
        {
            return new(CatalogLocalMetadataUpdateStatus.FormatConflict, binding.Revision);
        }
        if (!binding.TryAdvanceRevision(update.ExpectedRevision))
        {
            return new(CatalogLocalMetadataUpdateStatus.RevisionConflict, binding.Revision);
        }

        Edition edition = await database.Set<Edition>().SingleAsync(
            candidate =>
                candidate.Id == binding.EditionId &&
                candidate.ScopeKey == update.Draft.LibraryId,
            cancellationToken);
        Work work = await database.Set<Work>().SingleAsync(
            candidate =>
                candidate.Id == edition.WorkId &&
                candidate.ScopeKey == update.Draft.LibraryId,
            cancellationToken);
        await database.Set<WorkTitle>()
            .Where(title => title.WorkId == work.Id)
            .LoadAsync(cancellationToken);

        DateTimeOffset now = timeProvider.GetUtcNow();
        work.UpdateTitles(
            update.Draft.Title,
            update.Draft.TitleLanguage,
            update.Draft.OriginalTitle,
            update.Draft.OriginalTitleLanguage,
            now);
        edition.UpdateMetadata(
            update.Draft.Title,
            update.Draft.Subtitle,
            update.Draft.EditionLanguage,
            update.Draft.Publisher,
            update.Draft.PublicationPlace,
            update.Draft.PublicationYear,
            update.Draft.EditionNumber,
            update.Draft.EditionStatement,
            update.Draft.PageCount,
            update.Draft.DurationSeconds,
            update.Draft.SeriesAndSize,
            now);
        await ReplaceIsbnAsync(edition, update.Draft.Isbn, cancellationToken);
        await ReplaceContributorsAsync(work, edition, update.Draft, now, cancellationToken);

        await database.SaveChangesAsync(cancellationToken);
        CatalogLocalMetadata updated = await ReadAsync(
            new CatalogLocalMetadataQuery(update.Draft.LibraryId, update.CatalogEntryId),
            cancellationToken)
            ?? throw new InvalidOperationException("Updated catalog metadata could not be read.");
        await transaction.CommitAsync(cancellationToken);
        return new(CatalogLocalMetadataUpdateStatus.Updated, binding.Revision, updated);
    }

    private IQueryable<LocalMetadataHeader> ReadHeader(CatalogLocalMetadataQuery query) =>
        from binding in database.Set<LibraryEditionBinding>().AsNoTracking()
        join edition in database.Set<Edition>().AsNoTracking()
            on new { Id = binding.EditionId, ScopeKey = binding.EditionScopeKey }
            equals new { edition.Id, edition.ScopeKey }
        where binding.Id == query.CatalogEntryId.Value &&
              binding.LibraryId == query.LibraryId &&
              binding.EditionScopeKey == query.LibraryId &&
              edition.Scope == CatalogScope.Library
        select new LocalMetadataHeader(
            edition.Id,
            edition.WorkId,
            binding.Revision,
            edition.PrintedTitle,
            edition.Subtitle,
            edition.Language,
            edition.Publisher,
            edition.PublicationPlace,
            edition.PublicationYear,
            edition.EditionNumber,
            edition.EditionStatement,
            edition.PageCount,
            edition.DurationSeconds,
            edition.Format,
            edition.SeriesTitle,
            edition.SeriesNumber,
            edition.HeightMillimetres);

    private async Task<ImmutableArray<string>> ReadAuthorsAsync(
        Guid workId,
        CancellationToken cancellationToken) =>
        [.. await database.Set<WorkContribution>()
            .AsNoTracking()
            .Where(contribution => contribution.WorkId == workId)
            .OrderBy(contribution => contribution.Position)
            .Select(contribution => contribution.CreditedAs)
            .ToArrayAsync(cancellationToken)];

    private async Task<ImmutableArray<string>> ReadTranslatorsAsync(
        Guid editionId,
        CancellationToken cancellationToken) =>
        [.. await database.Set<EditionContribution>()
            .AsNoTracking()
            .Where(contribution => contribution.EditionId == editionId)
            .OrderBy(contribution => contribution.Position)
            .Select(contribution => contribution.CreditedAs)
            .ToArrayAsync(cancellationToken)];

    private async Task ReplaceIsbnAsync(
        Edition edition,
        string? isbn,
        CancellationToken cancellationToken)
    {
        EditionIdentifier[] existing = await database.Set<EditionIdentifier>()
            .Where(identifier => identifier.EditionId == edition.Id)
            .ToArrayAsync(cancellationToken);
        database.RemoveRange(existing);
        EditionIdentifier? replacement = EditionIdentifier.CreateOptionalIsbn(
            edition.Id,
            edition.ScopeKey,
            isbn);
        if (replacement is not null)
        {
            database.Add(replacement);
        }
    }

    private async Task ReplaceContributorsAsync(
        Work work,
        Edition edition,
        ManualCatalogDraft draft,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        WorkContribution[] oldAuthors = await database.Set<WorkContribution>()
            .Where(contribution => contribution.WorkId == work.Id)
            .ToArrayAsync(cancellationToken);
        EditionContribution[] oldTranslators = await database.Set<EditionContribution>()
            .Where(contribution => contribution.EditionId == edition.Id)
            .ToArrayAsync(cancellationToken);
        Guid[] oldContributorIds =
        [
            .. oldAuthors.Select(contribution => contribution.ContributorId)
                .Concat(oldTranslators.Select(contribution => contribution.ContributorId))
                .Distinct(),
        ];
        Contributor[] oldContributors = oldContributorIds.Length == 0
            ? []
            : await database.Set<Contributor>()
                .Where(contributor => oldContributorIds.Contains(contributor.Id))
                .ToArrayAsync(cancellationToken);
        database.RemoveRange(oldAuthors);
        database.RemoveRange(oldTranslators);
        database.RemoveRange(oldContributors);

        CatalogOwnership ownership = CatalogOwnership.ForLibrary(draft.LibraryId);
        var contributors = new List<Contributor>(
            draft.Authors.Length + draft.Translators.Length);
        var authors = new List<WorkContribution>(draft.Authors.Length);
        var translators = new List<EditionContribution>(draft.Translators.Length);
        CatalogContributorGraphFactory.AddAuthors(
            draft.Authors,
            ownership,
            work,
            now,
            contributors,
            authors);
        CatalogContributorGraphFactory.AddTranslators(
            draft.Translators,
            ownership,
            edition,
            now,
            contributors,
            translators);
        database.AddRange(contributors);
        database.AddRange(authors);
        database.AddRange(translators);
    }

    private static CatalogEditionFormat MapFormat(string format) =>
        format switch
        {
            nameof(EditionFormat.Print) => CatalogEditionFormat.Print,
            nameof(EditionFormat.EBook) => CatalogEditionFormat.EBook,
            nameof(EditionFormat.Audiobook) => CatalogEditionFormat.Audiobook,
            _ => throw new InvalidOperationException("The stored edition format is invalid."),
        };

    private sealed record LocalMetadataHeader(
        Guid EditionId,
        Guid WorkId,
        long Revision,
        string PrintedTitle,
        string? Subtitle,
        string? EditionLanguage,
        string? Publisher,
        string? PublicationPlace,
        int? PublicationYear,
        int? EditionNumber,
        string? EditionStatement,
        int? PageCount,
        int? DurationSeconds,
        string Format,
        string? SeriesTitle,
        string? SeriesNumber,
        int? HeightMillimetres);
}
