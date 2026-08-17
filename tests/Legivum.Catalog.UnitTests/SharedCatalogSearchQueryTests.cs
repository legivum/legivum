using Legivum.Modules.Catalog.Contracts;
using Xunit;

namespace Legivum.Catalog.UnitTests;

public sealed class SharedCatalogSearchQueryTests
{
    [Theory]
    [InlineData("  Republic  ", "Republic", SharedCatalogSearchKind.TitlePrefix)]
    [InlineData("9780306406157", "9780306406157", SharedCatalogSearchKind.Isbn)]
    [InlineData("0-306-40615-2", "0306406152", SharedCatalogSearchKind.Isbn)]
    public void Create_CanonicalizesValidQueries(
        string input,
        string expectedValue,
        SharedCatalogSearchKind expectedKind)
    {
        SharedCatalogEditionSearchQuery query =
            SharedCatalogEditionSearchQuery.Create(input, 10);

        Assert.Equal(expectedValue, query.Value);
        Assert.Equal(expectedKind, query.Kind);
        Assert.Equal(10, query.Limit);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a")]
    [InlineData("\r\n")]
    public void Create_RejectsMissingOrTooShortQueries(string? input)
    {
        Assert.Throws<ArgumentException>(() =>
            SharedCatalogEditionSearchQuery.Create(input, 10));
    }

    [Fact]
    public void Create_CountsUnicodeScalarsInsteadOfUtf16CodeUnits()
    {
        Assert.Throws<ArgumentException>(() =>
            SharedCatalogEditionSearchQuery.Create("𐐀", 10));

        SharedCatalogEditionSearchQuery query =
            SharedCatalogEditionSearchQuery.Create("𐐀𐐁", 10);

        Assert.Equal("𐐀𐐁", query.Value);
    }

    [Fact]
    public void Create_RejectsMoreThanOneHundredUnicodeScalars()
    {
        string input = string.Concat(Enumerable.Repeat("𐐀", 101));

        Assert.Throws<ArgumentException>(() =>
            SharedCatalogEditionSearchQuery.Create(input, 10));
    }

    [Fact]
    public void Create_TreatsAnInvalidIsbnShapedValueAsATitlePrefix()
    {
        SharedCatalogEditionSearchQuery query =
            SharedCatalogEditionSearchQuery.Create("9780306406158", 10);

        Assert.Equal(SharedCatalogSearchKind.TitlePrefix, query.Kind);
        Assert.Equal("9780306406158", query.Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void Create_RejectsAnOutOfRangeLimit(int limit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SharedCatalogEditionSearchQuery.Create("Republic", limit));
    }
}
