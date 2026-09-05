using System.Net;
using System.Text;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Infrastructure;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class OpenLibraryIsbnMetadataProviderTests
{
    [Fact]
    public void Options_DefaultToEnabledAndAcceptOnlySafeOptionalContact()
    {
        var defaults = new OpenLibraryOptions();

        Assert.True(defaults.Enabled);
        Assert.True(OpenLibraryOptions.HasValidContact(defaults));
        Assert.True(OpenLibraryOptions.IsValidContact("mailto:operator@example.com"));
        Assert.True(OpenLibraryOptions.IsValidContact("https://example.com/contact"));
        Assert.False(OpenLibraryOptions.IsValidContact("http://example.com/contact"));
        Assert.False(OpenLibraryOptions.IsValidContact("https://example.com\r\nInjected: value"));
    }

    [Fact]
    public async Task Lookup_WhenResponseIsValid_MapsOnlyAllowedFields()
    {
        const string json = """
            {"ISBN:9780140449143":{"url":"http://openlibrary.org/books/OL1M/The_Republic","title":"The Republic","subtitle":"A dialogue","authors":[{"name":"Plato","url":"/authors/OL1A"}],"publishers":[{"name":"Penguin"}],"publish_date":"2003","number_of_pages":416,"ignored":"canary"}}
            """;
        var handler = new StubHandler(_ => Response(json));
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        Assert.Equal("The Republic", result.Candidate?.Title);
        Assert.Equal(["Plato"], result.Candidate?.Authors);
        Assert.Equal("Penguin", result.Candidate?.Publisher);
        Assert.Equal(2003, result.Candidate?.PublicationYear);
        Assert.Equal(416, result.Candidate?.PageCount);
        Assert.Null(result.Candidate?.Language);
        Assert.Equal("https://openlibrary.org/isbn/9780140449143", result.Candidate?.SourceUrl);
        Assert.Contains("bibkeys=ISBN%3A9780140449143", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Contains("jscmd=data", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Contains("format=json", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Equal("openlibrary.org", handler.LastRequestUri?.Host);
        Assert.Contains(
            "Legivum/1.0",
            handler.LastUserAgent,
            StringComparison.Ordinal);
        Assert.Contains(
            "https://github.com/legivum/legivum",
            handler.LastUserAgent,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lookup_WhenMissing_ReturnsStableNotFound()
    {
        var provider = CreateProvider(new StubHandler(_ => Response("{}")));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.NotFound, result.Status);
        Assert.Null(result.Candidate);
    }

    [Theory]
    [InlineData("{not-json")]
    [InlineData("{\"ISBN:9780140449143\":{\"title\":42}}")]
    public async Task Lookup_WhenPayloadIsMalformed_ReturnsStableUnavailable(string json)
    {
        var provider = CreateProvider(new StubHandler(_ => Response(json)));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Null(result.Candidate);
    }

    [Fact]
    public async Task Lookup_WhenPayloadExceedsBound_ReturnsStableUnavailable()
    {
        string json = "{\"padding\":\"" +
            new string('x', OpenLibraryIsbnMetadataProvider.MaximumResponseBytes) + "\"}";
        var provider = CreateProvider(new StubHandler(_ => Response(json)));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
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
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Lookup_WhenProviderExceedsTimeout_ReturnsStableUnavailable()
    {
        var provider = CreateProvider(new DelayedHandler());

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            "9780140449143",
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task Lookup_WhenCallerCancels_PropagatesCancellation()
    {
        var provider = CreateProvider(new DelayedHandler());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.LookupAsync("9780140449143", cancellation.Token));
    }

    private static OpenLibraryIsbnMetadataProvider CreateProvider(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://openlibrary.org/"),
            Timeout = TimeSpan.FromMilliseconds(250),
        };
        return new OpenLibraryIsbnMetadataProvider(
            client,
            Options.Create(new OpenLibraryOptions { Enabled = true }),
            OpenLibraryRequestGate.UnthrottledForTests());
    }

    private static HttpResponseMessage Response(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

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

    private sealed class DelayedHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return Response("{}");
        }
    }
}
