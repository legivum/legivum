using System.Collections.Immutable;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Legivum.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Catalog.UnitTests;

public sealed class CatalogDraftWriterTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StageManualDraft_TracksTheCompleteCanonicalLibraryOwnedGraph()
    {
        using LegivumDbContext database = CreateDatabase();
        var writer = new CatalogDraftWriter(database, new FixedTimeProvider(Now));
        Guid libraryId = Guid.CreateVersion7();
        ManualCatalogDraft draft = ManualCatalogDraft.Create(
            libraryId,
            "  Devlet  ",
            "TR-latn-tr",
            "  Politeia  ",
            "EL",
            "  Bir siyaset klasiği  ",
            "TR",
            "  Örnek Yayınları  ",
            "  İstanbul  ",
            2024,
            2,
            "  Gözden geçirilmiş baskı  ",
            "978-0-306-40615-7",
            480,
            null,
            ["  Platon  ", "  Plato  "],
            ["  Çevirmen Bir  ", "Çevirmen İki"],
            CatalogEditionFormat.EBook);

        CatalogDraftReference result = writer.StageManualDraft(draft);

        Work work = Assert.Single(database.ChangeTracker.Entries<Work>()).Entity;
        Edition edition = Assert.Single(database.ChangeTracker.Entries<Edition>()).Entity;
        LibraryEditionBinding binding = Assert.Single(
            database.ChangeTracker.Entries<LibraryEditionBinding>()).Entity;
        Contributor[] contributors = database.ChangeTracker.Entries<Contributor>()
            .Select(entry => entry.Entity)
            .ToArray();
        WorkContribution[] authors = database.ChangeTracker.Entries<WorkContribution>()
            .Select(entry => entry.Entity)
            .OrderBy(value => value.Position)
            .ToArray();
        EditionContribution[] translators = database.ChangeTracker
            .Entries<EditionContribution>()
            .Select(entry => entry.Entity)
            .OrderBy(value => value.Position)
            .ToArray();

        Assert.All(database.ChangeTracker.Entries(), entry =>
            Assert.Equal(EntityState.Added, entry.State));
        Assert.Equal(18, database.ChangeTracker.Entries().Count());
        Assert.Equal(libraryId, work.OwnerLibraryId);
        Assert.Equal(CatalogScope.Library, work.Scope);
        Assert.Equal(CatalogProvenance.Manual, work.Provenance);
        Assert.Collection(
            work.Titles.OrderBy(value => value.Kind),
            original =>
            {
                Assert.Equal(WorkTitleKind.Preferred, original.Kind);
                Assert.Equal("Devlet", original.Value);
                Assert.Equal("tr-Latn-TR", original.Language);
            },
            preferred =>
            {
                Assert.Equal(WorkTitleKind.Original, preferred.Kind);
                Assert.Equal("Politeia", preferred.Value);
                Assert.Equal("el", preferred.Language);
            });
        Assert.Equal(work.Id, edition.WorkId);
        Assert.Equal("Devlet", edition.PrintedTitle);
        Assert.Equal("Bir siyaset klasiği", edition.Subtitle);
        Assert.Equal("tr", edition.Language);
        Assert.Equal("Örnek Yayınları", edition.Publisher);
        Assert.Equal("EBook", edition.Format);
        Assert.Equal(result.WorkId.Value, work.Id);
        Assert.Equal(result.EditionId.Value, edition.Id);
        Assert.Equal(result.CatalogEntryId.Value, binding.Id);
        Assert.Equal(libraryId, binding.LibraryId);
        Assert.Equal(edition.Id, binding.EditionId);
        Assert.Equal(4, contributors.Length);
        Assert.Equal(["Platon", "Plato"], authors.Select(value => value.CreditedAs));
        Assert.Equal([0, 1], authors.Select(value => value.Position));
        Assert.Equal(
            ["Çevirmen Bir", "Çevirmen İki"],
            translators.Select(value => value.CreditedAs));
        Assert.Equal([0, 1], translators.Select(value => value.Position));
        Assert.Equal(
            "9780306406157",
            Assert.Single(database.ChangeTracker.Entries<EditionIdentifier>())
                .Entity.Value);
        Assert.All(
            database.ChangeTracker.Entries<ContributorName>(),
            entry => Assert.True(entry.Entity.IsPreferred));
    }

    [Fact]
    public void StageManualDraft_OmitsBlankOptionalValuesAndEmptyContributors()
    {
        using LegivumDbContext database = CreateDatabase();
        var writer = new CatalogDraftWriter(database, new FixedTimeProvider(Now));

        CatalogDraftReference result = writer.StageManualDraft(MinimumDraft(
            originalTitle: "  ",
            isbn: "  "));

        Edition edition = Assert.Single(database.ChangeTracker.Entries<Edition>()).Entity;
        Work work = Assert.Single(database.ChangeTracker.Entries<Work>()).Entity;
        Assert.NotEqual(Guid.Empty, result.CatalogEntryId.Value);
        Assert.Single(work.Titles);
        Assert.Null(edition.Subtitle);
        Assert.Empty(database.ChangeTracker.Entries<Contributor>());
        Assert.Empty(database.ChangeTracker.Entries<EditionIdentifier>());
    }

    [Fact]
    public void ManualCatalogDraft_CreateReturnsAStableCanonicalFingerprintSource()
    {
        var authors = new List<string> { "  Ursula K. Le Guin  " };

        ManualCatalogDraft draft = ManualCatalogDraft.Create(
            Guid.CreateVersion7(),
            "  Mülksüzler  ",
            "TR-latn-tr",
            "  The Dispossessed  ",
            "EN-us",
            "  İki dünya arasında  ",
            "TR",
            "  Metis  ",
            "  İstanbul  ",
            2020,
            4,
            "  Dördüncü baskı  ",
            "978-0-06-105488-4",
            344,
            null,
            authors,
            null,
            CatalogEditionFormat.Print);
        authors[0] = "Changed";

        Assert.Equal("Mülksüzler", draft.Title);
        Assert.Equal("tr-Latn-TR", draft.TitleLanguage);
        Assert.Equal("The Dispossessed", draft.OriginalTitle);
        Assert.Equal("en-US", draft.OriginalTitleLanguage);
        Assert.Equal("İki dünya arasında", draft.Subtitle);
        Assert.Equal("tr", draft.EditionLanguage);
        Assert.Equal("Metis", draft.Publisher);
        Assert.Equal("Dördüncü baskı", draft.EditionStatement);
        Assert.Equal("9780061054884", draft.Isbn);
        Assert.Equal(["Ursula K. Le Guin"], draft.Authors);
        Assert.Empty(draft.Translators);
    }

    [Fact]
    public void ManualCatalogDraft_CreateRejectsInvalidInputBeforeStaging()
    {
        using LegivumDbContext database = CreateDatabase();

        Assert.Throws<ArgumentException>(() => MinimumDraft(
            authors: Enumerable.Repeat("Author", 17).ToImmutableArray()));
        Assert.Empty(database.ChangeTracker.Entries());

        Assert.Throws<ArgumentException>(() => MinimumDraft(
            originalTitle: null,
            originalTitleLanguage: "en"));
        Assert.Empty(database.ChangeTracker.Entries());

        Assert.Throws<ArgumentException>(() => MinimumDraft(isbn: " \n "));
        Assert.Empty(database.ChangeTracker.Entries());
    }

    [Fact]
    public void StageManualDraft_DefaultDeniesUnknownContractFormat()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MinimumDraft(format: (CatalogEditionFormat)999));
    }

    [Fact]
    public void AddCatalogModule_RegistersTheDraftWriterAsAScopedContract()
    {
        var services = new ServiceCollection();

        services.AddCatalogModule();

        ServiceDescriptor descriptor = Assert.Single(services, value =>
            value.ServiceType == typeof(ICatalogDraftWriter));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(CatalogDraftWriter), descriptor.ImplementationType);
    }

    private static ManualCatalogDraft MinimumDraft(
        string? originalTitle = null,
        string? originalTitleLanguage = null,
        string? isbn = null,
        ImmutableArray<string>? authors = null,
        CatalogEditionFormat format = CatalogEditionFormat.Print) =>
        ManualCatalogDraft.Create(
            Guid.CreateVersion7(),
            "Title",
            null,
            originalTitle,
            originalTitleLanguage,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            isbn,
            null,
            null,
            authors ?? [],
            [],
            format);

    private static LegivumDbContext CreateDatabase() =>
        new(
            new DbContextOptionsBuilder<LegivumDbContext>()
                .UseNpgsql("Host=localhost;Database=legivum")
                .Options,
            [new CatalogModelConfiguration()]);

    private sealed class FixedTimeProvider(DateTimeOffset value) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => value;
    }
}
