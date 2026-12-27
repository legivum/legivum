using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;

namespace Legivum.Modules.Catalog.Infrastructure;

internal sealed class CatalogDraftWriter(
    LegivumDbContext database,
    TimeProvider timeProvider) : ICatalogDraftWriter
{
    public CatalogDraftReference StageManualDraft(ManualCatalogDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        EditionFormat format = MapFormat(draft.Format);

        DateTimeOffset now = timeProvider.GetUtcNow();
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(draft.LibraryId);
        Work work = Work.Create(
            ownership,
            draft.Title,
            draft.TitleLanguage,
            now);
        work.AddOptionalOriginalTitle(
            draft.OriginalTitle,
            draft.OriginalTitleLanguage);

        Edition edition = Edition.Create(
            work.Id,
            ownership,
            draft.Title,
            format,
            draft.PageCount,
            draft.DurationSeconds,
            now,
            draft.Subtitle,
            draft.EditionLanguage,
            draft.Publisher,
            draft.PublicationPlace,
            draft.PublicationYear,
            draft.EditionNumber,
            draft.EditionStatement,
            draft.SeriesAndSize);
        EditionIdentifier? identifier = EditionIdentifier.CreateOptionalIsbn(
            edition.Id,
            edition.ScopeKey,
            draft.Isbn);
        LibraryEditionBinding binding = LibraryEditionBinding.Create(
            draft.LibraryId,
            edition,
            now);

        var contributors = new List<Contributor>(
            draft.Authors.Length + draft.Translators.Length);
        var workContributions = new List<WorkContribution>(draft.Authors.Length);
        var editionContributions = new List<EditionContribution>(draft.Translators.Length);
        CatalogContributorGraphFactory.AddAuthors(
            draft.Authors,
            ownership,
            work,
            now,
            contributors,
            workContributions);
        CatalogContributorGraphFactory.AddTranslators(
            draft.Translators,
            ownership,
            edition,
            now,
            contributors,
            editionContributions);

        var entries = new List<object>(
            3 + contributors.Count + workContributions.Count +
            editionContributions.Count + (identifier is null ? 0 : 1))
        {
            work,
            edition,
            binding,
        };
        entries.AddRange(contributors);
        entries.AddRange(workContributions);
        entries.AddRange(editionContributions);
        if (identifier is not null)
        {
            entries.Add(identifier);
        }
        database.AddRange(entries);

        return new CatalogDraftReference(
            new CatalogLibraryEditionId(binding.Id),
            new CatalogEditionId(edition.Id),
            new CatalogWorkId(work.Id));
    }

    private static EditionFormat MapFormat(CatalogEditionFormat format) =>
        format switch
        {
            CatalogEditionFormat.Print => EditionFormat.Print,
            CatalogEditionFormat.EBook => EditionFormat.EBook,
            CatalogEditionFormat.Audiobook => EditionFormat.Audiobook,
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };

}
