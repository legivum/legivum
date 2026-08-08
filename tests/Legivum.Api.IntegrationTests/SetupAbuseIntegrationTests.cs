using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class SetupAbuseIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task CompleteSetup_RateLimitsDifferentInvalidCredentialsWithoutDisclosure()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });

        var credentials = new List<string>();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            string credential = $"v1.{new string((char)('A' + attempt), 43)}";
            credentials.Add(credential);
            using HttpResponseMessage response = await CompleteAsync(
                client,
                credential,
                timeout.Token);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        string overflowCredential = $"v1.{new string('Z', 43)}";
        using HttpResponseMessage limited = await CompleteAsync(
            client,
            overflowCredential,
            timeout.Token);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(60), limited.Headers.RetryAfter?.Delta);
        Assert.False(limited.Headers.Contains("Set-Cookie"));
        using JsonDocument body = Assert.IsType<JsonDocument>(
            await limited.Content.ReadFromJsonAsync<JsonDocument>(timeout.Token));
        Assert.Equal(
            "legivum.identity.setup_rate_limited",
            body.RootElement.GetProperty("code").GetString());

        string disclosure = body.RootElement.GetRawText();
        Assert.DoesNotContain(overflowCredential, disclosure, StringComparison.Ordinal);
        Assert.All(credentials, credential =>
            Assert.DoesNotContain(credential, disclosure, StringComparison.Ordinal));
        Assert.DoesNotContain("127.0.0.1", disclosure, StringComparison.Ordinal);
        Assert.DoesNotContain("localhost", disclosure, StringComparison.OrdinalIgnoreCase);
    }

    private static Task<HttpResponseMessage> CompleteAsync(
        HttpClient client,
        string credential,
        CancellationToken cancellationToken) =>
        client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username = "FirstAdmin",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
}
