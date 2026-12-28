using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class SetupStatusIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private const string Password = "correct horse battery staple 2026";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SetupStatus_TracksCompletionWithoutLeakingAccountDetails()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });

        using HttpResponseMessage pending = await client.GetAsync(
            "/api/v1/setup/status",
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
        Assert.True(pending.Headers.CacheControl?.NoStore);
        Assert.False(pending.Headers.Contains("Set-Cookie"));
        using JsonDocument pendingBody = await ReadJsonAsync(pending, timeout.Token);
        Assert.True(pendingBody.RootElement.GetProperty("setupRequired").GetBoolean());
        AssertOnlySetupState(pendingBody);

        string credential = await factory.IssueSetupCredentialAsync(timeout.Token);
        using HttpResponseMessage completed = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new { credential, username = "FirstAdmin", password = Password },
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);

        using HttpResponseMessage done = await client.GetAsync(
            "/api/v1/setup/status",
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.True(done.Headers.CacheControl?.NoStore);
        using JsonDocument doneBody = await ReadJsonAsync(done, timeout.Token);
        Assert.False(doneBody.RootElement.GetProperty("setupRequired").GetBoolean());
        AssertOnlySetupState(doneBody);
        string serialized = doneBody.RootElement.GetRawText();
        Assert.DoesNotContain("FirstAdmin", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(credential, serialized, StringComparison.Ordinal);
    }

    private static void AssertOnlySetupState(JsonDocument body)
    {
        JsonElement root = body.RootElement;
        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        Assert.Equal(
            ["setupRequired", "acceptsCode"],
            root.EnumerateObject().Select(property => property.Name));
        Assert.False(root.GetProperty("acceptsCode").GetBoolean());
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));
}
