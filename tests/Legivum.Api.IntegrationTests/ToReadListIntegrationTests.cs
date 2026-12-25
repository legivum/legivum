using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class ToReadListIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private const string Entries = "/api/v1/to-read/entries";
    private HttpClient client = null!;
    private Guid accountId;
    private string cookie = string.Empty;
    private string csrf = string.Empty;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ToReadList_IsPersonalOrderedAndSafeToRepeat()
    {
        using HttpClient created = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        client = created;
        await CompleteSetupAsync();

        using (HttpResponseMessage anonymous = await client.GetAsync(
            new Uri("/api/v1/to-read", UriKind.Relative),
            Cancellation))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        JsonElement empty = await ListAsync();
        Assert.Equal(0, empty.GetProperty("revision").GetInt64());
        Assert.Equal(0, empty.GetProperty("items").GetArrayLength());

        Guid libraryId = await CreateLibraryAsync();
        Book republic = await AddBookAsync(libraryId, "The Republic", "Plato");
        Book memed = await AddBookAsync(libraryId, "İnce Memed", "Yaşar Kemal");

        await AddingIsRepeatableAsync(republic, memed);
        await OrderIsGuardedByTheListRevisionAsync();
        await NotesAreGuardedByTheEntryRevisionAsync();
        await RemovingCanBeUndoneAsync();
        await AWantedBookIsOfferedNotGuessedAsync(libraryId);
        await FinishingTakesTheBookOffAsync(republic);
        await ConcurrentAddsBothSurviveAsync();
        await OtherPeopleAndLibrariesStayOutAsync(memed);
    }

    private async Task AddingIsRepeatableAsync(Book republic, Book memed)
    {
        string key = Guid.NewGuid().ToString("D");
        object request = new
        {
            targetKind = "LibraryCatalogEntry",
            targetId = republic.CatalogEntryId,
            note = " A friend's favourite ",
        };
        JsonElement added = await SendAsync(HttpMethod.Post, Entries, request, HttpStatusCode.Created, key);
        JsonElement entry = added.GetProperty("entry");
        Assert.Equal("The Republic", entry.GetProperty("title").GetString());
        Assert.Equal("Plato", entry.GetProperty("author").GetString());
        Assert.Equal("A friend's favourite", entry.GetProperty("note").GetString());
        Assert.Equal(republic.CopyId, entry.GetProperty("book").GetProperty("copyId").GetGuid());

        JsonElement replay = await SendAsync(HttpMethod.Post, Entries, request, HttpStatusCode.OK, key);
        Assert.Equal(IdOf(entry), IdOf(replay.GetProperty("entry")));
        await SendAsync(
            HttpMethod.Post,
            Entries,
            new { title = "Something else" },
            HttpStatusCode.Conflict,
            key,
            "legivum.planning.idempotency_conflict");

        // The same work under a new key is still one entry.
        JsonElement again = await SendAsync(
            HttpMethod.Post,
            Entries,
            new { targetKind = "LibraryCatalogEntry", targetId = republic.CatalogEntryId },
            HttpStatusCode.OK,
            Guid.NewGuid().ToString("D"));
        Assert.Equal(IdOf(entry), IdOf(again.GetProperty("entry")));

        await AddAsync(new { targetKind = "LibraryCatalogEntry", targetId = memed.CatalogEntryId });
        JsonElement wanted = await AddAsync(new { title = "Kürk Mantolu Madonna", author = "Sabahattin Ali" });
        Assert.Equal(JsonValueKind.Null, wanted.GetProperty("workId").ValueKind);
        Assert.Equal(JsonValueKind.Null, wanted.GetProperty("book").ValueKind);
        Assert.Equal(
            ["The Republic", "İnce Memed", "Kürk Mantolu Madonna"],
            Titles(await ListAsync()));

        object[] invalid =
        [
            new { },
            new { title = "  " },
            new { title = new string('a', 501) },
            new { title = "Note", note = new string('a', 501) },
            new { title = "Both", targetKind = "LibraryCatalogEntry", targetId = memed.CatalogEntryId },
            new { targetKind = "Nonsense", targetId = memed.CatalogEntryId },
            new { targetKind = "LibraryCatalogEntry" },
        ];
        foreach (object body in invalid)
        {
            await SendAsync(
                HttpMethod.Post,
                Entries,
                body,
                HttpStatusCode.BadRequest,
                Guid.NewGuid().ToString("D"),
                "legivum.planning.invalid_request");
        }
        await SendAsync(HttpMethod.Post, Entries, new { title = "No key" }, HttpStatusCode.BadRequest);
    }

    private async Task OrderIsGuardedByTheListRevisionAsync()
    {
        JsonElement list = await ListAsync();
        long revision = list.GetProperty("revision").GetInt64();
        Guid first = IdOf(list.GetProperty("items")[0]);
        Guid last = IdOf(list.GetProperty("items")[2]);
        object toTheTop = new { expectedListRevision = revision, afterEntryId = (Guid?)null };

        JsonElement moved = await SendAsync(HttpMethod.Put, $"{Entries}/{last:D}/position", toTheTop);
        Assert.Equal(revision + 1, moved.GetProperty("listRevision").GetInt64());
        // The answer got lost and the request is sent again: nothing more moves.
        JsonElement repeated = await SendAsync(HttpMethod.Put, $"{Entries}/{last:D}/position", toTheTop);
        Assert.Equal(revision + 1, repeated.GetProperty("listRevision").GetInt64());
        // Another device still shows the old order.
        await SendAsync(
            HttpMethod.Put,
            $"{Entries}/{first:D}/position",
            new { expectedListRevision = revision, afterEntryId = (Guid?)null },
            HttpStatusCode.Conflict,
            code: "legivum.planning.revision_conflict");
        await SendAsync(
            HttpMethod.Put,
            $"{Entries}/{first:D}/position",
            new { expectedListRevision = revision + 1, afterEntryId = Guid.CreateVersion7() },
            HttpStatusCode.BadRequest,
            code: "legivum.planning.invalid_request");
        Assert.Equal(
            ["Kürk Mantolu Madonna", "The Republic", "İnce Memed"],
            Titles(await ListAsync()));
    }

    private async Task NotesAreGuardedByTheEntryRevisionAsync()
    {
        JsonElement entry = (await ListAsync()).GetProperty("items")[0];
        string path = $"{Entries}/{IdOf(entry):D}/note";
        var request = new { expectedRevision = 1, note = "Classic" };

        JsonElement changed = await SendAsync(HttpMethod.Put, path, request);
        Assert.Equal(2, changed.GetProperty("entry").GetProperty("revision").GetInt64());
        JsonElement repeated = await SendAsync(HttpMethod.Put, path, request);
        Assert.Equal(2, repeated.GetProperty("entry").GetProperty("revision").GetInt64());
        await SendAsync(
            HttpMethod.Put,
            path,
            new { expectedRevision = 1, note = "Overwrites" },
            HttpStatusCode.Conflict,
            code: "legivum.planning.revision_conflict");
        JsonElement cleared = await SendAsync(HttpMethod.Put, path, new { expectedRevision = 2, note = " " });
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("entry").GetProperty("note").ValueKind);
    }

    private async Task RemovingCanBeUndoneAsync()
    {
        JsonElement entry = (await ListAsync()).GetProperty("items")[1];
        string path = $"{Entries}/{IdOf(entry):D}";
        long revision = entry.GetProperty("revision").GetInt64();

        await SendAsync(
            HttpMethod.Post,
            $"{path}/remove",
            new { expectedRevision = revision + 5 },
            HttpStatusCode.Conflict,
            code: "legivum.planning.revision_conflict");
        await SendAsync(HttpMethod.Post, $"{path}/remove", new { expectedRevision = revision });
        await SendAsync(HttpMethod.Post, $"{path}/remove", new { expectedRevision = revision });
        Assert.Equal(["Kürk Mantolu Madonna", "İnce Memed"], Titles(await ListAsync()));
        await SendAsync(
            HttpMethod.Put,
            $"{path}/note",
            new { expectedRevision = revision + 1, note = "Gone" },
            HttpStatusCode.NotFound,
            code: "legivum.planning.not_found");

        await SendAsync(HttpMethod.Post, $"{path}/restore", null);
        await SendAsync(HttpMethod.Post, $"{path}/restore", null);
        Assert.Equal(
            ["Kürk Mantolu Madonna", "The Republic", "İnce Memed"],
            Titles(await ListAsync()));

        // Past the undo window the entry is as good as gone.
        await SendAsync(HttpMethod.Post, $"{path}/remove", new { expectedRevision = revision + 2 });
        await ExecuteAsync(
            """
            UPDATE planning.list_entries
            SET created_at = NOW() - INTERVAL '40 days', taken_off_at = NOW() - INTERVAL '31 days'
            WHERE id = @id;
            """,
            ("id", IdOf(entry)));
        await SendAsync(
            HttpMethod.Post,
            $"{path}/restore",
            null,
            HttpStatusCode.NotFound,
            code: "legivum.planning.not_found");
    }

    private async Task AWantedBookIsOfferedNotGuessedAsync(Guid libraryId)
    {
        JsonElement wanted = (await ListAsync()).GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, wanted.GetProperty("match").ValueKind);
        // Another author's book with that title, then the right one.
        await AddBookAsync(libraryId, "KÜRK MANTOLU MADONNA", "Başka Biri");
        Book madonna = await AddBookAsync(libraryId, "Kürk Mantolu Madonna", "Sabahattin Ali");

        wanted = (await ListAsync()).GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, wanted.GetProperty("workId").ValueKind);
        JsonElement match = wanted.GetProperty("match");
        Assert.Equal(madonna.CopyId, match.GetProperty("copyId").GetGuid());
        Assert.Equal("Sabahattin Ali", match.GetProperty("authors")[0].GetString());

        string path = $"{Entries}/{IdOf(wanted):D}";
        object decline = new { workId = match.GetProperty("workId").GetGuid() };
        await SendAsync(HttpMethod.Post, $"{path}/decline-match", decline);
        JsonElement declined = (await SendAsync(HttpMethod.Post, $"{path}/decline-match", decline))
            .GetProperty("entry");
        Assert.Equal("Başka Biri", declined.GetProperty("match").GetProperty("authors")[0].GetString());

        object connect = new
        {
            expectedRevision = declined.GetProperty("revision").GetInt64(),
            targetKind = "LibraryCatalogEntry",
            targetId = madonna.CatalogEntryId,
        };
        JsonElement connected = (await SendAsync(HttpMethod.Put, $"{path}/book", connect)).GetProperty("entry");
        await SendAsync(HttpMethod.Put, $"{path}/book", connect);
        Assert.Equal(madonna.CopyId, connected.GetProperty("book").GetProperty("copyId").GetGuid());
        Assert.Equal(JsonValueKind.Null, connected.GetProperty("match").ValueKind);

        // A second wish for a book that is already listed offers nothing, and
        // cannot be connected to it either.
        JsonElement duplicate = await AddAsync(new { title = "Kürk Mantolu Madonna", author = "Sabahattin Ali" });
        Assert.Equal(
            "Başka Biri",
            duplicate.GetProperty("match").GetProperty("authors")[0].GetString());
        await SendAsync(
            HttpMethod.Put,
            $"{Entries}/{IdOf(duplicate):D}/book",
            new { expectedRevision = 1, targetKind = "LibraryCatalogEntry", targetId = madonna.CatalogEntryId },
            HttpStatusCode.Conflict,
            code: "legivum.planning.already_listed");
        await SendAsync(
            HttpMethod.Post,
            $"{Entries}/{IdOf(duplicate):D}/remove",
            new { expectedRevision = 1 });
    }

    private async Task FinishingTakesTheBookOffAsync(Book republic)
    {
        object target = new { targetKind = "LibraryCatalogEntry", targetId = republic.CatalogEntryId };
        JsonElement entry = await AddAsync(target);
        Guid entryId = IdOf(entry);
        JsonElement started = await SendAsync(HttpMethod.Post, "/api/v1/readings", target, HttpStatusCode.Created);
        JsonElement attempt = started.GetProperty("attempts")[0];

        JsonElement reading = Find(await ListAsync(), entryId);
        Assert.Equal("Reading", reading.GetProperty("reading").GetProperty("status").GetString());
        Assert.Equal(
            started.GetProperty("id").GetGuid(),
            reading.GetProperty("reading").GetProperty("readingId").GetGuid());

        // A refused change to the reading leaves the list alone.
        await SendAsync(
            HttpMethod.Put,
            $"/api/v1/reading-attempts/{IdOf(attempt):D}/status",
            new { expectedRevision = 9, status = "Completed" },
            HttpStatusCode.Conflict);
        Assert.Contains("The Republic", Titles(await ListAsync()));

        await SendAsync(
            HttpMethod.Put,
            $"/api/v1/reading-attempts/{IdOf(attempt):D}/status",
            new { expectedRevision = 1, status = "Completed" });
        Assert.DoesNotContain("The Republic", Titles(await ListAsync()));
        JsonElement works = await GetAsync("/api/v1/to-read/works");
        JsonElement finished = Assert.Single(works.GetProperty("recentlyFinished").EnumerateArray());
        Assert.Equal(entryId, finished.GetProperty("entryId").GetGuid());
        Assert.Equal(IdOf(attempt), finished.GetProperty("attemptId").GetGuid());

        await SendAsync(HttpMethod.Post, $"{Entries}/{entryId:D}/restore", null);
        Assert.Contains("The Republic", Titles(await ListAsync()));
        works = await GetAsync("/api/v1/to-read/works");
        Assert.Empty(works.GetProperty("recentlyFinished").EnumerateArray());
        Assert.Contains(
            works.GetProperty("works").EnumerateArray(),
            work => work.GetProperty("entryId").GetGuid() == entryId);

        // Recording a book as already read finishes it as well.
        await SendAsync(
            HttpMethod.Post,
            "/api/v1/readings",
            new
            {
                targetKind = "LibraryCatalogEntry",
                targetId = republic.CatalogEntryId,
                status = "Completed",
            },
            HttpStatusCode.Created);
        Assert.DoesNotContain("The Republic", Titles(await ListAsync()));
    }

    private async Task ConcurrentAddsBothSurviveAsync()
    {
        string[] titles = [.. Enumerable.Range(1, 6).Select(number => $"Together {number}")];

        await Task.WhenAll(titles.Select(title => AddAsync(new { title })));

        string[] listed = Titles(await ListAsync());
        Assert.All(titles, title => Assert.Contains(title, listed));
    }

    private async Task OtherPeopleAndLibrariesStayOutAsync(Book memed)
    {
        Guid foreignEntry = Guid.CreateVersion7();
        await ExecuteAsync(
            """
            INSERT INTO planning.lists (id, account_id, kind, revision, created_at, updated_at)
            VALUES (@list_id, @account_id, 'ToRead', 1, NOW(), NOW());
            INSERT INTO planning.list_entries
                (id, list_id, title, position, declined_work_ids, creation_request_id,
                 creation_fingerprint, revision, created_at, updated_at)
            VALUES (@id, @list_id, 'Foreign', 1, '{}', @id, decode(repeat('00', 32), 'hex'), 1, NOW(), NOW());
            """,
            ("list_id", Guid.CreateVersion7()),
            ("account_id", Guid.CreateVersion7()),
            ("id", foreignEntry));
        Assert.DoesNotContain("Foreign", Titles(await ListAsync()));
        long revision = (await ListAsync()).GetProperty("revision").GetInt64();
        (HttpMethod Method, string Path, object? Body)[] changes =
        [
            (HttpMethod.Put, "note", new { expectedRevision = 1, note = "Mine" }),
            (HttpMethod.Put, "position", new { expectedListRevision = revision, afterEntryId = (Guid?)null }),
            (HttpMethod.Put, "book", new
            {
                expectedRevision = 1,
                targetKind = "LibraryCatalogEntry",
                targetId = memed.CatalogEntryId,
            }),
            (HttpMethod.Post, "decline-match", new { workId = Guid.CreateVersion7() }),
            (HttpMethod.Post, "remove", new { expectedRevision = 1 }),
            (HttpMethod.Post, "restore", null),
        ];
        foreach ((HttpMethod method, string path, object? body) in changes)
        {
            await SendAsync(
                method,
                $"{Entries}/{foreignEntry:D}/{path}",
                body,
                HttpStatusCode.NotFound,
                code: "legivum.planning.not_found");
        }

        // After leaving the library its books cannot be added or offered, and
        // the entry already listed no longer points into it.
        JsonElement wish = await AddAsync(new { title = "Başka Kitap" });
        await ExecuteAsync(
            "DELETE FROM libraries.library_memberships WHERE account_id = @account_id;",
            ("account_id", accountId));
        await SendAsync(
            HttpMethod.Post,
            Entries,
            new { targetKind = "LibraryCatalogEntry", targetId = memed.CatalogEntryId },
            HttpStatusCode.NotFound,
            Guid.NewGuid().ToString("D"),
            "legivum.planning.not_found");
        await SendAsync(
            HttpMethod.Put,
            $"{Entries}/{IdOf(wish):D}/book",
            new { expectedRevision = 1, targetKind = "LibraryCatalogEntry", targetId = memed.CatalogEntryId },
            HttpStatusCode.NotFound,
            code: "legivum.planning.not_found");
        JsonElement kept = (await ListAsync()).GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("title").GetString() == "İnce Memed");
        Assert.Equal(JsonValueKind.Null, kept.GetProperty("book").ValueKind);
        JsonElement unmatched = await AddAsync(new { title = "The Republic" });
        Assert.Equal(JsonValueKind.Null, unmatched.GetProperty("match").ValueKind);
    }

    private async Task CompleteSetupAsync()
    {
        string credential = await factory.IssueSetupCredentialAsync(Cancellation);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new { credential, username = "Reader", password = "correct horse battery staple 2026" },
            Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]));
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        accountId = body.GetProperty("accountId").GetGuid();
        csrf = body.GetProperty("csrfToken").GetString()!;
    }

    private async Task<Guid> CreateLibraryAsync() =>
        IdOf(await SendAsync(
            HttpMethod.Post,
            "/api/v1/libraries",
            new { name = "Home" },
            HttpStatusCode.Created,
            Guid.NewGuid().ToString("D")));

    private async Task<Book> AddBookAsync(Guid libraryId, string title, string author)
    {
        JsonElement book = await SendAsync(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books",
            new { title, authors = new[] { author }, format = "Print", copyMedium = "Physical" },
            HttpStatusCode.Created,
            Guid.NewGuid().ToString("D"));
        return new Book(IdOf(book), book.GetProperty("catalogEntryId").GetGuid());
    }

    private async Task<JsonElement> AddAsync(object request) =>
        (await SendAsync(
            HttpMethod.Post,
            Entries,
            request,
            HttpStatusCode.Created,
            Guid.NewGuid().ToString("D"))).GetProperty("entry");

    private Task<JsonElement> ListAsync() => GetAsync("/api/v1/to-read");

    private async Task<JsonElement> GetAsync(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage response = await client.SendAsync(request, Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
    }

    private async Task<JsonElement> SendAsync(
        HttpMethod method,
        string path,
        object? body,
        HttpStatusCode expected = HttpStatusCode.OK,
        string? idempotencyKey = null,
        string? code = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }
        using HttpResponseMessage response = await client.SendAsync(request, Cancellation);
        string text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(expected == response.StatusCode, $"{method} {path}: {response.StatusCode} {text}");
        JsonElement answer = JsonSerializer.Deserialize<JsonElement>(text);
        if (code is not null)
        {
            Assert.Equal(code, answer.GetProperty("code").GetString());
        }
        return answer;
    }

    private async Task ExecuteAsync(string sql, params (string Name, Guid Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, Guid value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        Assert.True(await command.ExecuteNonQueryAsync(Cancellation) > 0);
    }

    private static Guid IdOf(JsonElement element) => element.GetProperty("id").GetGuid();

    private static JsonElement Find(JsonElement list, Guid entryId) =>
        list.GetProperty("items").EnumerateArray().Single(item => IdOf(item) == entryId);

    private static string[] Titles(JsonElement list) =>
        [.. list.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("title").GetString()!)];

    private sealed record Book(Guid CopyId, Guid CatalogEntryId);
}
