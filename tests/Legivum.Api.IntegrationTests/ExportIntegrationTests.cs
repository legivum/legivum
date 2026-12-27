using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class ExportIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private static readonly string[] Author = ["Reşat Nuri Güntekin"];
    private static readonly string[] Shelf = ["Salon", "Üst raf"];
    private static readonly string[] Names = ["Roman", "Türk edebiyatı"];

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Export_GivesEverythingToWhoRunsTheLibraryAndReadingsToTheirReader()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        Session session = await SignInAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(session, timeout.Token);
        string library = $"/api/v1/libraries/{libraryId:D}";
        Guid room = await CreateAsync(session, $"{library}/locations", new { name = Shelf[0] }, "id", timeout.Token);
        Guid shelf = await CreateAsync(
            session, $"{library}/locations", new { name = Shelf[1], parentLocationId = room }, "id", timeout.Token);
        Guid entryId = await CreateAsync(
            session,
            $"{library}/books",
            new
            {
                title = "Çalıkuşu",
                subtitle = "roman",
                originalTitle = "Çalıkuşu (ilk ad)",
                authors = Author,
                publisher = "İnkılâp",
                publicationPlace = "İstanbul",
                publicationYear = 1990,
                editionNumber = 12,
                seriesTitle = "Bütün eserleri",
                seriesNumber = "1",
                heightMillimetres = 195,
                pageCount = 400,
                format = "Print",
                copyMedium = "Physical",
                locationId = shelf,
                binding = "Paperback",
                note = "İmzalı; \"ilk\" satır\nikinci satır",
                acquiredOn = "2020-05-04",
            },
            "catalogEntryId",
            timeout.Token);
        using (HttpResponseMessage given = await session.SendAsync(
            HttpMethod.Put, $"{library}/catalog-entries/{entryId:D}/categories", new { names = Names }, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, given.StatusCode);
        }
        Guid archived = await CreateAsync(
            session, $"{library}/books", new { title = "Verildi", format = "EBook", copyMedium = "Digital" }, "id", timeout.Token);
        using (HttpResponseMessage gone = await session.SendAsync(
            HttpMethod.Post, $"{library}/copies/{archived:D}/archive", new { expectedRevision = 1 }, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, gone.StatusCode);
        }

        List<JsonElement> books = await ReadAllAsync(session, $"{library}/book-export?limit=1", timeout.Token);
        Assert.Equal(["Verildi", "Çalıkuşu"], books.Select(item => item.GetProperty("title").GetString()));
        Assert.Equal("Archived", books[0].GetProperty("state").GetString());
        Assert.Empty(books[0].GetProperty("location").EnumerateArray());
        JsonElement book = books[1];
        Assert.Equal(Author, Texts(book, "authors"));
        Assert.Equal(Shelf, Texts(book, "location"));
        Assert.Equal(Names, Texts(book, "categories"));
        foreach ((string name, string value) in new[]
        {
            ("subtitle", "roman"), ("originalTitle", "Çalıkuşu (ilk ad)"), ("publisher", "İnkılâp"),
            ("publicationPlace", "İstanbul"), ("publicationYear", "1990"), ("editionNumber", "12"),
            ("seriesTitle", "Bütün eserleri"), ("seriesNumber", "1"), ("heightMillimetres", "195"),
            ("pageCount", "400"), ("binding", "Paperback"), ("acquiredOn", "2020-05-04"),
            ("note", "İmzalı; \"ilk\" satır\nikinci satır"),
        })
        {
            Assert.Equal(value, book.GetProperty(name).ToString());
        }

        // Read twice, and once more in the trash of somebody else's history.
        Guid copyId = book.GetProperty("copyId").GetGuid();
        foreach (string status in new[] { "Completed", "Reading" })
        {
            using HttpResponseMessage started = await session.SendAsync(
                HttpMethod.Post,
                "/api/v1/readings",
                new { targetKind = "LibraryCatalogEntry", targetId = entryId, copyId, status },
                timeout.Token);
            Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        }
        List<JsonElement> readings = await ReadAllAsync(session, "/api/v1/reading-export?limit=1", timeout.Token);
        Assert.Equal(["Reading", "Completed"], readings.Select(item => item.GetProperty("status").GetString()));
        Assert.All(readings, item => Assert.Equal("Çalıkuşu", item.GetProperty("title").GetString()));

        foreach (string path in new[]
        {
            $"{library}/book-export?limit=0", $"{library}/book-export?limit=51", $"{library}/book-export?cursor=x",
            "/api/v1/reading-export?limit=51", "/api/v1/reading-export?cursor=x",
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(session, path, timeout.Token));
        }
        foreach (string path in new[] { $"{library}/book-export", "/api/v1/reading-export" })
        {
            using HttpResponseMessage signedOut = await client.GetAsync(path, timeout.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        }

        // Others may look at the books but not take the library away.
        foreach ((string role, HttpStatusCode expected) in new[]
        {
            ("Viewer", HttpStatusCode.Forbidden), ("Editor", HttpStatusCode.Forbidden), ("Admin", HttpStatusCode.OK),
        })
        {
            await ExecuteAsync(
                $"UPDATE libraries.library_memberships SET role = '{role}' WHERE library_id = @id;",
                libraryId,
                timeout.Token);
            Assert.Equal(expected, await StatusAsync(session, $"{library}/book-export", timeout.Token));
        }
        await ExecuteAsync(
            "DELETE FROM libraries.library_memberships WHERE library_id = @id;", libraryId, timeout.Token);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(session, $"{library}/book-export", timeout.Token));
        // The reader's own history stays theirs.
        Assert.Equal(2, (await ReadAllAsync(session, "/api/v1/reading-export", timeout.Token)).Count);
    }

    private static string?[] Texts(JsonElement item, string name) =>
        [.. item.GetProperty(name).EnumerateArray().Select(value => value.GetString())];

    private static async Task<List<JsonElement>> ReadAllAsync(
        Session session,
        string path,
        CancellationToken cancellationToken)
    {
        var items = new List<JsonElement>();
        string? cursor = null;
        do
        {
            using JsonDocument page = await session.ReadAsync(
                cursor is null
                    ? path
                    : $"{path}{(path.Contains('?', StringComparison.Ordinal) ? '&' : '?')}cursor={Uri.EscapeDataString(cursor)}",
                cancellationToken);
            items.AddRange(page.RootElement.GetProperty("items").EnumerateArray().Select(item => item.Clone()));
            cursor = page.RootElement.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && items.Count < 20);
        return items;
    }

    private static async Task<HttpStatusCode> StatusAsync(
        Session session,
        string path,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await session.SendAsync(
            HttpMethod.Get, path, null, cancellationToken);
        return response.StatusCode;
    }

    private static async Task<Guid> CreateAsync(
        Session session,
        string path,
        object content,
        string id,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await session.SendAsync(
            HttpMethod.Post, path, content, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty(id).GetGuid();
    }

    private async Task ExecuteAsync(string sql, Guid id, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteNonQueryAsync(cancellationToken);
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
            new { credential, username = "Exporter", password = "correct horse battery staple 2026" },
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
            HttpMethod.Post, "/api/v1/libraries", new { name = "Exported" }, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        (await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken))!;
}
