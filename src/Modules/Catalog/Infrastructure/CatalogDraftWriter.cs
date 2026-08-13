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
            draft.PublicationYear,
            draft.EditionNumber,
            draft.EditionStatement);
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
        AddAuthors(
            draft.Authors,
            ownership,
            work,
            now,
            contributors,
            workContributions);
        AddTranslators(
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

    private static void AddAuthors(
        System.Collections.Immutable.ImmutableArray<string> names,
        CatalogOwnership ownership,
        Work work,
        DateTimeOffset now,
        List<Contributor> contributors,
        List<WorkContribution> contributions)
    {
        for (int position = 0; position < names.Length; position++)
        {
            Contributor contributor = Contributor.Create(
                ownership,
                names[position],
                now);
            contributors.Add(contributor);
            contributions.Add(WorkContribution.CreateAuthor(
                work.Id,
                contributor.Id,
                work.ScopeKey,
                names[position],
                position));
        }
    }

    private static void AddTranslators(
        System.Collections.Immutable.ImmutableArray<string> names,
        CatalogOwnership ownership,
        Edition edition,
        DateTimeOffset now,
        List<Contributor> contributors,
        List<EditionContribution> contributions)
    {
        for (int position = 0; position < names.Length; position++)
        {
            Contributor contributor = Contributor.Create(
                ownership,
                names[position],
                now);
            contributors.Add(contributor);
            contributions.Add(EditionContribution.CreateTranslator(
                edition.Id,
                contributor.Id,
                edition.ScopeKey,
                names[position],
                position));
        }
    }
}
