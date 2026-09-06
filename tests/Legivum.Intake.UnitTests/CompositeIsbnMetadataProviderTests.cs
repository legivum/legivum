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

    private sealed class StubSource(IsbnMetadataProviderResult result) : IIsbnMetadataSource
    {
        public Task<IsbnMetadataProviderResult> LookupAsync(
            string canonicalIsbn,
            CancellationToken cancellationToken) => Task.FromResult(result);
    }

    private sealed class CancellableSource : IIsbnMetadataSource
    {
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
