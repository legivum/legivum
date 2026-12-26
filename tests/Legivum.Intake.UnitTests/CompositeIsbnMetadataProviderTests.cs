using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Infrastructure;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class CompositeIsbnMetadataProviderTests
{
    [Fact]
    public async Task Lookup_ReturnsFirstFoundCandidateAndCancelsSlowerSource()
    {
        var slower = new CancellableSource();
        var candidate = Candidate("KYGM");
        var provider = new CompositeIsbnMetadataProvider(
        [
            slower,
            new StubSource(IsbnMetadataProviderResult.Found(candidate)),
        ]);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            candidate.Isbn,
            TestContext.Current.CancellationToken);

        Assert.Same(candidate, result.Candidate);
        Assert.True(slower.WasCancelled);
    }

    [Theory]
    [InlineData(IsbnMetadataProviderStatus.NotFound, IsbnMetadataProviderStatus.NotFound)]
    [InlineData(IsbnMetadataProviderStatus.Unavailable, IsbnMetadataProviderStatus.Unavailable)]
    public async Task Lookup_WhenNoSourceFinds_ReturnsStableAggregateStatus(
        IsbnMetadataProviderStatus secondStatus,
        IsbnMetadataProviderStatus expected)
    {
        var provider = new CompositeIsbnMetadataProvider(
        [
            new StubSource(IsbnMetadataProviderResult.NotFound()),
            new StubSource(new IsbnMetadataProviderResult(secondStatus, null)),
        ]);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9786253841423",
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task Lookup_WhenSourceReturnsWrongIsbn_ContinuesToExactCandidate()
    {
        IsbnMetadataProviderCandidate exact = Candidate("KYGM");
        IsbnMetadataProviderCandidate wrong = exact with { Isbn = "9780140449143" };
        var provider = new CompositeIsbnMetadataProvider(
        [
            new StubSource(IsbnMetadataProviderResult.Found(wrong)),
            new StubSource(IsbnMetadataProviderResult.Found(exact)),
        ]);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            exact.Isbn,
            TestContext.Current.CancellationToken);

        Assert.Same(exact, result.Candidate);
    }

    [Fact]
    public async Task Lookup_PrefersAFoundPrimarySourceWithoutCallingFallbacks()
    {
        IsbnMetadataProviderCandidate primaryCandidate = Candidate("Primary");
        IsbnMetadataProviderCandidate fallbackCandidate = Candidate("Fallback");
        var primary = new StubSource(IsbnMetadataProviderResult.Found(primaryCandidate));
        var fallback = new StubSource(
            IsbnMetadataProviderResult.Found(fallbackCandidate),
            priority: 100);
        var provider = new CompositeIsbnMetadataProvider([fallback, primary]);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            primaryCandidate.Isbn,
            TestContext.Current.CancellationToken);

        Assert.Same(primaryCandidate, result.Candidate);
        Assert.Equal(1, primary.RequestCount);
        Assert.Equal(0, fallback.RequestCount);
    }

    [Fact]
    public async Task Lookup_UsesFallbackTierWhenPrimarySourcesDoNotFindTheIsbn()
    {
        IsbnMetadataProviderCandidate fallbackCandidate = Candidate("Fallback");
        var primary = new StubSource(IsbnMetadataProviderResult.NotFound());
        var fallback = new StubSource(
            IsbnMetadataProviderResult.Found(fallbackCandidate),
            priority: 100);
        var provider = new CompositeIsbnMetadataProvider([fallback, primary]);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            fallbackCandidate.Isbn,
            TestContext.Current.CancellationToken);

        Assert.Same(fallbackCandidate, result.Candidate);
        Assert.Equal(1, primary.RequestCount);
        Assert.Equal(1, fallback.RequestCount);
    }

    [Fact]
    public async Task Lookup_TakesLostTurkishLettersFromAnotherSource()
    {
        IsbnMetadataProviderCandidate stripped = Candidate("OpenLibrary") with
        {
            Title = "Tanrisal Ongoru Uzerine",
            Publisher = "Is Bankasi",
            Translators = [],
        };
        var other = new StubSource(
            IsbnMetadataProviderResult.Found(Candidate("Google") with { Publisher = "İş Bankası", PageCount = 999 }),
            priority: 100);
        var provider = new CompositeIsbnMetadataProvider(
            [new StubSource(IsbnMetadataProviderResult.Found(stripped)), other]);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            stripped.Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal("Tanrısal Öngörü Üzerine", result.Candidate!.Title);
        Assert.Equal("İş Bankası", result.Candidate.Publisher);
        // Everything else stays with the source that was preferred.
        Assert.Equal("OpenLibrary", result.Candidate.Provider);
        Assert.Equal(144, result.Candidate.PageCount);
        Assert.Equal(1, other.RequestCount);
    }

    [Fact]
    public async Task Lookup_DoesNotWaitLongForABetterSpelling()
    {
        IsbnMetadataProviderCandidate plain = Candidate("OpenLibrary") with
        {
            Title = "Devlet",
            Publisher = "Metis",
            Translators = [],
        };
        var slow = new CancellableSource(priority: 100);
        var provider = new CompositeIsbnMetadataProvider(
            [new StubSource(IsbnMetadataProviderResult.Found(plain)), slow]);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        IsbnMetadataProviderResult result = await provider.LookupAsync(
            plain.Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(plain, result.Candidate);
        Assert.True(slow.WasCancelled);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
    }

    private static IsbnMetadataProviderCandidate Candidate(string provider) => new(
        "9786253841423",
        "Tanrısal öngörü üzerine",
        null,
        ["Seneca"],
        "Türkiye İş Bankası Kültür",
        2025,
        144,
        "tur",
        "https://example.com/book",
        provider,
        ["C. Cengiz Çevik"]);

    private sealed class StubSource(
        IsbnMetadataProviderResult result,
        int priority = 0) : IIsbnMetadataSource
    {
        public int Priority { get; } = priority;
        internal int RequestCount { get; private set; }

        public Task<IsbnMetadataProviderResult> LookupAsync(
            string canonicalIsbn,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(result);
        }
    }

    private sealed class CancellableSource(int priority = 0) : IIsbnMetadataSource
    {
        public int Priority { get; } = priority;
        internal bool WasCancelled { get; private set; }

        public async Task<IsbnMetadataProviderResult> LookupAsync(
            string canonicalIsbn,
            CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
                return IsbnMetadataProviderResult.NotFound();
            }
            catch (OperationCanceledException)
            {
                WasCancelled = true;
                throw;
            }
        }
    }
}
