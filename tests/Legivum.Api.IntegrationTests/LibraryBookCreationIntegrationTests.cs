using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryBookCreationIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task AddBook_IsAtomicAuthorizedCanonicalAndIdempotent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (string cookie, string csrf) = await CompleteSetupAsync(
            client,
            factory,
            timeout.Token);
        Guid libraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            timeout.Token);
        Guid requestId = Guid.NewGuid();

        string anonymousCookie = string.Join(
            "; ",
            cookie.Split("; ", StringSplitOptions.RemoveEmptyEntries)
                .Where(pair => !pair.StartsWith(
                    "legivum_session=",
                    StringComparison.Ordinal)));
        using HttpResponseMessage anonymous = await SendAddAsync(
            client,
            libraryId,
            anonymousCookie,
            csrf,
            Guid.NewGuid(),
            BookBody(title: "Anonymous rejected"),
            timeout.Token);
        await AssertProblemAsync(
            anonymous,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);

        using HttpResponseMessage missingCsrf = await SendAddAsync(
            client,
            libraryId,
            cookie,
            csrf: null,
            requestId,
            BookBody(),
            timeout.Token);
        await AssertProblemAsync(
            missingCsrf,
            HttpStatusCode.BadRequest,
            "legivum.libraries.csrf_invalid",
            timeout.Token);

        using HttpResponseMessage created = await SendAddAsync(
            client,
            libraryId,
            cookie,
            csrf,
            requestId,
            BookBody(),
            timeout.Token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        using JsonDocument createdBody = await ReadJsonAsync(created, timeout.Token);
        Guid copyId = createdBody.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(libraryId, createdBody.RootElement.GetProperty("libraryId").GetGuid());
        Assert.Equal("Print", createdBody.RootElement.GetProperty("format").GetString());
        Assert.Equal("Physical", createdBody.RootElement.GetProperty("medium").GetString());
        Assert.Equal("Active", createdBody.RootElement.GetProperty("state").GetString());
        Assert.True(createdBody.RootElement.GetProperty("hideFromPublic").GetBoolean());
        Assert.Equal(
            new GraphCounts(1, 2, 1, 3, 2, 1, 1, 1, 1),
            await ReadGraphCountsAsync(factory.ConnectionString, libraryId, timeout.Token));

        using HttpResponseMessage replay = await SendAddAsync(
            client,
            libraryId,
            cookie,
            csrf,
            requestId,
            BookBody(
                title: "Devlet",
                titleLanguage: "tr-Latn-TR",
                isbn: "9780306406157"),
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using JsonDocument replayBody = await ReadJsonAsync(replay, timeout.Token);
        Assert.Equal(copyId, replayBody.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(
            new GraphCounts(1, 2, 1, 3, 2, 1, 1, 1, 1),
            await ReadGraphCountsAsync(factory.ConnectionString, libraryId, timeout.Token));

        using HttpResponseMessage conflict = await SendAddAsync(
            client,
            libraryId,
            cookie,
            csrf,
            requestId,
            BookBody(title: "Different"),
            timeout.Token);
        await AssertProblemAsync(
            conflict,
            HttpStatusCode.Conflict,
            "legivum.libraries.idempotency_conflict",
            timeout.Token);

        Guid otherLibraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            timeout.Token);
        using HttpResponseMessage crossLibraryConflict = await SendAddAsync(
            client,
            otherLibraryId,
            cookie,
            csrf,
            requestId,
            BookBody(),
            timeout.Token);
        await AssertProblemAsync(
            crossLibraryConflict,
            HttpStatusCode.Conflict,
            "legivum.libraries.idempotency_conflict",
            timeout.Token);
        Assert.Equal(
            new GraphCounts(0, 0, 0, 0, 0, 0, 0, 0, 0),
            await ReadGraphCountsAsync(
                factory.ConnectionString,
                otherLibraryId,
                timeout.Token));

        using HttpResponseMessage minimumBody = await SendAddAsync(
            client,
            otherLibraryId,
            cookie,
            csrf,
            Guid.NewGuid(),
            new
            {
                title = "Minimum book",
                format = "Print",
                copyMedium = "Physical",
            },
            timeout.Token);
        Assert.Equal(HttpStatusCode.Created, minimumBody.StatusCode);
        Assert.Equal(
            new GraphCounts(1, 1, 1, 0, 0, 0, 0, 1, 1),
            await ReadGraphCountsAsync(
                factory.ConnectionString,
                otherLibraryId,
                timeout.Token));

        using HttpResponseMessage invalid = await SendAddAsync(
            client,
            libraryId,
            cookie,
            csrf,
            Guid.NewGuid(),
            BookBody(isbn: "9780306406158"),
            timeout.Token);
        await AssertProblemAsync(
            invalid,
            HttpStatusCode.BadRequest,
            "legivum.libraries.book_invalid",
            timeout.Token);
        Assert.Equal(
            new GraphCounts(1, 2, 1, 3, 2, 1, 1, 1, 1),
            await ReadGraphCountsAsync(factory.ConnectionString, libraryId, timeout.Token));

        await SetRoleAsync(factory.ConnectionString, libraryId, "Viewer", timeout.Token);
        using HttpResponseMessage viewer = await SendAddAsync(
            client,
            libraryId,
            cookie,
            csrf,
            Guid.NewGuid(),
            BookBody(title: "Viewer rejected"),
            timeout.Token);
        await AssertProblemAsync(
            viewer,
            HttpStatusCode.Forbidden,
            "legivum.libraries.book_add_forbidden",
            timeout.Token);
        await SetRoleAsync(factory.ConnectionString, libraryId, "Owner", timeout.Token);

        using HttpResponseMessage memberless = await SendAddAsync(
            client,
            Guid.CreateVersion7(),
            cookie,
            csrf,
            Guid.NewGuid(),
            BookBody(title: "Hidden"),
            timeout.Token);
        await AssertProblemAsync(
            memberless,
            HttpStatusCode.NotFound,
            "legivum.libraries.not_found",
            timeout.Token);

        Guid raceKey = Guid.NewGuid();
        Task<HttpResponseMessage>[] attempts =
        [
            SendAddAsync(
                client,
                libraryId,
                cookie,
                csrf,
                raceKey,
                BookBody(title: "Concurrent", originalTitle: null, isbn: null),
                timeout.Token),
            SendAddAsync(
                client,
                libraryId,
                cookie,
                csrf,
                raceKey,
                BookBody(title: "Concurrent", originalTitle: null, isbn: null),
                timeout.Token),
        ];
        HttpResponseMessage[] raceResponses = await Task.WhenAll(attempts);
        try
        {
            Assert.Single(raceResponses, response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(raceResponses, response => response.StatusCode == HttpStatusCode.OK);
            Guid[] ids = await Task.WhenAll(raceResponses.Select(async response =>
            {
                using JsonDocument body = await ReadJsonAsync(response, timeout.Token);
                return body.RootElement.GetProperty("id").GetGuid();
            }));
            Assert.Single(ids.Distinct());
        }
        finally
        {
            foreach (HttpResponseMessage response in raceResponses)
            {
                response.Dispose();
            }
        }
        Assert.Equal(
            new GraphCounts(2, 3, 2, 6, 4, 2, 1, 2, 2),
            await ReadGraphCountsAsync(factory.ConnectionString, libraryId, timeout.Token));

        await DeleteMembershipAsync(factory.ConnectionString, libraryId, timeout.Token);
        using HttpResponseMessage revokedReplay = await SendAddAsync(
            client,
            libraryId,
            cookie,
            csrf,
            requestId,
            BookBody(),
            timeout.Token);
        await AssertProblemAsync(
            revokedReplay,
            HttpStatusCode.NotFound,
            "legivum.libraries.not_found",
            timeout.Token);
    }

    private static object BookBody(
        string title = "  Devlet  ",
        string? titleLanguage = "TR-latn-tr",
        string? originalTitle = "Politeia",
        string? isbn = "978-0-306-40615-7",
        bool hideFromPublic = true) =>
        new
        {
            title,
            titleLanguage,
            originalTitle,
            originalTitleLanguage = originalTitle is null ? null : "gr",
            subtitle = "Bir inceleme",
            editionLanguage = "tr",
            publisher = "Test Press",
            publicationPlace = "Test City",
            publicationYear = 2026,
            editionNumber = 2,
            editionStatement = "Second edition",
            isbn,
            pageCount = 320,
            authors = new[] { "  Platon  ", "Second Author" },
            translators = new[] { "Translator" },
            format = "Print",
            copyMedium = "Physical",
            hideFromPublic,
            ownerAccountId = Guid.NewGuid(),
            state = "Archived",
            scope = "Shared",
        };

    private static async Task<(string Cookie, string Csrf)> CompleteSetupAsync(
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
                username = "BookOwner",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (
            cookie,
            Assert.IsType<string>(body.RootElement.GetProperty("csrfToken").GetString()));
    }

    private static async Task<Guid> CreateLibraryAsync(
        HttpClient client,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/libraries")
        {
            Content = JsonContent.Create(new { name = "Books" }),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> SendAddAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string? csrf,
        Guid requestId,
        object body,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        request.Headers.TryAddWithoutValidation("Idempotency-Key", requestId.ToString("D"));
        return client.SendAsync(request, cancellationToken);
    }

    private static async Task SetRoleAsync(
        string connectionString,
        Guid libraryId,
        string role,
        CancellationToken cancellationToken) =>
        await ExecuteAsync(
            connectionString,
            "UPDATE libraries.library_memberships SET role = @role WHERE library_id = @library_id;",
            libraryId,
            role,
            cancellationToken);

    private static async Task DeleteMembershipAsync(
        string connectionString,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        await ExecuteAsync(
            connectionString,
            "DELETE FROM libraries.library_memberships WHERE library_id = @library_id;",
            libraryId,
            role: null,
            cancellationToken);

    private static async Task ExecuteAsync(
        string connectionString,
        string sql,
        Guid libraryId,
        string? role,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        if (role is not null)
        {
            command.Parameters.AddWithValue("role", role);
        }
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task<GraphCounts> ReadGraphCountsAsync(
        string connectionString,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                (SELECT count(*) FROM catalog.works
                 WHERE owner_library_id = @library_id
                   AND scope = 'Library' AND provenance = 'Manual'),
                (SELECT count(*) FROM catalog.work_titles WHERE scope_key = @library_id),
                (SELECT count(*) FROM catalog.editions
                 WHERE owner_library_id = @library_id
                   AND scope = 'Library' AND provenance = 'Manual'),
                (SELECT count(*) FROM catalog.contributors
                 WHERE owner_library_id = @library_id
                   AND scope = 'Library' AND provenance = 'Manual'),
                (SELECT count(*) FROM catalog.work_contributions WHERE scope_key = @library_id),
                (SELECT count(*) FROM catalog.edition_contributions WHERE scope_key = @library_id),
                (SELECT count(*) FROM catalog.edition_identifiers WHERE scope_key = @library_id),
                (SELECT count(*) FROM catalog.library_editions WHERE library_id = @library_id),
                (SELECT count(*) FROM libraries.copies
                 WHERE library_id = @library_id AND state = 'Active');
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return new GraphCounts(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetInt32(3),
            reader.GetInt32(4),
            reader.GetInt32(5),
            reader.GetInt32(6),
            reader.GetInt32(7),
            reader.GetInt32(8));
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
        Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));

    private sealed record GraphCounts(
        int Works,
        int Titles,
        int Editions,
        int Contributors,
        int Authors,
        int Translators,
        int Isbns,
        int Bindings,
        int Copies);
}
