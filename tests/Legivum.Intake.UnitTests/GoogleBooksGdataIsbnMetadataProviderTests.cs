using System.Net;
using System.Text;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Infrastructure;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class GoogleBooksGdataIsbnMetadataProviderTests
{
    private const string Isbn = "9786254497421";

    [Fact]
    public async Task Lookup_WhenFeedContainsExactIsbn_MapsBookMetadata()
    {
        var handler = new StubHandler(_ => Response(Feed(Isbn)));
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        Assert.Equal(
            "Ilk Cag Felsefe Tarihi 5 - Plotinos Yeni-Platonculuk ve Erken Dönem Hiristiyan Felsefesi",
            result.Candidate?.Title);
        Assert.Equal(["Ahmet Arslan"], result.Candidate?.Authors);
        Assert.Equal(2023, result.Candidate?.PublicationYear);
        Assert.Equal(616, result.Candidate?.PageCount);
        Assert.Equal("tr", result.Candidate?.Language);
        Assert.Equal("Alfa Yayınları", result.Candidate?.Publisher);
        Assert.Equal("GoogleBooks", result.Candidate?.Provider);
        Assert.Equal($"https://books.google.com/books?vid=ISBN{Isbn}", result.Candidate?.SourceUrl);
        Assert.Contains("q=isbn%3A9786254497421", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Contains("max-results=5", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Contains("Legivum/1.0", handler.LastUserAgent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lookup_WhenFeedHasOnlyDifferentIsbn_ReturnsNotFound()
    {
        var provider = CreateProvider(new StubHandler(_ => Response(Feed("9780140449143"))));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.NotFound, result.Status);
        Assert.Null(result.Candidate);
    }

    [Theory]
    [InlineData("{not-json")]
    [InlineData("{\"feed\":{\"entry\":[{\"dc$identifier\":[{\"$t\":\"ISBN:9786254497421\"}]}]}}")]
    public async Task Lookup_WhenPayloadIsInvalid_ReturnsUnavailable(string payload)
    {
        var provider = CreateProvider(new StubHandler(_ => Response(payload)));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Null(result.Candidate);
    }

    [Fact]
    public async Task Lookup_WhenResponseExceedsBound_ReturnsUnavailable()
    {
        string payload = "{\"padding\":\"" +
            new string('x', GoogleBooksGdataIsbnMetadataProvider.MaximumResponseBytes) + "\"}";
        var provider = CreateProvider(new StubHandler(_ => Response(payload)));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task Lookup_WhenProviderRedirects_DoesNotFollowRedirect()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri("https://attacker.example/payload") },
        });
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Lookup_WhenProviderIsDisabled_DoesNotSendARequest()
    {
        var handler = new StubHandler(_ => Response(Feed(Isbn)));
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://books.google.com/"),
            Timeout = Timeout.InfiniteTimeSpan,
        };
        var provider = new GoogleBooksGdataIsbnMetadataProvider(
            client,
            Options.Create(new GoogleBooksGdataOptions { Enabled = false }),
            GoogleBooksGdataRequestGate.UnthrottledForTests());

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Equal(0, handler.RequestCount);
    }

    private static GoogleBooksGdataIsbnMetadataProvider CreateProvider(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://books.google.com/"),
            Timeout = Timeout.InfiniteTimeSpan,
        };
        return new GoogleBooksGdataIsbnMetadataProvider(
            client,
            Options.Create(new GoogleBooksGdataOptions { Enabled = true }),
            GoogleBooksGdataRequestGate.UnthrottledForTests());
    }

    private static HttpResponseMessage Response(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private static string Feed(string isbn) => """
        {"feed":{"entry":[{"title":{"$t":"Ilk Cag Felsefe Tarihi 5 - Plotinos Yeni-Platonculuk ve Erken Dönem Hiristiyan Felsefesi"},"dc$creator":[{"$t":"Ahmet Arslan"}],"dc$publisher":[{"$t":"Alfa Yayınları"}],"dc$date":[{"$t":"2023-03"}],"dc$format":[{"$t":"616 pages"},{"$t":"book"}],"dc$identifier":[{"$t":"ISBN:__ISBN__"}],"dc$language":[{"$t":"tr"}] }]}}
        """.Replace("__ISBN__", isbn, StringComparison.Ordinal);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        internal Uri? LastRequestUri { get; private set; }
        internal string LastUserAgent { get; private set; } = string.Empty;
        internal int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            LastUserAgent = request.Headers.UserAgent.ToString();
            RequestCount++;
            return Task.FromResult(responder(request));
        }
    }
}
