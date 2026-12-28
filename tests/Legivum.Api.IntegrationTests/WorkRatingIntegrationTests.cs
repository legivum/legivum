using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class WorkRatingIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private static readonly string[] Author = ["Sabahattin Ali"];

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Rating_IsPrivateReplaceableAndRemovable()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        var session = await SignInAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(session, timeout.Token);
        (Guid copyId, Guid catalogEntryId, Guid workId) =
            await AddBookAsync(session, libraryId, timeout.Token);
        string path = $"/api/v1/work-ratings/{workId:D}";
        string states = $"/api/v1/reading-states?workIds={workId:D}";

        // Another member rated the same book; that never shows here.
        Guid otherAccountId = Guid.CreateVersion7();
        await InsertRatingAsync(otherAccountId, workId, 2, timeout.Token);
        using (JsonDocument none = await session.ReadAsync(states, timeout.Token))
        {
            Assert.Empty(none.RootElement.GetProperty("items").EnumerateArray());
        }

        // Rated without having been read.
        using (HttpResponseMessage rated = await session.SendAsync(
            HttpMethod.Put, path, new { stars = 2.5 }, timeout.Token))
        {
            await AssertRatingAsync(rated, 2.5m, 1, timeout.Token);
        }
        using (JsonDocument body = await session.ReadAsync(states, timeout.Token))
        {
            JsonElement state = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(workId, state.GetProperty("workId").GetGuid());
            Assert.Equal(JsonValueKind.Null, state.GetProperty("readingId").ValueKind);
            Assert.False(state.GetProperty("hasCompleted").GetBoolean());
            Assert.Equal(2.5m, state.GetProperty("rating").GetProperty("stars").GetDecimal());
        }
        using (JsonDocument readings = await session.ReadAsync("/api/v1/readings", timeout.Token))
        {
            Assert.Empty(readings.RootElement.GetProperty("items").EnumerateArray());
        }

        // The same request again, as after a lost answer.
        using (HttpResponseMessage repeated = await session.SendAsync(
            HttpMethod.Put, path, new { stars = 2.5 }, timeout.Token))
        {
            await AssertRatingAsync(repeated, 2.5m, 1, timeout.Token);
        }
        // Another value needs to know what it replaces.
        using (HttpResponseMessage blind = await session.SendAsync(
            HttpMethod.Put, path, new { stars = 4 }, timeout.Token))
        {
            await AssertProblemAsync(
                blind, HttpStatusCode.Conflict, "legivum.reading.revision_conflict", timeout.Token);
        }
        using (HttpResponseMessage replaced = await session.SendAsync(
            HttpMethod.Put, path, new { stars = 4.5, expectedRevision = 1 }, timeout.Token))
        {
            await AssertRatingAsync(replaced, 4.5m, 2, timeout.Token);
        }
        Assert.Equal(18, await ReadQuarterStarsAsync(session.AccountId, workId, timeout.Token));

        foreach (object invalid in new object[]
        {
            new { stars = 0, expectedRevision = 2 },
            new { stars = 5.25, expectedRevision = 2 },
            new { stars = 3.3, expectedRevision = 2 },
            new { stars = 3, expectedRevision = 0 },
        })
        {
            using HttpResponseMessage rejected = await session.SendAsync(
                HttpMethod.Put, path, invalid, timeout.Token);
            await AssertProblemAsync(
                rejected, HttpStatusCode.BadRequest, "legivum.reading.invalid_request", timeout.Token);
        }

        // Read or not, the rating follows the work into the reading's own pages.
        using (HttpResponseMessage read = await session.SendAsync(
            HttpMethod.Post,
            "/api/v1/readings",
            new { targetKind = "LibraryCatalogEntry", targetId = catalogEntryId, copyId, status = "Completed" },
            timeout.Token))
        {
            Assert.Equal(HttpStatusCode.Created, read.StatusCode);
            using JsonDocument detail = await ReadJsonAsync(read, timeout.Token);
            Assert.Equal(4.5m, detail.RootElement.GetProperty("rating").GetProperty("stars").GetDecimal());
        }

        // Archiving the copy, and even leaving the library, keeps it.
        using (HttpResponseMessage archived = await session.SendAsync(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}/archive",
            new { expectedRevision = 1 },
            timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        }
        using (JsonDocument list = await session.ReadAsync("/api/v1/readings", timeout.Token))
        {
            JsonElement item = Assert.Single(list.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(4.5m, item.GetProperty("rating").GetProperty("stars").GetDecimal());
            Assert.Equal(2, item.GetProperty("rating").GetProperty("revision").GetInt64());
        }

        using (HttpResponseMessage stale = await session.SendAsync(
            HttpMethod.Delete, $"{path}?expectedRevision=1", null, timeout.Token))
        {
            await AssertProblemAsync(
                stale, HttpStatusCode.Conflict, "legivum.reading.revision_conflict", timeout.Token);
        }
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpResponseMessage removed = await session.SendAsync(
                HttpMethod.Delete, $"{path}?expectedRevision=2", null, timeout.Token);
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }
        using (JsonDocument body = await session.ReadAsync(states, timeout.Token))
        {
            JsonElement state = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, state.GetProperty("rating").ValueKind);
            Assert.True(state.GetProperty("hasCompleted").GetBoolean());
        }
        Assert.Equal(2, await ReadQuarterStarsAsync(otherAccountId, workId, timeout.Token));

        // A book in a library this account is not a member of.
        Guid foreignLibraryId = await CreateLibraryAsync(session, timeout.Token);
        (_, _, Guid foreignWorkId) = await AddBookAsync(session, foreignLibraryId, timeout.Token);
        await ExecuteAsync(
            "DELETE FROM libraries.library_memberships WHERE library_id = @id;",
            timeout.Token,
            ("id", foreignLibraryId));
        foreach (Guid hidden in new[] { foreignWorkId, Guid.CreateVersion7() })
        {
            using HttpResponseMessage refused = await session.SendAsync(
                HttpMethod.Put, $"/api/v1/work-ratings/{hidden:D}", new { stars = 3 }, timeout.Token);
            await AssertProblemAsync(
                refused, HttpStatusCode.NotFound, "legivum.reading.not_found", timeout.Token);
        }

        // Neither signed out nor without the request token.
        using (HttpResponseMessage noToken = await session.SendAsync(
            HttpMethod.Put, path, new { stars = 3 }, timeout.Token, csrf: false))
        {
            await AssertProblemAsync(
                noToken, HttpStatusCode.BadRequest, "legivum.reading.csrf_invalid", timeout.Token);
        }
        using HttpResponseMessage signedOut = await client.GetAsync(states, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
    }

    private sealed record Session(HttpClient Client, Guid AccountId, string Cookie, string Csrf)
    {
        internal async Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string path,
            object? content,
            CancellationToken cancellationToken,
            bool csrf = true)
        {
            using var request = new HttpRequestMessage(method, path)
            {
                Content = content is null ? null : JsonContent.Create(content),
            };
            request.Headers.TryAddWithoutValidation("Cookie", Cookie);
            request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
            if (csrf)
            {
                request.Headers.TryAddWithoutValidation("X-CSRF-Token", Csrf);
            }
            return await Client.SendAsync(request, cancellationToken);
        }

        internal async Task<JsonDocument> ReadAsync(string path, CancellationToken cancellationToken)
        {
            using HttpResponseMessage response = await SendAsync(
                HttpMethod.Get, path, null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await ReadJsonAsync(response, cancellationToken);
        }
    }

    private async Task<Session> SignInAsync(HttpClient client, CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new { credential, username = "Rater", password = "correct horse battery staple 2026" },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return new Session(
            client,
            body.RootElement.GetProperty("accountId").GetGuid(),
            cookie,
            body.RootElement.GetProperty("csrfToken").GetString()!);
    }

    private static async Task<Guid> CreateLibraryAsync(
        Session session,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await session.SendAsync(
            HttpMethod.Post, "/api/v1/libraries", new { name = "Rated library" }, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<(Guid CopyId, Guid CatalogEntryId, Guid WorkId)> AddBookAsync(
        Session session,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await session.SendAsync(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books",
            new
            {
                title = "Kürk Mantolu Madonna",
                authors = Author,
                format = "Print",
                copyMedium = "Physical",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        Guid copyId = body.RootElement.GetProperty("id").GetGuid();
        using JsonDocument copy = await session.ReadAsync(
            $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}",
            cancellationToken);
        return (
            copyId,
            body.RootElement.GetProperty("catalogEntryId").GetGuid(),
            copy.RootElement.GetProperty("edition").GetProperty("workId").GetGuid());
    }

    private Task InsertRatingAsync(
        Guid accountId,
        Guid workId,
        short quarterStars,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            """
            INSERT INTO reading.ratings
                (id, account_id, work_id, quarter_stars, revision, created_at, updated_at)
            VALUES (@id, @account_id, @work_id, @quarter_stars, 1, NOW(), NOW());
            """,
            cancellationToken,
            ("id", Guid.CreateVersion7()),
            ("account_id", accountId),
            ("work_id", workId),
            ("quarter_stars", quarterStars));

    private async Task<int> ReadQuarterStarsAsync(
        Guid accountId,
        Guid workId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT quarter_stars::int FROM reading.ratings WHERE account_id = @account_id AND work_id = @work_id;",
            connection);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("work_id", workId);
        return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task ExecuteAsync(
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task AssertRatingAsync(
        HttpResponseMessage response,
        decimal stars,
        long revision,
        CancellationToken cancellationToken)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(stars, body.RootElement.GetProperty("stars").GetDecimal());
        Assert.Equal(revision, body.RootElement.GetProperty("revision").GetInt64());
    }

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
        (await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken))!;
}
