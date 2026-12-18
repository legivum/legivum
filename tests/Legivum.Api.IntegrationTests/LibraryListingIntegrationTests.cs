using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryListingIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ListLibraries_IsMembershipScopedBoundedAndCursorStable()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid actorId, string cookie) = await CompleteSetupAsync(
            client,
            factory,
            timeout.Token);
        Guid otherId = Guid.CreateVersion7();
        Guid newest = Guid.CreateVersion7();
        Guid middle = Guid.CreateVersion7();
        Guid oldest = Guid.CreateVersion7();
        Guid hidden = Guid.CreateVersion7();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await SeedLibrariesAsync(
            factory.ConnectionString,
            actorId,
            otherId,
            [
                (newest, actorId, now.AddMinutes(-1), "Newest"),
                (middle, actorId, now.AddMinutes(-2), "Middle"),
                (oldest, actorId, now.AddMinutes(-3), "Oldest"),
                (hidden, otherId, now, "Hidden"),
            ],
            timeout.Token);

        using HttpResponseMessage firstPage = await GetAsync(
            client,
            "/api/v1/libraries?limit=2",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, firstPage.StatusCode);
        Assert.True(firstPage.Headers.CacheControl?.NoStore);
        using JsonDocument firstBody = await ReadJsonAsync(firstPage, timeout.Token);
        JsonElement[] firstItems = firstBody.RootElement
            .GetProperty("items")
            .EnumerateArray()
            .ToArray();
        Assert.Equal([newest, middle], ReadIds(firstItems));
        Assert.All(
            firstItems,
            item => Assert.Equal("Owner", item.GetProperty("role").GetString()));
        Assert.All(
            firstItems,
            item => Assert.False(item.GetProperty("isVisibleOnProfile").GetBoolean()));
        string cursor = Assert.IsType<string>(
            firstBody.RootElement.GetProperty("nextCursor").GetString());

        using HttpResponseMessage secondPage = await GetAsync(
            client,
            $"/api/v1/libraries?limit=2&cursor={Uri.EscapeDataString(cursor)}",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, secondPage.StatusCode);
        using JsonDocument secondBody = await ReadJsonAsync(secondPage, timeout.Token);
        JsonElement[] secondItems = secondBody.RootElement
            .GetProperty("items")
            .EnumerateArray()
            .ToArray();
        Assert.Equal([oldest], ReadIds(secondItems));
        Assert.Equal(JsonValueKind.Null, secondBody.RootElement.GetProperty("nextCursor").ValueKind);
        Assert.DoesNotContain(hidden, ReadIds(firstItems).Concat(ReadIds(secondItems)));

        char replacement = cursor[^1] == 'A' ? 'B' : 'A';
        string tampered = cursor[..^1] + replacement;
        using HttpResponseMessage tamperedResponse = await GetAsync(
            client,
            $"/api/v1/libraries?cursor={Uri.EscapeDataString(tampered)}",
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            tamperedResponse,
            HttpStatusCode.BadRequest,
            "legivum.libraries.cursor_invalid",
            timeout.Token);

        using HttpResponseMessage invalidLimit = await GetAsync(
            client,
            "/api/v1/libraries?limit=51",
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            invalidLimit,
            HttpStatusCode.BadRequest,
            "legivum.libraries.limit_invalid",
            timeout.Token);

        // Another account's library cannot be read directly either.
        using (HttpResponseMessage foreign = await GetAsync(
            client,
            $"/api/v1/libraries/{hidden:D}",
            cookie,
            timeout.Token))
        {
            await AssertProblemAsync(
                foreign,
                HttpStatusCode.NotFound,
                "legivum.libraries.not_found",
                timeout.Token);
        }

        using HttpResponseMessage anonymous = await GetAsync(
            client,
            "/api/v1/libraries",
            cookie: string.Empty,
            timeout.Token);
        await AssertProblemAsync(
            anonymous,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
    }

    private static async Task<(Guid AccountId, string Cookie)> CompleteSetupAsync(
        HttpClient client,
        IdentityAccessWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username = "ListingOwner",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (body.RootElement.GetProperty("accountId").GetGuid(), cookie);
    }

    private static async Task SeedLibrariesAsync(
        string connectionString,
        Guid actorId,
        Guid otherId,
        IEnumerable<(Guid Id, Guid AccountId, DateTimeOffset JoinedAt, string Name)> libraries,
        CancellationToken cancellationToken)
    {
        const string accountSql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@id, 'HiddenOwner', 'HIDDENOWNER', 'Active', FALSE,
                 @security_stamp, NOW(), NOW());
            """;
        const string librarySql = """
            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id,
                 created_at, updated_at)
            VALUES (@id, @name, @account_id, @request_id, @joined_at, @joined_at);
            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at)
            VALUES (@id, @account_id, 'Owner', @joined_at);
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using (var accountCommand = new NpgsqlCommand(accountSql, connection))
        {
            accountCommand.Parameters.AddWithValue("id", otherId);
            accountCommand.Parameters.AddWithValue("security_stamp", Guid.NewGuid());
            await accountCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach ((Guid id, Guid accountId, DateTimeOffset joinedAt, string name) in libraries)
        {
            Assert.True(accountId == actorId || accountId == otherId);
            await using var command = new NpgsqlCommand(librarySql, connection);
            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("name", name);
            command.Parameters.AddWithValue("account_id", accountId);
            command.Parameters.AddWithValue("request_id", Guid.NewGuid());
            command.Parameters.AddWithValue("joined_at", joinedAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string path,
        string cookie,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }
        return client.SendAsync(request, cancellationToken);
    }

    private static Guid[] ReadIds(IEnumerable<JsonElement> items) =>
        [.. items.Select(item => item.GetProperty("id").GetGuid())];

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code,
        CancellationToken cancellationToken)
    {
        Assert.Equal(status, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));
}
