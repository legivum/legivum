using System.IO.Compression;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class StaticDeliveryIntegrationTests
    : IClassFixture<StaticDeliveryIntegrationTests.StaticWebRootFactory>
{
    private const string IndexMarker =
        "<!-- legivum-spa-shell -->";
    private const string AssetPath =
        "/assets/index-legivumtest.js";
    private const string AssetBody =
        "export const legivumTestAsset = true;\n";

    private readonly StaticWebRootFactory _factory;

    public StaticDeliveryIntegrationTests(StaticWebRootFactory factory) =>
        _factory = factory;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Root_WhenRequested_ReturnsRevalidatedShell()
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/", timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "text/html",
            response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(IndexMarker, body, StringComparison.Ordinal);
        AssertShellIsRevalidated(response);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ClientRoute_WhenRequested_FallsBackToShell()
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync(
            "/missing-page",
            timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "text/html",
            response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(IndexMarker, body, StringComparison.Ordinal);
        AssertShellIsRevalidated(response);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task HashedAsset_WhenRequested_IsServedAndCacheable()
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync(AssetPath, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "text/javascript",
            response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(AssetBody, body);

        var cacheControl = response.Headers.CacheControl;
        Assert.NotNull(cacheControl);
        Assert.True(cacheControl!.Public);
        Assert.True(cacheControl.MaxAge > TimeSpan.FromDays(180));
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task HashedAsset_WhenTheBrowserCanUnpack_IsSentCompressed(string encoding)
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, AssetPath);
        request.Headers.AcceptEncoding.ParseAdd(encoding);
        using var response = await client.SendAsync(request, timeout.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([encoding], response.Content.Headers.ContentEncoding);
        Assert.Contains("Accept-Encoding", response.Headers.Vary);
        Assert.True(response.Headers.CacheControl?.Public);
        await using Stream packed = await response.Content.ReadAsStreamAsync(timeout.Token);
        await using Stream unpacked = encoding == "br"
            ? new BrotliStream(packed, CompressionMode.Decompress)
            : new GZipStream(packed, CompressionMode.Decompress);
        using var reader = new StreamReader(unpacked);
        Assert.Equal(AssetBody, await reader.ReadToEndAsync(timeout.Token));
    }

    // Compressing an answer that holds a secret beside a caller's input would
    // let its length give the secret away.
    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("/api/v1/unknown")]
    [InlineData("/health/live")]
    [InlineData("/openapi/v1.json")]
    public async Task Answers_ThatAreNotProgramFiles_AreNeverCompressed(string path)
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.AcceptEncoding.ParseAdd("br, gzip");
        using var response = await client.SendAsync(request, timeout.Token);

        Assert.Empty(response.Content.Headers.ContentEncoding);
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("/api/unknown")]
    [InlineData("/health/unknown")]
    [InlineData("/openapi/unknown")]
    [InlineData("/assets/missing.js")]
    public async Task ReservedUnknownGet_WhenRequested_DoesNotFallBackToShell(
        string requestPath)
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync(requestPath, timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(
            "text/html",
            response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(IndexMarker, body, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("/")]
    [InlineData("/missing-page")]
    [InlineData(AssetPath)]
    [InlineData("/health/live")]
    [InlineData("/api/unknown")]
    [InlineData("/connect/authorize")]
    public async Task EveryAnswer_WhenRequested_ProtectsTheBrowser(string requestPath)
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync(requestPath, timeout.Token);

        Assert.Equal(
            "frame-ancestors 'none'",
            Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NonGetClientRoute_WhenRequested_DoesNotFallBackToShell()
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient();
        using var content = new StringContent(string.Empty);
        using var response = await client.PostAsync(
            "/missing-page",
            content,
            timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(
            "text/html",
            response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(IndexMarker, body, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OAuthRoute_WhenRequested_DoesNotFallBackToShell()
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync(
            "/connect/authorize",
            timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(
            "text/html",
            response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(IndexMarker, body, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ApiRoot_WhenRequested_KeepsJsonContract()
    {
        using var timeout = CreateTimeout();
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/api/v1", timeout.Token);
        var body = await response.Content.ReadAsStringAsync(timeout.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/json",
            response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(IndexMarker, body, StringComparison.Ordinal);
    }

    private static void AssertShellIsRevalidated(HttpResponseMessage response)
    {
        var cacheControl = response.Headers.CacheControl;
        Assert.NotNull(cacheControl);
        Assert.True(cacheControl!.NoCache);
    }

    private static CancellationTokenSource CreateTimeout() =>
        new(TimeSpan.FromSeconds(10));

    public sealed class StaticWebRootFactory
        : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private string? _webRootPath;

        public ValueTask InitializeAsync()
        {
            var root = Directory.CreateTempSubdirectory("legivum-webroot-");
            _webRootPath = root.FullName;

            File.WriteAllText(
                Path.Combine(_webRootPath, "index.html"),
                $"<!doctype html><html lang=\"en\"><body>{IndexMarker}"
                    + "</body></html>");

            var assetsDirectory = Path.Combine(_webRootPath, "assets");
            Directory.CreateDirectory(assetsDirectory);
            File.WriteAllText(
                Path.Combine(assetsDirectory, "index-legivumtest.js"),
                AssetBody);

            return ValueTask.CompletedTask;
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            if (_webRootPath is not null && Directory.Exists(_webRootPath))
            {
                Directory.Delete(_webRootPath, recursive: true);
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting(
                "ConnectionStrings:Database",
                "Host=127.0.0.1;Database=legivum_test");
            builder.UseWebRoot(
                _webRootPath
                    ?? throw new InvalidOperationException(
                        "The static web root fixture is not initialized."));
        }
    }
}
