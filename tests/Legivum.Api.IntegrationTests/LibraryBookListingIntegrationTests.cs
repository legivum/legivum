using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryBookListingIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ListBooks_IsMembershipScopedBoundedAndCursorStable()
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
            "Visible",
            timeout.Token);
        Guid hiddenLibraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            "Hidden",
            timeout.Token);
        Guid emptyLibraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            "Empty",
            timeout.Token);

        await AssertOrdersAsync(client, cookie, csrf, timeout.Token);

        Guid oldest = await AddBookAsync(
            client,
            libraryId,
            cookie,
            csrf,
            "Oldest",
            "Author One",
            timeout.Token);
        await Task.Delay(2, timeout.Token);
        Guid middle = await AddBookAsync(
            client,
            libraryId,
            cookie,
            csrf,
            "Middle",
            "Author Two",
            timeout.Token);
        await Task.Delay(2, timeout.Token);
        Guid newest = await AddBookAsync(
            client,
            libraryId,
            cookie,
            csrf,
            "Newest",
            "Author Three",
            timeout.Token,
            pageCount: 416,
            publicationYear: 1993);
        Guid hidden = await AddBookAsync(
            client,
            hiddenLibraryId,
            cookie,
            csrf,
            "Hidden Book",
            "Hidden Author",
            timeout.Token);

        await SetRoleAsync(
            factory.ConnectionString,
            libraryId,
            "Viewer",
            timeout.Token);
        using HttpResponseMessage first = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/books?limit=2",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Headers.CacheControl?.NoStore);
        using JsonDocument firstBody = await ReadJsonAsync(first, timeout.Token);
        JsonElement[] firstItems = firstBody.RootElement
            .GetProperty("items")
            .EnumerateArray()
            .ToArray();
        Assert.Equal([newest, middle], ReadIds(firstItems));
        Assert.Equal(["Newest", "Middle"], ReadTitles(firstItems));
        Assert.All(firstItems, item =>
            Assert.False(item.GetProperty("canEditMetadata").GetBoolean()));
        Assert.Equal(
            ["Author Three"],
            firstItems[0].GetProperty("authors").EnumerateArray()
                .Select(value => value.GetString()));
        // The edition's extent is listed so a shelf can size each spine.
        Assert.Equal(416, firstItems[0].GetProperty("pageCount").GetInt32());
        Assert.Equal(1993, firstItems[0].GetProperty("publicationYear").GetInt32());
        Assert.Equal(
            JsonValueKind.Null,
            firstItems[1].GetProperty("publicationYear").ValueKind);
        Assert.Equal(
            JsonValueKind.Null,
            firstItems[1].GetProperty("pageCount").ValueKind);
        Assert.All(firstItems, item =>
            Assert.Equal(
                JsonValueKind.Null,
                item.GetProperty("durationSeconds").ValueKind));
        string cursor = Assert.IsType<string>(
            firstBody.RootElement.GetProperty("nextCursor").GetString());

        using HttpResponseMessage second = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/books?limit=2&cursor={Uri.EscapeDataString(cursor)}",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using JsonDocument secondBody = await ReadJsonAsync(second, timeout.Token);
        JsonElement[] secondItems = secondBody.RootElement
            .GetProperty("items")
            .EnumerateArray()
            .ToArray();
        Assert.Equal([oldest], ReadIds(secondItems));
        Assert.Equal(JsonValueKind.Null, secondBody.RootElement.GetProperty("nextCursor").ValueKind);
        Assert.DoesNotContain(hidden, ReadIds(firstItems).Concat(ReadIds(secondItems)));

        using HttpResponseMessage empty = await GetAsync(
            client,
            $"/api/v1/libraries/{emptyLibraryId:D}/books",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        using JsonDocument emptyBody = await ReadJsonAsync(empty, timeout.Token);
        Assert.Empty(emptyBody.RootElement.GetProperty("items").EnumerateArray());

        // One library reads directly, with the caller's role and its active
        // books; the list carries the same count.
        using (HttpResponseMessage single = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}",
            cookie,
            timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, single.StatusCode);
            Assert.True(single.Headers.CacheControl?.NoStore);
            using JsonDocument body = await ReadJsonAsync(single, timeout.Token);
            Assert.Equal(libraryId, body.RootElement.GetProperty("id").GetGuid());
            Assert.Equal("Viewer", body.RootElement.GetProperty("role").GetString());
            Assert.Equal(3, body.RootElement.GetProperty("activeBookCount").GetInt32());
        }
        using (HttpResponseMessage libraries = await GetAsync(
            client,
            "/api/v1/libraries",
            cookie,
            timeout.Token))
        {
            using JsonDocument body = await ReadJsonAsync(libraries, timeout.Token);
            Dictionary<Guid, int> counts = body.RootElement.GetProperty("items")
                .EnumerateArray()
                .ToDictionary(
                    item => item.GetProperty("id").GetGuid(),
                    item => item.GetProperty("activeBookCount").GetInt32());
            Assert.Equal(3, counts[libraryId]);
            Assert.Equal(0, counts[emptyLibraryId]);
            Assert.Equal(1, counts[hiddenLibraryId]);
        }
        using (HttpResponseMessage stranger = await GetAsync(
            client,
            $"/api/v1/libraries/{Guid.CreateVersion7():D}",
            cookie,
            timeout.Token))
        {
            await AssertProblemAsync(
                stranger,
                HttpStatusCode.NotFound,
                "legivum.libraries.not_found",
                timeout.Token);
        }
        using (HttpResponseMessage anonymousSingle = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}",
            string.Empty,
            timeout.Token))
        {
            await AssertProblemAsync(
                anonymousSingle,
                HttpStatusCode.Unauthorized,
                "legivum.identity.unauthorized",
                timeout.Token);
        }

        char replacement = cursor[^1] == 'A' ? 'B' : 'A';
        using HttpResponseMessage tampered = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/books?cursor={cursor[..^1]}{replacement}",
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            tampered,
            HttpStatusCode.BadRequest,
            "legivum.libraries.book_cursor_invalid",
            timeout.Token);

        using HttpResponseMessage invalidLimit = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/books?limit=51",
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            invalidLimit,
            HttpStatusCode.BadRequest,
            "legivum.libraries.book_limit_invalid",
            timeout.Token);

        using HttpResponseMessage noMembership = await GetAsync(
            client,
            $"/api/v1/libraries/{Guid.CreateVersion7():D}/books",
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            noMembership,
            HttpStatusCode.NotFound,
            "legivum.libraries.not_found",
            timeout.Token);

        using HttpResponseMessage anonymous = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/books",
            cookie: string.Empty,
            timeout.Token);
        await AssertProblemAsync(
            anonymous,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
    }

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
                username = "BookLister",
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
        string name,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/libraries")
        {
            Content = JsonContent.Create(new { name }),
        };
        AddMutationHeaders(request, cookie, csrf);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task AssertOrdersAsync(
        HttpClient client,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, "Sorted", cancellationToken);
        foreach ((string title, string author, string? publisher, int? year) in new[]
        {
            ("Şeker Portakalı", "José Mauro de Vasconcelos", (string?)"Can Yayınları", (int?)1983),
            ("Çalıkuşu", "Reşat Nuri Güntekin", "İnkılâp", 1922),
            ("Devlet", "Platon", "İş Bankası", 2006),
            ("Aylak Adam", "Yusuf Atılgan", "Can Yayınları", 2017),
            ("Zabit", "", null, null),
        })
        {
            await AddBookAsync(
                client, libraryId, cookie, csrf, title, author, cancellationToken,
                publicationYear: year, publisher: publisher);
        }

        foreach ((string sort, string[] expected) in new[]
        {
            ("Newest", new[] { "Zabit", "Aylak Adam", "Devlet", "Çalıkuşu", "Şeker Portakalı" }),
            ("Title", ["Aylak Adam", "Çalıkuşu", "Devlet", "Şeker Portakalı", "Zabit"]),
            // Atılgan, Güntekin, Platon, Vasconcelos; then the one without an author.
            ("Author", ["Aylak Adam", "Çalıkuşu", "Devlet", "Şeker Portakalı", "Zabit"]),
            // Two of one publisher go by title.
            ("Publisher", ["Aylak Adam", "Şeker Portakalı", "Çalıkuşu", "Devlet", "Zabit"]),
            ("Year", ["Aylak Adam", "Devlet", "Şeker Portakalı", "Çalıkuşu", "Zabit"]),
        })
        {
            var titles = new List<string?>();
            string? cursor = null;
            do
            {
                using HttpResponseMessage page = await GetAsync(
                    client,
                    $"/api/v1/libraries/{libraryId:D}/books?limit=2&sort={sort}" +
                    (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"),
                    cookie,
                    cancellationToken);
                Assert.Equal(HttpStatusCode.OK, page.StatusCode);
                using JsonDocument body = await ReadJsonAsync(page, cancellationToken);
                titles.AddRange(ReadTitles(body.RootElement.GetProperty("items").EnumerateArray().ToArray()));
                cursor = body.RootElement.GetProperty("nextCursor").GetString();
                if (sort == "Title" && cursor is not null)
                {
                    // A cursor does not continue another order.
                    using HttpResponseMessage mixed = await GetAsync(
                        client,
                        $"/api/v1/libraries/{libraryId:D}/books?sort=Author&cursor={Uri.EscapeDataString(cursor)}",
                        cookie,
                        cancellationToken);
                    await AssertProblemAsync(
                        mixed,
                        HttpStatusCode.BadRequest,
                        "legivum.libraries.book_cursor_invalid",
                        cancellationToken);
                }
            }
            while (cursor is not null && titles.Count < 10);
            Assert.Equal(expected, titles);
        }

        using HttpResponseMessage unknown = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/books?sort=1",
            cookie,
            cancellationToken);
        await AssertProblemAsync(
            unknown,
            HttpStatusCode.BadRequest,
            "legivum.libraries.book_sort_invalid",
            cancellationToken);
    }

    private static async Task<Guid> AddBookAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        string title,
        string author,
        CancellationToken cancellationToken,
        int? pageCount = null,
        int? publicationYear = null,
        string? publisher = null)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books")
        {
            Content = JsonContent.Create(new
            {
                title,
                authors = author.Length == 0 ? null : new[] { author },
                format = "Print",
                copyMedium = "Physical",
                pageCount,
                publicationYear,
                publisher,
            }),
        };
        AddMutationHeaders(request, cookie, csrf);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static void AddMutationHeaders(
        HttpRequestMessage request,
        string cookie,
        string csrf)
    {
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
    }

    private static async Task SetRoleAsync(
        string connectionString,
        Guid libraryId,
        string role,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE libraries.library_memberships SET role = @role WHERE library_id = @library_id;",
            connection);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("library_id", libraryId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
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

    private static string[] ReadTitles(IEnumerable<JsonElement> items) =>
        [
            .. items.Select(item => Assert.IsType<string>(
                item.GetProperty("title").GetString())),
        ];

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
