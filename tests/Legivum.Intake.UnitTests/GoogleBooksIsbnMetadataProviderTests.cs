using System.Net;
using System.Text;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Infrastructure;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class GoogleBooksIsbnMetadataProviderTests
{
    private const string Isbn = "9780140449143";
    private const string ApiKey = "test-google-books-key";

    [Fact]
    public async Task Lookup_WhenVolumeContainsExactIsbn_MapsMetadataAndKeepsKeyOutOfUrl()
    {
        var handler = new StubHandler(_ => Response("""
            {"items":[{"volumeInfo":{"title":"The Republic","subtitle":"A dialogue","authors":["Plato"],"publisher":"Penguin Classics","publishedDate":"2003-02-25","industryIdentifiers":[{"type":"ISBN_13","identifier":"9780140449143"}],"pageCount":416,"language":"en"}}]}
            """));
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        Assert.Equal("The Republic", result.Candidate?.Title);
        Assert.Equal(["Plato"], result.Candidate?.Authors);
        Assert.Equal("Penguin Classics", result.Candidate?.Publisher);
        Assert.Equal(2003, result.Candidate?.PublicationYear);
        Assert.Equal(416, result.Candidate?.PageCount);
        Assert.Equal("en", result.Candidate?.Language);
        Assert.Equal("GoogleBooks", result.Candidate?.Provider);
        Assert.Equal(ApiKey, handler.ApiKeyHeader);
        Assert.DoesNotContain(ApiKey, handler.LastRequestUri?.OriginalString, StringComparison.Ordinal);
        Assert.Contains("q=isbn%3A9780140449143", handler.LastRequestUri?.Query, StringComparison.Ordinal);
        Assert.Contains("maxResults=10", handler.LastRequestUri?.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lookup_WhenVolumeHasDifferentIsbn_DoesNotSuggestWrongEdition()
    {
        var provider = CreateProvider(new StubHandler(_ => Response("""
            {"items":[{"volumeInfo":{"title":"Wrong edition","industryIdentifiers":[{"type":"ISBN_13","identifier":"9780674996502"}]}}]}
            """)));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.NotFound, result.Status);
        Assert.Null(result.Candidate);
    }

    [Fact]
    public async Task Lookup_WhenCredentialIsDisabled_DoesNotSendRequest()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("Request was sent."));
        var provider = CreateProvider(handler, GoogleBooksCredential.Disabled);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public void Credential_ReadsAbsoluteSecretFileAndStripsOneTerminalNewline()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, ApiKey + "\n");

            GoogleBooksCredential credential = GoogleBooksOptions.ResolveCredential(
                new GoogleBooksOptions { Enabled = true, ApiKeyFile = path });

            Assert.Equal(ApiKey, credential.Value);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative-key-file")]
    public void Credential_WhenConfiguredFileIsInvalid_UsesStableNonLeakingError(string path)
    {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            GoogleBooksOptions.ResolveCredential(
                new GoogleBooksOptions { Enabled = true, ApiKeyFile = path }));

        Assert.Equal(GoogleBooksOptions.InvalidCredentialMessage, exception.Message);
        if (path.Length > 0)
        {
            Assert.DoesNotContain(path, exception.Message, StringComparison.Ordinal);
        }
    }

    private static GoogleBooksIsbnMetadataProvider CreateProvider(
        HttpMessageHandler handler,
        GoogleBooksCredential? credential = null)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://www.googleapis.com/"),
            Timeout = Timeout.InfiniteTimeSpan,
        };
        return new GoogleBooksIsbnMetadataProvider(
            client,
            credential ?? new GoogleBooksCredential(ApiKey),
            GoogleBooksRequestGate.UnthrottledForTests());
    }

    private static HttpResponseMessage Response(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        internal Uri? LastRequestUri { get; private set; }
        internal string? ApiKeyHeader { get; private set; }
        internal int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            ApiKeyHeader = request.Headers.TryGetValues("X-Goog-Api-Key", out var values)
                ? values.Single()
                : null;
            RequestCount++;
            return Task.FromResult(responder(request));
        }
    }
}
