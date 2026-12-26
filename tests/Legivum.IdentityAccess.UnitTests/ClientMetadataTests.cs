using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using Xunit;

namespace Legivum.IdentityAccess.UnitTests;

// The server fetches a document from an address a stranger chose. These tests
// are about what it refuses to fetch and what it refuses to believe.
public sealed class ClientMetadataTests
{
    private static readonly Uri Address = new("https://app.example/client.json");

    [Theory]
    [InlineData("https://claude.ai/oauth/mcp-oauth-client-metadata", true)]
    [InlineData("https://chatgpt.com/oauth/client.json", true)]
    [InlineData("http://claude.ai/client.json", false)]
    [InlineData("HTTPS://claude.ai/client.json", false)]
    [InlineData("https://claude.ai", false)]
    [InlineData("https://claude.ai/", false)]
    [InlineData("https://Claude.ai/client.json", false)]
    [InlineData("https://claude.ai:443/client.json", false)]
    [InlineData("https://claude.ai:8443/client.json", false)]
    [InlineData("https://claude.ai/a/../client.json", false)]
    [InlineData("https://claude.ai/client.json?x=1", false)]
    [InlineData("https://claude.ai/client.json#x", false)]
    [InlineData("https://claude.ai@evil.example/client.json", false)]
    [InlineData("https://claude.ai\\@evil.example/client.json", false)]
    [InlineData("https://127.0.0.1/client.json", false)]
    [InlineData("https://2130706433/client.json", false)]
    [InlineData("https://0x7f.1/client.json", false)]
    [InlineData("https://[::1]/client.json", false)]
    [InlineData("https://localhost/client.json", false)]
    [InlineData("https://legivum-database/client.json", false)]
    [InlineData("https://cl\u0430ude.ai/client.json", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("legivum-android", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Address_IsAPlainHttpsNameWithAPath(string? clientId, bool expected)
    {
        Assert.Equal(expected, ClientMetadata.TryParseAddress(clientId, out _));
        Assert.False(ClientMetadata.TryParseAddress($"https://a.example/{new string('a', 100)}", out _));
    }

    [Theory]
    [InlineData("93.184.216.34", true)]
    [InlineData("2606:4700::6810:85e5", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("100.100.100.100", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("127.255.255.254", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("172.32.0.1", true)]
    [InlineData("192.0.0.192", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("198.18.0.1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("240.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("::ffff:93.184.216.34", true)]
    [InlineData("64:ff9b::7f00:1", false)]
    [InlineData("2001::1", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("2002:7f00:1::", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fd00:ec2::254", false)]
    [InlineData("fe80::1", false)]
    [InlineData("ff02::1", false)]
    public void AddressPolicy_AllowsOnlyPublicUnicast(string address, bool expected) =>
        Assert.Equal(expected, PublicAddressPolicy.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task Fetch_NeverConnectsWhenAnyAnswerIsNotPublic()
    {
        using var listener = new TcpListener(IPAddress.Loopback, port: 0);
        listener.Start();
        foreach (IPAddress[] answers in new IPAddress[][]
        {
            [IPAddress.Loopback],
            [IPAddress.Parse("93.184.216.34"), IPAddress.Loopback],
            [IPAddress.Parse("::ffff:127.0.0.1")],
            [],
        })
        {
            using var source = new ClientMetadataHttpSource(
                ClientMetadataHttpSource.CreateHandler((_, _) => Task.FromResult(answers)));
            Assert.Null(await source.FetchAsync(
                new Uri($"https://app.example:{((IPEndPoint)listener.LocalEndpoint).Port}/client.json"),
                TestContext.Current.CancellationToken));
        }
        Assert.False(listener.Pending());
    }

    [Fact]
    public void Fetch_FollowsNoRedirectAndUsesNoProxyOrCookies()
    {
        using SocketsHttpHandler handler =
            ClientMetadataHttpSource.CreateHandler((_, _) => Task.FromResult(Array.Empty<IPAddress>()));
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.False(handler.UseCookies);
        Assert.Equal(TimeSpan.Zero, handler.PooledConnectionLifetime);
    }

    [Fact]
    public async Task Fetch_AcceptsASmallJsonAnswerAndNothingElse()
    {
        FetchedClientMetadata? good = await FetchAsync(() => Answer(HttpStatusCode.OK, "{}", maxAge: 300));
        Assert.Equal("{}", Encoding.UTF8.GetString(good!.Document));
        Assert.Equal(TimeSpan.FromMinutes(5), good.MaxAge);

        Assert.Null(await FetchAsync(() => Answer(HttpStatusCode.Found, "{}")));
        Assert.Null(await FetchAsync(() => Answer(HttpStatusCode.NotFound, "{}")));
        Assert.Null(await FetchAsync(() => Answer(HttpStatusCode.OK, "{}", "text/html")));
        string large = new(' ', ClientMetadataHttpSource.MaximumDocumentBytes + 1);
        Assert.Null(await FetchAsync(() => Answer(HttpStatusCode.OK, large)));
        // The same, from a server that does not announce the length.
        Assert.Null(await FetchAsync(() =>
        {
            HttpResponseMessage response = Answer(HttpStatusCode.OK, large);
            response.Content = new StreamContent(new UnknownLengthStream(Encoding.UTF8.GetBytes(large)));
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return response;
        }));
        Assert.Null(await FetchAsync(() => throw new HttpRequestException("unreachable")));
    }

    [Theory]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://app.example/cb"]}""", true)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["http://localhost/cb","http://127.0.0.1:9/cb","http://[::1]/cb"]}""", true)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://app.example/cb"],"token_endpoint_auth_method":"private_key_jwt","token_endpoint_auth_methods_supported":["none","private_key_jwt"]}""", true)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://app.example/cb"],"token_endpoint_auth_method":"private_key_jwt"}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://app.example/cb"],"client_secret":"x"}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://app.example/cb"],"grant_types":["client_credentials"]}""", false)]
    [InlineData("""{"client_id":"https://other.example/client.json","redirect_uris":["https://app.example/cb"]}""", false)]
    [InlineData("""{"redirect_uris":["https://app.example/cb"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json"}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":[]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://evil.example/cb"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://app.example/cb","https://app.example:444/cb"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://*.app.example/cb"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["http://app.example/cb"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["http://localhost.evil.example/cb"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["javascript:alert(1)"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["myapp://cb"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://app.example/cb#x"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://u@app.example/cb"]}""", false)]
    [InlineData("""{"client_id":"https://app.example/client.json","redirect_uris":["https://app.example/cb"]} x""", false)]
    [InlineData("[]", false)]
    [InlineData("<html>", false)]
    [InlineData("", false)]
    public void Document_IsBelievedOnlyWhenItFitsItsAddress(string document, bool expected) =>
        Assert.Equal(expected, ClientMetadata.Parse(Address, Encoding.UTF8.GetBytes(document)) is not null);

    [Theory]
    [InlineData("Claude", "Claude")]
    [InlineData("  My\\n\\tapp  ", "My app")]
    [InlineData("Claude\\u202e gnp", "Claude gnp")]
    [InlineData("\\u200b", "app.example")]
    [InlineData("", "app.example")]
    public void Name_CannotReorderOrHideText(string claimed, string shown)
    {
        string document =
            $$"""{"client_id":"https://app.example/client.json","client_name":"{{claimed}}","redirect_uris":["https://app.example/cb"]}""";
        Assert.Equal(shown, ClientMetadata.Parse(Address, Encoding.UTF8.GetBytes(document))!.Name);
    }

    [Fact]
    public async Task Cache_KeepsGoodDocumentsRetriesBadOnesAndLimitsFetches()
    {
        var source = new CountingSource();
        await using var cache = new ClientMetadataCache(source);
        Guid account = Guid.CreateVersion7();
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        Assert.Null((await cache.GetAsync(account, Address.AbsoluteUri, cancellationToken)).Metadata);
        source.Document =
            """{"client_id":"https://app.example/client.json","redirect_uris":["https://app.example/cb"]}""";
        Assert.NotNull((await cache.GetAsync(account, Address.AbsoluteUri, cancellationToken)).Metadata);
        Assert.NotNull((await cache.GetAsync(account, Address.AbsoluteUri, cancellationToken)).Metadata);
        Assert.Equal(2, source.Calls);

        for (int index = 0; index < 8; index++)
        {
            await cache.GetAsync(account, $"https://app.example/{index}", cancellationToken);
        }
        Assert.Equal(
            ClientMetadataStatus.RateLimited,
            (await cache.GetAsync(account, "https://app.example/more", cancellationToken)).Status);
        Assert.Equal(10, source.Calls);
        // Another account is not affected, and a kept document needs no fetch.
        Assert.Equal(
            ClientMetadataStatus.Unusable,
            (await cache.GetAsync(Guid.CreateVersion7(), "https://app.example/more", cancellationToken)).Status);
        Assert.NotNull((await cache.GetAsync(account, Address.AbsoluteUri, cancellationToken)).Metadata);
    }

    private static async Task<FetchedClientMetadata?> FetchAsync(Func<HttpResponseMessage> answer)
    {
        using var handler = new StubHandler(answer);
        using var source = new ClientMetadataHttpSource(handler);
        return await source.FetchAsync(Address, TestContext.Current.CancellationToken);
    }

    private static HttpResponseMessage Answer(
        HttpStatusCode status,
        string body,
        string mediaType = "application/json",
        int? maxAge = null)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, mediaType),
        };
        response.Headers.Location = new Uri("https://127.0.0.1/");
        if (maxAge is int seconds)
        {
            response.Headers.CacheControl = new CacheControlHeaderValue
            {
                MaxAge = TimeSpan.FromSeconds(seconds),
            };
        }
        return response;
    }

    private sealed class CountingSource : IClientMetadataSource
    {
        internal int Calls { get; private set; }

        internal string Document { get; set; } = "{}";

        public Task<FetchedClientMetadata?> FetchAsync(Uri address, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<FetchedClientMetadata?>(
                new FetchedClientMetadata(Encoding.UTF8.GetBytes(Document), MaxAge: null));
        }
    }

    private sealed class StubHandler(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(answer());
    }

    private sealed class UnknownLengthStream(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;
    }
}
