using Legivum.Modules.Catalog.Contracts;
using Xunit;

namespace Legivum.Catalog.UnitTests;

public sealed class CatalogProjectionQueryTests
{
    [Fact]
    public void Constructor_CopiesAValidBoundedEntryCollection()
    {
        var source = new List<CatalogLibraryEditionId>
        {
            new(Guid.CreateVersion7()),
        };

        var query = new CatalogProjectionQuery(source);
        source.Add(new CatalogLibraryEditionId(Guid.CreateVersion7()));

        Assert.Single(query.CatalogEntryIds);
        Assert.Equal(source[0], query.CatalogEntryIds[0]);
    }

    [Fact]
    public void Constructor_AcceptsTheMaximumEntryCount()
    {
        CatalogLibraryEditionId[] entries = Enumerable
            .Range(0, CatalogProjectionQuery.MaximumEntryCount)
            .Select(_ => new CatalogLibraryEditionId(Guid.CreateVersion7()))
            .ToArray();

        var query = new CatalogProjectionQuery(entries);

        Assert.Equal(CatalogProjectionQuery.MaximumEntryCount, query.CatalogEntryIds.Length);
    }

    [Fact]
    public void Constructor_RejectsAnEmptyCollection()
    {
        Assert.Throws<ArgumentException>(() => new CatalogProjectionQuery([]));
    }

    [Fact]
    public void Constructor_RejectsMoreThanTheMaximumEntryCount()
    {
        CatalogLibraryEditionId[] entries = Enumerable
            .Range(0, CatalogProjectionQuery.MaximumEntryCount + 1)
            .Select(_ => new CatalogLibraryEditionId(Guid.CreateVersion7()))
            .ToArray();

        Assert.Throws<ArgumentException>(() => new CatalogProjectionQuery(entries));
    }

    [Fact]
    public void Constructor_RejectsEmptyOrDuplicateIdentifiers()
    {
        var repeated = new CatalogLibraryEditionId(Guid.CreateVersion7());

        Assert.Throws<ArgumentException>(() => new CatalogProjectionQuery(
            [new CatalogLibraryEditionId(Guid.Empty)]));
        Assert.Throws<ArgumentException>(() => new CatalogProjectionQuery(
            [repeated, repeated]));
    }
}
