using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Catalog.UnitTests;

public sealed class CatalogBookProjectionReaderTests
{
    [Fact]
    public void AddCatalogModule_RegistersProjectionReaderAsScopedContract()
    {
        var services = new ServiceCollection();

        services.AddCatalogModule();

        ServiceDescriptor descriptor = Assert.Single(services, value =>
            value.ServiceType == typeof(ICatalogBookProjectionReader));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(CatalogBookProjectionReader), descriptor.ImplementationType);
    }

    [Fact]
    public void CreateQuery_UsesOneBoundedFlattenedRelationalProjection()
    {
        using LegivumDbContext database = CreateDatabase();
        Guid[] entryIds =
        [
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
        ];

        string sql = CatalogBookProjectionReader
            .CreateQuery(database, entryIds)
            .ToQueryString();

        Assert.Equal(2, Count(sql, "UNION ALL"));
        Assert.Contains("catalog.library_editions", sql, StringComparison.Ordinal);
        Assert.Contains("catalog.editions", sql, StringComparison.Ordinal);
        Assert.Contains("catalog.works", sql, StringComparison.Ordinal);
        Assert.Contains("catalog.edition_identifiers", sql, StringComparison.Ordinal);
        Assert.Contains("catalog.edition_promotions", sql, StringComparison.Ordinal);
        Assert.Contains("catalog.work_contributions", sql, StringComparison.Ordinal);
        Assert.Contains("catalog.edition_contributions", sql, StringComparison.Ordinal);
        Assert.Contains("page_count", sql, StringComparison.Ordinal);
        Assert.Contains("duration_seconds", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("catalog.contributors", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("catalog.contributor_names", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Assemble_PreservesRequestedBindingOrderAndContributorPosition()
    {
        var first = new CatalogLibraryEditionId(Guid.CreateVersion7());
        var second = new CatalogLibraryEditionId(Guid.CreateVersion7());
        var missing = new CatalogLibraryEditionId(Guid.CreateVersion7());
        var query = new CatalogProjectionQuery([second, missing, first]);
        Guid firstEditionId = Guid.CreateVersion7();
        Guid secondEditionId = Guid.CreateVersion7();
        Guid firstWorkId = Guid.CreateVersion7();
        Guid secondWorkId = Guid.CreateVersion7();
        Guid promotedEditionId = Guid.CreateVersion7();
        CatalogProjectionRow[] rows =
        [
            CatalogProjectionRow.Book(
                first.Value,
                firstEditionId,
                firstWorkId,
                "First",
                null,
                null,
                "Print",
                sharedEditionId: promotedEditionId),
            CatalogProjectionRow.Contributor(first.Value, CatalogProjectionRow.Author, "Second author", 1),
            CatalogProjectionRow.Contributor(first.Value, CatalogProjectionRow.Author, "First author", 0),
            CatalogProjectionRow.Contributor(first.Value, CatalogProjectionRow.Translator, "Translator", 0),
            CatalogProjectionRow.Book(
                second.Value,
                secondEditionId,
                secondWorkId,
                "Second",
                "Subtitle",
                "9780306406157",
                "EBook"),
        ];

        IReadOnlyList<CatalogBookProjection> result =
            CatalogBookProjectionReader.Assemble(query, rows);

        Assert.Collection(
            result,
            projection =>
            {
                Assert.Equal(second, projection.CatalogEntryId);
                Assert.Equal(secondEditionId, projection.EditionId.Value);
                Assert.Equal(secondWorkId, projection.WorkId.Value);
                Assert.Equal(CatalogEditionFormat.EBook, projection.Format);
                Assert.Equal(CatalogRecordScope.Library, projection.Scope);
                Assert.Null(projection.SharedEditionId);
                Assert.Empty(projection.Authors);
                Assert.Empty(projection.Translators);
            },
            projection =>
            {
                Assert.Equal(first, projection.CatalogEntryId);
                Assert.Equal(CatalogRecordScope.Library, projection.Scope);
                Assert.Equal(promotedEditionId, projection.SharedEditionId?.Value);
                Assert.Equal(["First author", "Second author"], projection.Authors);
                Assert.Equal(["Translator"], projection.Translators);
            });
    }

    [Fact]
    public void Assemble_CarriesTheEditionExtent()
    {
        var print = new CatalogLibraryEditionId(Guid.CreateVersion7());
        var audio = new CatalogLibraryEditionId(Guid.CreateVersion7());
        var query = new CatalogProjectionQuery([print, audio]);
        CatalogProjectionRow[] rows =
        [
            CatalogProjectionRow.Book(
                print.Value,
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                "Long novel",
                null,
                null,
                "Print",
                pageCount: 912),
            CatalogProjectionRow.Book(
                audio.Value,
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                "Recording",
                null,
                null,
                "Audiobook",
                durationSeconds: 36_000),
        ];

        IReadOnlyList<CatalogBookProjection> result =
            CatalogBookProjectionReader.Assemble(query, rows);

        Assert.Collection(
            result,
            projection =>
            {
                Assert.Equal(912, projection.PageCount);
                Assert.Null(projection.DurationSeconds);
            },
            projection =>
            {
                Assert.Null(projection.PageCount);
                Assert.Equal(36_000, projection.DurationSeconds);
            });
    }

    [Fact]
    public void Assemble_DefaultDeniesAnUnknownPersistedFormat()
    {
        var entryId = new CatalogLibraryEditionId(Guid.CreateVersion7());
        var query = new CatalogProjectionQuery([entryId]);
        CatalogProjectionRow[] rows =
        [
            CatalogProjectionRow.Book(
                entryId.Value,
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                "Title",
                null,
                null,
                "Unknown"),
        ];

        Assert.Throws<InvalidOperationException>(() =>
            CatalogBookProjectionReader.Assemble(query, rows));
    }

    private static LegivumDbContext CreateDatabase() =>
        new(
            new DbContextOptionsBuilder<LegivumDbContext>()
                .UseNpgsql("Host=localhost;Database=legivum")
                .Options,
            [new CatalogModelConfiguration()]);

    private static int Count(string value, string expected) =>
        value.Split(expected, StringSplitOptions.None).Length - 1;
}
