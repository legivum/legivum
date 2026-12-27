using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class ReadingNoteIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private static readonly string[] Author = ["Sabahattin Ali"];
    private static readonly string[] ByPage = ["Sayfa 3", "Sayfa 40", "Sayfasız"];

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Notes_ArePrivateOrderedSearchableAndOutliveTheBook()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        Session session = await SignInAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(session, timeout.Token);
        (Guid copyId, Guid catalogEntryId, Guid workId) =
            await AddBookAsync(session, libraryId, timeout.Token);
        string ofBook = $"/api/v1/works/{workId:D}/reading-notes";

        // Another member wrote about the same book; that never shows here.
        Guid foreignNoteId = Guid.CreateVersion7();
        await ExecuteAsync(
            """
            INSERT INTO reading.notes
                (id, account_id, work_id, title_snapshot, text, search_text, revision, created_at, updated_at)
            VALUES (@id, @account_id, @work_id, 'Book', 'Gizli', 'gizli', 1, NOW(), NOW());
            """,
            timeout.Token,
            ("id", foreignNoteId),
            ("account_id", Guid.CreateVersion7()),
            ("work_id", workId));
        Assert.Empty(await TextsAsync(session, ofBook, timeout.Token));
        Assert.Empty(await TextsAsync(session, "/api/v1/reading-notes", timeout.Token));

        Guid first = Guid.CreateVersion7();
        await SaveAsync(session, Guid.CreateVersion7(), new { workId, text = "Sayfasız" }, 1, timeout.Token);
        await SaveAsync(session, Guid.CreateVersion7(), new { workId, text = "Sayfa 40", page = 40 }, 1, timeout.Token);
        object written = new { workId, quote = " Işık söndü.\r\nBekledim. ", text = "Sayfa 3", page = 3 };
        await SaveAsync(session, first, written, 1, timeout.Token);
        // The same request again, as after a lost answer.
        await SaveAsync(session, first, written, 1, timeout.Token);
        Assert.Equal(ByPage, await TextsAsync(session, ofBook, timeout.Token));
        using (JsonDocument notes = await session.ReadAsync(ofBook, timeout.Token))
        {
            JsonElement note = notes.RootElement.GetProperty("items")[0];
            Assert.Equal("Işık söndü.\nBekledim.", note.GetProperty("quote").GetString());
            Assert.Equal(3, note.GetProperty("page").GetInt32());
        }

        // Newest first in pages, each with its book.
        var seen = new List<string?>();
        string? cursor = null;
        do
        {
            using JsonDocument page = await session.ReadAsync(
                "/api/v1/reading-notes?limit=2" +
                (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}"),
                timeout.Token);
            foreach (JsonElement item in page.RootElement.GetProperty("items").EnumerateArray())
            {
                seen.Add(item.GetProperty("note").GetProperty("text").GetString());
                Assert.Equal("Kürk Mantolu Madonna", item.GetProperty("title").GetString());
                Assert.Equal(copyId, item.GetProperty("book").GetProperty("copyId").GetGuid());
                Assert.Equal(catalogEntryId, item.GetProperty("book").GetProperty("catalogEntryId").GetGuid());
            }
            cursor = page.RootElement.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null);
        Assert.Equal(["Sayfa 3", "Sayfa 40", "Sayfasız"], seen);

        // Every word counts, case and accents do not, and a sign is only a sign.
        foreach ((string query, int count) in new[]
        {
            ("isik", 1), ("BEKLEDİM ışık", 1), ("sayfa", 3), ("sayfa mavi", 0), ("%", 0), ("_", 0), ("gizli", 0),
        })
        {
            Assert.Equal(count, (await TextsAsync(
                session, $"/api/v1/reading-notes?query={Uri.EscapeDataString(query)}", timeout.Token)).Count);
        }

        await RefuseAsync(session, first, new { workId, text = "Kör" },
            HttpStatusCode.Conflict, "revision_conflict", timeout.Token);
        await SaveAsync(session, first, new { workId, text = "Değişti", page = 3, expectedRevision = 1 }, 2, timeout.Token);
        foreach (string query in new[] { "isik", "degisti" })
        {
            Assert.Equal(query == "degisti" ? 1 : 0, (await TextsAsync(
                session, $"/api/v1/reading-notes?query={query}", timeout.Token)).Count);
        }

        foreach (object invalid in new object[]
        {
            new { workId },
            new { workId, quote = "  ", text = "\n", page = 5 },
            new { workId, text = "x", page = 0 },
            new { workId, text = "x", page = 100_001 },
            new { workId, text = new string('x', 10_001) },
            new { workId, quote = new string('x', 5_001) },
            new { workId = Guid.Empty, text = "x" },
        })
        {
            await RefuseAsync(session, Guid.CreateVersion7(), invalid,
                HttpStatusCode.BadRequest, "invalid_request", timeout.Token);
        }
        await RefuseAsync(session, first, new { workId = Guid.CreateVersion7(), text = "x", expectedRevision = 2 },
            HttpStatusCode.BadRequest, "invalid_request", timeout.Token);

        // An ID somebody else uses is refused and their note stays as it is.
        await RefuseAsync(session, foreignNoteId, new { workId, text = "x" },
            HttpStatusCode.Conflict, "revision_conflict", timeout.Token);
        using (HttpResponseMessage foreign = await session.SendAsync(
            HttpMethod.Delete, $"/api/v1/reading-notes/{foreignNoteId:D}?expectedRevision=1", null, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.NoContent, foreign.StatusCode);
        }
        Assert.Equal("Gizli", await ReadForeignTextAsync(foreignNoteId, timeout.Token));

        // A deleted note does not come back through an old page.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpResponseMessage removed = await session.SendAsync(
                HttpMethod.Delete, $"/api/v1/reading-notes/{first:D}?expectedRevision=2", null, timeout.Token);
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }
        await RefuseAsync(session, first, new { workId, text = "Yine", expectedRevision = 2 },
            HttpStatusCode.NotFound, "not_found", timeout.Token);

        // Leaving the library hides the book, not the notes; a new one needs it.
        await ExecuteAsync(
            "DELETE FROM libraries.library_memberships WHERE library_id = @id;",
            timeout.Token,
            ("id", libraryId));
        Assert.Equal(["Sayfa 40", "Sayfasız"], await TextsAsync(session, ofBook, timeout.Token));
        using (JsonDocument page = await session.ReadAsync("/api/v1/reading-notes", timeout.Token))
        {
            JsonElement item = page.RootElement.GetProperty("items")[0];
            Assert.Equal("Kürk Mantolu Madonna", item.GetProperty("title").GetString());
            Assert.Equal(JsonValueKind.Null, item.GetProperty("book").ValueKind);
        }
        await RefuseAsync(session, Guid.CreateVersion7(), new { workId, text = "x" },
            HttpStatusCode.NotFound, "not_found", timeout.Token);

        // Neither signed out nor without the request token.
        using (HttpResponseMessage noToken = await session.SendAsync(
            HttpMethod.Put, $"/api/v1/reading-notes/{Guid.CreateVersion7():D}",
            new { workId, text = "x" }, timeout.Token, csrf: false))
        {
            await AssertProblemAsync(
                noToken, HttpStatusCode.BadRequest, "legivum.reading.csrf_invalid", timeout.Token);
        }
        foreach (string path in new[] { ofBook, "/api/v1/reading-notes" })
        {
            using HttpResponseMessage signedOut = await client.GetAsync(path, timeout.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        }
    }

    private static async Task<IReadOnlyList<string?>> TextsAsync(
        Session session,
        string path,
        CancellationToken cancellationToken)
    {
        using JsonDocument body = await session.ReadAsync(path, cancellationToken);
        return
        [
            .. body.RootElement.GetProperty("items").EnumerateArray().Select(item =>
                (item.TryGetProperty("note", out JsonElement note) ? note : item)
                    .GetProperty("text").GetString()),
        ];
    }

    private static async Task SaveAsync(
        Session session,
        Guid noteId,
        object content,
        long revision,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await session.SendAsync(
            HttpMethod.Put, $"/api/v1/reading-notes/{noteId:D}", content, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(noteId, body.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(revision, body.RootElement.GetProperty("revision").GetInt64());
    }

    private static async Task RefuseAsync(
        Session session,
        Guid noteId,
        object content,
        HttpStatusCode status,
        string code,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await session.SendAsync(
            HttpMethod.Put, $"/api/v1/reading-notes/{noteId:D}", content, cancellationToken);
        await AssertProblemAsync(response, status, $"legivum.reading.{code}", cancellationToken);
    }

    private async Task<string?> ReadForeignTextAsync(
        Guid noteId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT text FROM reading.notes WHERE id = @id;", connection);
        command.Parameters.AddWithValue("id", noteId);
        return (string?)await command.ExecuteScalarAsync(cancellationToken);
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
            new { credential, username = "Annotator", password = "correct horse battery staple 2026" },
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
            HttpMethod.Post, "/api/v1/libraries", new { name = "Annotated library" }, cancellationToken);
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
