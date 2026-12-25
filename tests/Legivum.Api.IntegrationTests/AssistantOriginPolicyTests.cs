using Legivum.Modules.Assistants.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class AssistantOriginPolicyTests
{
    [Theory]
    // Plain HTTP: this computer, and nothing a stranger's DNS name points here.
    [InlineData("http://127.0.0.1:8080", false, "127.0.0.1:8080", null, true)]
    [InlineData("http://127.0.0.1:8080", false, "localhost:8080", null, true)]
    [InlineData("http://127.0.0.1:8080", false, "[::1]:8080", null, true)]
    [InlineData("http://127.0.0.1:8080", false, "192.168.1.20:8080", null, false)]
    [InlineData("http://127.0.0.1:8080", false, "rebind.example:8080", null, false)]
    [InlineData("http://127.0.0.1:8080", false, "127.0.0.1.example:8080", null, false)]
    // The private-network option allows its one address.
    [InlineData("http://192.168.1.20:8080", true, "192.168.1.20:8080", null, true)]
    [InlineData("http://192.168.1.20:8080", true, "192.168.1.21:8080", null, false)]
    // HTTPS: a proxy may use its own name for the server.
    [InlineData("https://library.example", false, "legivum:8080", null, true)]
    [InlineData("https://library.example", false, "library.example", "https://library.example", true)]
    [InlineData("https://library.example", false, "library.example", "https://library.example.evil", false)]
    [InlineData("https://library.example", false, "library.example", "http://library.example", false)]
    [InlineData("https://library.example", false, "library.example", "null", false)]
    [InlineData("https://library.example", false, "library.example", "", false)]
    public void Request_IsAllowedOnlyFromTheConfiguredPlaces(
        string canonicalOrigin,
        bool allowPrivateHttp,
        string host,
        string? origin,
        bool expected)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LEGIVUM_ORIGIN"] = canonicalOrigin,
                ["LEGIVUM_ALLOW_INSECURE_HTTP"] = allowPrivateHttp ? "true" : "false",
            })
            .Build();
        var context = new DefaultHttpContext();
        context.Request.Host = new HostString(host);
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        Assert.Equal(expected, new AssistantOriginPolicy(configuration).IsAllowed(context.Request));
    }
}
