using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class IsbnIntakeLookupServiceTests
{
    [Fact]
    public async Task Lookup_WhenSharedCatalogMatches_DoesNotCallProvider()
    {
        var local = new StubCatalogReader(
        [
            new SharedCatalogEditionSearchItem(
                Guid.Parse("10000000-0000-0000-0000-000000000001"),
                Guid.Parse("10000000-0000-0000-0000-000000000002"),
                "The Republic",
                "A dialogue",
                "9780140449143",
                "Print",
                ["Plato"],
                ["Robin Waterfield"]),
        ]);
        var provider = new StubProvider(IsbnMetadataProviderResult.NotFound());
        var service = new IsbnIntakeLookupService(local, provider);

        IsbnIntakeLookupResponse result = await service.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal("Found", result.Status);
        Assert.Equal("LocalCatalog", result.Candidate?.Provider);
        Assert.Equal("The Republic", result.Candidate?.Title);
        Assert.Equal(Guid.Parse("10000000-0000-0000-0000-000000000001"), result.Candidate?.SharedEditionId);
        Assert.Equal(0, provider.CallCount);
        Assert.All(result.Candidate!.Sources, source => Assert.Equal("LocalCatalog", source.Provider));
    }

    [Fact]
    public async Task Lookup_WhenSharedCatalogReturnsDifferentIsbn_IgnoresItAndCallsProvider()
    {
        var local = new StubCatalogReader(
        [
            new SharedCatalogEditionSearchItem(
                Guid.Parse("10000000-0000-0000-0000-000000000001"),
                Guid.Parse("10000000-0000-0000-0000-000000000002"),
                "Wrong edition",
                null,
                "9780306406157",
                "Print",
                ["Wrong author"],
                []),
        ]);
        var provider = new StubProvider(IsbnMetadataProviderResult.NotFound());
        var service = new IsbnIntakeLookupService(local, provider);

        IsbnIntakeLookupResponse result = await service.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal("NotFound", result.Status);
        Assert.Null(result.Candidate);
        Assert.Equal(1, provider.CallCount);
    }

    [Fact]
    public async Task Lookup_WhenProviderReturnsDifferentIsbn_DoesNotExposeCandidate()
    {
        var provider = new StubProvider(IsbnMetadataProviderResult.Found(
            new IsbnMetadataProviderCandidate(
                "9780306406157",
                "Wrong edition",
                null,
                ["Wrong author"],
                null,
                null,
                null,
                null,
                "https://openlibrary.org/isbn/9780306406157",
                "OpenLibrary",
                [])));
        var service = new IsbnIntakeLookupService(new StubCatalogReader([]), provider);

        IsbnIntakeLookupResponse result = await service.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal("Unavailable", result.Status);
        Assert.Null(result.Candidate);
    }

    [Fact]
    public async Task Lookup_WhenLocalCatalogMisses_MapsProviderCandidate()
    {
        var local = new StubCatalogReader([]);
        var provider = new StubProvider(IsbnMetadataProviderResult.Found(
            new IsbnMetadataProviderCandidate(
                "9780140449143",
                "The Republic",
                "A dialogue",
                ["Plato"],
                "Penguin",
                2003,
                416,
                "eng",
                "https://openlibrary.org/isbn/9780140449143",
                "OpenLibrary",
                [])));
        var service = new IsbnIntakeLookupService(local, provider);

        IsbnIntakeLookupResponse result = await service.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal("Found", result.Status);
        Assert.Equal("OpenLibrary", result.Candidate?.Provider);
        Assert.Equal("Penguin", result.Candidate?.Publisher);
        Assert.Contains(result.Candidate!.Sources, source =>
            source.Field == "publisher" &&
            source.Provider == "OpenLibrary" &&
            source.SourceUrl == "https://openlibrary.org/isbn/9780140449143");
    }

    [Theory]
    [InlineData(IsbnMetadataProviderStatus.NotFound, "NotFound")]
    [InlineData(IsbnMetadataProviderStatus.Unavailable, "Unavailable")]
    public async Task Lookup_WhenNoCandidate_ReturnsStableStatus(
        IsbnMetadataProviderStatus providerStatus,
        string expectedStatus)
    {
        var provider = new StubProvider(new IsbnMetadataProviderResult(providerStatus, null));
        var service = new IsbnIntakeLookupService(new StubCatalogReader([]), provider);

        IsbnIntakeLookupResponse result = await service.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(expectedStatus, result.Status);
        Assert.Null(result.Candidate);
    }

    private sealed class StubCatalogReader(IReadOnlyList<SharedCatalogEditionSearchItem> items)
        : ISharedCatalogEditionSearchReader
    {
        public Task<IReadOnlyList<SharedCatalogEditionSearchItem>> SearchAsync(
            SharedCatalogEditionSearchQuery query,
            CancellationToken cancellationToken) => Task.FromResult(items);
    }

    private sealed class StubProvider(IsbnMetadataProviderResult result)
        : IIsbnMetadataProvider
    {
        internal int CallCount { get; private set; }

        public Task<IsbnMetadataProviderResult> LookupAsync(
            string canonicalIsbn,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(result);
        }
    }
}
