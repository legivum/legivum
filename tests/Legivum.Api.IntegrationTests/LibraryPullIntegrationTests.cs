using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class LibraryPullIntegrationTests : IAsyncLifetime
{
    private readonly IdentityAccessWebApplicationFactory factory = new();
    private readonly CancellationTokenSource budget = new(TimeSpan.FromMinutes(3));
    private CancellationToken CancellationToken => budget.Token;
    public ValueTask InitializeAsync() => factory.InitializeAsync();
    public async ValueTask DisposeAsync()
    {
        await factory.DisposeAsync();
        budget.Dispose();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CookieBaseline_RequiresCatchUpBeforeLeaseAndEmitsContentlessRemoval()
    {
        using HttpClient client = Client();
        using (HttpResponseMessage anonymous = await GetAsync(client))
            await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized, "legivum.identity.unauthorized");
        (Guid account, string cookie) = await SetupAsync(client);
        Guid library = await SeedLibraryAsync(account);
        using HttpResponseMessage baseline = await GetAsync(client, cookie);
        Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
        Assert.True(baseline.Headers.CacheControl?.NoStore);
        using JsonDocument first = await ReadJsonAsync(baseline);
        Assert.Equal("Baseline", first.RootElement.GetProperty("phase").GetString());
        Assert.True(first.RootElement.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, first.RootElement.GetProperty("offlineAccessExpiresAt").ValueKind);
        JsonElement item = Assert.Single(first.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("1", item.GetProperty("version").GetString());
        Assert.Equal("Upserted", item.GetProperty("state").GetString());
        Assert.Equal(library, item.GetProperty("libraryId").GetGuid());
        string cursor = first.RootElement.GetProperty("nextCursor").GetString()!;
        await ExecuteAsync("DELETE FROM libraries.library_memberships WHERE library_id=@library", ("library", library));
        using HttpResponseMessage changes = await GetAsync(client, cookie, "?cursor=" + cursor);
        Assert.Equal(HttpStatusCode.OK, changes.StatusCode);
        using JsonDocument second = await ReadJsonAsync(changes);
        Assert.Equal("Changes", second.RootElement.GetProperty("phase").GetString());
        JsonElement removed = Assert.Single(second.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("Removed", removed.GetProperty("state").GetString());
        Assert.Equal("2", removed.GetProperty("version").GetString());
        Assert.Equal(3, removed.EnumerateObject().Count());
        Assert.False(removed.TryGetProperty("library", out _));
        Assert.False(second.RootElement.GetProperty("hasMore").GetBoolean());
        DateTimeOffset expiry = second.RootElement.GetProperty("offlineAccessExpiresAt").GetDateTimeOffset();
        Assert.InRange(expiry - DateTimeOffset.UtcNow, TimeSpan.FromDays(30) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(30));
    }

    private HttpClient Client(WebApplicationFactory<Program>? source = null) => (source ?? factory)
        .CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
            AllowAutoRedirect = false,
        });

    private async Task<(Guid Account, string Cookie)> SetupAsync(HttpClient client)
    {
        string credential = await factory.IssueSetupCredentialAsync(CancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/setup/complete", new
        {
            credential,
            username = "Pull Reader",
            password = "correct horse battery staple 2026",
        }, CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response);
        return (body.RootElement.GetProperty("accountId").GetGuid(), cookie);
    }

    private async Task<Guid> SeedLibraryAsync(Guid account)
    {
        Guid library = Guid.NewGuid();
        await ExecuteAsync("""
            INSERT INTO libraries.libraries(id,name,description,created_by_account_id,creation_request_id,created_at,updated_at)
            VALUES(@library,'Private pull name','Private pull description',@account,@request,now(),now());
            INSERT INTO libraries.library_memberships(account_id,library_id,role,joined_at)
            VALUES(@account,@library,'Owner',now());
            """, ("account", account), ("library", library), ("request", Guid.NewGuid()));
        return library;
    }

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync(CancellationToken);
    }

    private async Task<HttpResponseMessage> GetAsync(HttpClient client, string? cookie = null, string query = "")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/sync/libraries" + query);
        if (cookie is not null) request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return await client.SendAsync(request, CancellationToken);
    }

    private async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(CancellationToken), cancellationToken: CancellationToken);

    private async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using JsonDocument body = await ReadJsonAsync(response);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.RootElement.GetProperty("traceId").GetString()));
    }
}
