using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class BookImportIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private HttpClient client = null!;
    private Guid accountId;
    private string cookie = string.Empty;
    private string csrf = string.Empty;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Import_AddsWhatIsMissing_AndNothingTwice()
    {
        using HttpClient created = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        client = created;
        await CompleteSetupAsync();

        await ReadBooksArriveWithTheirHistoryAsync();
        await BooksThatAreHereOnlyGetWhatIsMissingAsync();
        await SameTitleWaitsForAnAnswerAsync();
        await BooksToReadGoToTheListWithoutLimitAsync();
        await UnreadableRowsDoNotStopTheOthersAsync();
        await TooManyCategoriesStopOnlyTheirRowAsync();
        await OnlyWhoMayAddBooksMayImportAsync();
    }

    private async Task ReadBooksArriveWithTheirHistoryAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Home");
        object[] rows =
        [
            Row("1", "Kürk Mantolu Madonna", "Sabahattin Ali", isbn: "9789753638029",
                status: "Finished", finishedOn: "2024-05-17", stars: 5,
                notes: ["Çok sevdim.\nYine okurum.", "Ödünç alınmıştı"], categories: ["Türk Edebiyatı"]),
            Row("2", "Dune", "Frank Herbert", place: "Archive", status: "Finished"),
            Row("3", "Solaris", "Stanisław Lem", status: "Reading"),
            Row("4", "Ficciones", "Jorge Luis Borges", status: "Finished", finishedYear: 2019),
            Row("6", "The Road to Dune", null, status: "Abandoned", stars: 2.75m),
        ];

        JsonElement preview = await SendAsync(libraryId, rows, preview: true);
        Assert.All(preview.EnumerateArray(), item => Assert.Equal("New", Status(item)));
        Assert.Equal(["Book", "Reading", "Rating", "Notes"], Adds(preview[0]));
        Assert.Equal(["Book", "Reading"], Adds(preview[1]));
        // Looking writes nothing.
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));

        JsonElement added = await SendAsync(libraryId, rows);
        Assert.Equal(preview.GetRawText(), added.GetRawText());
        Assert.Equal(4, await CountAsync(
            "SELECT count(*) FROM libraries.copies WHERE library_id = @id AND state = 'Active'", libraryId));
        Assert.Equal(1, await CountAsync(
            "SELECT count(*) FROM libraries.copies WHERE library_id = @id AND state = 'Archived'", libraryId));
        Assert.Equal(1, await CountAsync(
            "SELECT count(*) FROM libraries.book_categories WHERE library_id = @id", libraryId));

        // Dates are what the list said, and unknown where it said nothing.
        Assert.Equal(
            [
                "Dune|Completed|||",
                "Ficciones|Completed|||2019",
                "Kürk Mantolu Madonna|Completed||2024-05-17|",
                "Solaris|Reading|||",
                "The Road to Dune|Abandoned|||",
            ],
            await ReadLinesAsync(
                """
                SELECT concat_ws('|', reading.title_snapshot, attempt.status,
                    coalesce(attempt.started_on::text, ''), coalesce(attempt.finished_on::text, ''),
                    coalesce(attempt.finished_year::text, ''))
                FROM reading.readings reading
                JOIN reading.attempts attempt ON attempt.reading_id = reading.id
                WHERE reading.account_id = @id
                ORDER BY 1
                """,
                accountId));
        Assert.Equal(1, await CountAsync(
            "SELECT count(*) FROM reading.ratings WHERE account_id = @id AND quarter_stars = 20", accountId));
        Assert.Equal(1, await CountAsync(
            "SELECT count(*) FROM reading.ratings WHERE account_id = @id AND quarter_stars = 11", accountId));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM reading.notes WHERE account_id = @id", accountId));

        // The list of readings shows when a book was finished, not when it came.
        using (HttpResponseMessage response = await RequestAsync("/api/v1/readings", null, method: HttpMethod.Get))
        {
            JsonElement readings = (await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("items");
            Assert.Equal(
                ["Solaris||", "The Road to Dune||", "Ficciones||2019", "Dune||", "Kürk Mantolu Madonna|2024-05-17|"],
                readings.EnumerateArray().Select(item =>
                    $"{Title(item)}|{item.GetProperty("finishedOn")}|{item.GetProperty("finishedYear")}"));
        }

        // The same rows again, also into another library of the reader.
        Guid secondLibrary = await CreateLibraryAsync("Summer house");
        foreach (Guid target in new[] { libraryId, secondLibrary })
        {
            JsonElement repeated = await SendAsync(target, rows);
            Assert.All(repeated.EnumerateArray(), item =>
            {
                Assert.Equal("Existing", Status(item));
                Assert.Empty(Adds(item));
                Assert.Equal(libraryId, item.GetProperty("match").GetProperty("libraryId").GetGuid());
                Assert.True(item.GetProperty("match").GetProperty("wasImported").GetBoolean());
            });
        }
        // Two devices at once.
        object[] both = [Row("5", "Momo", "Michael Ende", status: "Finished")];
        await Task.WhenAll(SendAsync(libraryId, both), SendAsync(libraryId, both));
        Assert.Equal(6, await CountAsync("SELECT count(*) FROM libraries.copies WHERE created_by_account_id = @id", accountId));
        Assert.Equal(6, await CountAsync("SELECT count(*) FROM reading.readings WHERE account_id = @id", accountId));
    }

    private async Task BooksThatAreHereOnlyGetWhatIsMissingAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Scanned");
        // Written with ten digits here and with thirteen in the list.
        (Guid copyId, Guid entryId) = await AddBookAsync(libraryId, "The Left Hand of Darkness", "Ursula K. Le Guin", "0441478123");
        await PostAsync("/api/v1/to-read/entries", new { targetKind = "LibraryCatalogEntry", targetId = entryId });
        object[] rows =
        [
            Row("20", "Karanlığın Sol Eli", "Ursula K. Le Guin", isbn: "9780441478125",
                status: "Finished", finishedOn: "2021-02-03", stars: 4),
        ];
        JsonElement item = (await SendAsync(libraryId, rows))[0];
        Assert.Equal("Existing", Status(item));
        Assert.Equal(["Reading", "Rating"], Adds(item));
        Assert.Equal(copyId, item.GetProperty("match").GetProperty("copyId").GetGuid());
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));
        // A finished book leaves the list of books to read, as always.
        Assert.Empty(await ListedTitlesAsync());

        // What the reader has recorded stays, whatever the list says now.
        object[] changed =
        [
            Row("20", "Karanlığın Sol Eli", "Ursula K. Le Guin", isbn: "9780441478125",
                status: "Finished", finishedOn: "2022-01-01", stars: 1),
        ];
        Assert.Empty(Adds((await SendAsync(libraryId, changed))[0]));
        Assert.Equal(1, await CountAsync(
            "SELECT count(*) FROM reading.attempts WHERE copy_id = @id AND finished_on = '2021-02-03'", copyId));
    }

    private async Task SameTitleWaitsForAnAnswerAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Titles");
        (_, Guid entryId) = await AddBookAsync(libraryId, "İnce Memed", "Yaşar Kemal", null);
        await AddBookAsync(libraryId, "Poems", "Emily Dickinson", null);

        // Another first name, a subtitle and another case are still doubtful;
        // another surname is another book.
        object doubtful = Row("30", "INCE MEMED: Birinci Kitap", "Y. Kemal", isbn: "9789750807145");
        JsonElement items = await SendAsync(
            libraryId, [doubtful, Row("31", "Poems", "W. B. Yeats")], preview: true);
        Assert.Equal("Doubtful", Status(items[0]));
        Assert.Equal(entryId, items[0].GetProperty("match").GetProperty("catalogEntryId").GetGuid());
        Assert.Equal("New", Status(items[1]));

        // Without an answer, or with an answer about another book, nothing happens.
        Assert.Equal("Doubtful", Status((await SendAsync(libraryId, [doubtful]))[0]));
        Assert.Equal("Doubtful", Status((await SendAsync(libraryId,
            [Row("30", "INCE MEMED", "Y. Kemal", sameAs: Guid.CreateVersion7())]))[0]));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));

        JsonElement same = (await SendAsync(libraryId,
            [Row("30", "INCE MEMED", "Y. Kemal", status: "Finished", sameAs: entryId)]))[0];
        Assert.Equal("Existing", Status(same));
        Assert.Equal(["Reading"], Adds(same));
        JsonElement another = (await SendAsync(libraryId,
            [Row("32", "İnce Memed", "Yaşar Kemal", isAnotherBook: true)]))[0];
        Assert.Equal("New", Status(another));
        Assert.Equal(3, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));
    }

    private async Task BooksToReadGoToTheListWithoutLimitAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Wishes");
        (_, Guid entryId) = await AddBookAsync(libraryId, "Ulysses", "James Joyce", "9780141182803");
        object[] first =
        [
            Row("40", "Ulysses", "James Joyce", isbn: "9780141182803", place: "None", status: "ToRead"),
            Row("41", "Tutunamayanlar", "Oğuz Atay", place: "None", status: "ToRead", notes: ["Ayşe önerdi"]),
            Row("42", "Middlemarch", "George Eliot", status: "ToRead"),
        ];
        JsonElement added = await SendAsync(libraryId, first);
        Assert.Equal(["ToRead"], Adds(added[0]));
        Assert.Equal(["Book", "ToRead"], Adds(added[2]));
        JsonElement list = await ListAsync();
        // The owned one is stored on its own, before the others.
        Assert.Equal(["Middlemarch", "Ulysses", "Tutunamayanlar"], list.EnumerateArray().Select(Title));
        Assert.Equal(entryId, list[1].GetProperty("book").GetProperty("catalogEntryId").GetGuid());
        Assert.Equal(JsonValueKind.Null, list[2].GetProperty("workId").ValueKind);
        Assert.Equal("Ayşe önerdi", list[2].GetProperty("note").GetString());

        // Taken off by the reader, so the same file does not bring it back.
        await PostAsync(
            $"/api/v1/to-read/entries/{list[2].GetProperty("id").GetGuid():D}/remove",
            new { expectedRevision = list[2].GetProperty("revision").GetInt64() });
        Assert.All((await SendAsync(libraryId, first)).EnumerateArray(), item => Assert.Empty(Adds(item)));

        for (int start = 0; start < 350; start += 50)
        {
            await SendAsync(libraryId, [.. Enumerable.Range(start, 50)
                .Select(number => Row($"wish-{number}", $"Wish {number}", null, place: "None", status: "ToRead"))]);
        }
        string?[] titles = [.. (await ListedTitlesAsync()).Skip(2)];
        Assert.Equal(Enumerable.Range(0, 350).Select(number => $"Wish {number}"), titles);
    }

    private async Task UnreadableRowsDoNotStopTheOthersAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Faults");
        string tomorrow = DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        object[] rows =
        [
            Row("50", " ", "Nobody"),
            Row("51", "Wrong ISBN", null, isbn: "9789753638020"),
            Row("52", "Future", null, status: "Finished", finishedOn: tomorrow),
            Row("53", "No such step", null, stars: 3.3m),
            Row("54", "A date without an end", null, status: "Reading", finishedOn: "2020-01-01"),
            Row("55", "Read but nowhere", null, place: "None", status: "Finished"),
            Row("56", "Unknown place", null, place: "Garage"),
            Row("57", "Fine", null),
        ];
        foreach (bool preview in new[] { true, false })
        {
            JsonElement items = await SendAsync(libraryId, rows, preview);
            Assert.All(items.EnumerateArray().Take(7), item => Assert.Equal("Invalid", Status(item)));
            Assert.Equal("New", Status(items[7]));
        }
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));

        // The request itself.
        string path = $"/api/v1/libraries/{libraryId:D}/book-imports";
        object fine = Row("60", "Fine", null);
        object[] faults =
        [
            new { source = "goodreads", rows = Array.Empty<object>() },
            new { source = "goodreads", rows = new[] { fine, fine } },
            new { source = "Not a name!", rows = new[] { fine } },
            new { source = "goodreads", rows = Enumerable.Range(0, 51).Select(id => Row($"x{id}", "Many", null)) },
        ];
        foreach (object fault in faults)
        {
            using HttpResponseMessage refused = await RequestAsync(path, fault);
            await AssertProblemAsync(refused, HttpStatusCode.BadRequest, "legivum.intake.import_invalid");
        }
    }

    private async Task TooManyCategoriesStopOnlyTheirRowAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Categories");
        await ExecuteAsync(
            """
            INSERT INTO libraries.categories (id, library_id, name, created_at, updated_at)
            SELECT gen_random_uuid(), @id, 'Category ' || number, NOW(), NOW()
            FROM generate_series(1, 200) AS number;
            """,
            libraryId);
        JsonElement items = await SendAsync(libraryId,
        [
            Row("70", "One category too many", null, categories: ["Another"]),
            Row("71", "A known category", null, categories: ["CATEGORY 7"]),
        ]);
        Assert.Equal("Failed", Status(items[0]));
        Assert.Equal("TooManyCategories", items[0].GetProperty("problem").GetString());
        Assert.Equal("New", Status(items[1]));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));
    }

    private async Task OnlyWhoMayAddBooksMayImportAsync()
    {
        Guid libraryId = await CreateLibraryAsync("Borrowed");
        object body = new { source = "goodreads", rows = new[] { Row("80", "Not yours", null) } };
        string[] paths =
        [
            $"/api/v1/libraries/{libraryId:D}/book-imports",
            $"/api/v1/libraries/{libraryId:D}/book-imports/preview",
        ];
        foreach (string path in paths)
        {
            using (HttpResponseMessage noToken = await RequestAsync(path, body, withCsrf: false))
            {
                await AssertProblemAsync(noToken, HttpStatusCode.BadRequest, "legivum.intake.csrf_invalid");
            }
            string signedIn = cookie;
            cookie = string.Empty;
            using (HttpResponseMessage signedOut = await RequestAsync(path, body))
            {
                Assert.False(signedOut.IsSuccessStatusCode);
            }
            cookie = signedIn;
        }

        await ExecuteAsync("UPDATE libraries.library_memberships SET role = 'Viewer' WHERE library_id = @id;", libraryId);
        foreach (string path in paths)
        {
            using HttpResponseMessage viewer = await RequestAsync(path, body);
            await AssertProblemAsync(viewer, HttpStatusCode.Forbidden, "legivum.intake.import_forbidden");
        }
        await ExecuteAsync("DELETE FROM libraries.library_memberships WHERE library_id = @id;", libraryId);
        foreach (string path in paths)
        {
            using HttpResponseMessage stranger = await RequestAsync(path, body);
            await AssertProblemAsync(stranger, HttpStatusCode.NotFound, "legivum.intake.library_not_found");
        }
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM libraries.copies WHERE library_id = @id", libraryId));
    }

    private static object Row(
        string sourceId,
        string title,
        string? author,
        string? isbn = null,
        string place = "Shelf",
        string? status = null,
        string? finishedOn = null,
        int? finishedYear = null,
        decimal? stars = null,
        string[]? notes = null,
        string[]? categories = null,
        Guid? sameAs = null,
        bool isAnotherBook = false) => new
        {
            sourceId,
            book = new
            {
                title,
                authors = author is null ? null : new[] { author },
                isbn,
                format = "Print",
                copyMedium = "Physical",
            },
            place,
            status,
            finishedOn,
            finishedYear,
            stars,
            notes,
            categories,
            sameAsCatalogEntryId = sameAs,
            isAnotherBook,
        };

    private static string Status(JsonElement item) => item.GetProperty("status").GetString()!;

    private static string Title(JsonElement item) => item.GetProperty("title").GetString()!;

    private static string[] Adds(JsonElement item) =>
        [.. item.GetProperty("adds").EnumerateArray().Select(value => value.GetString()!)];

    private async Task<JsonElement> SendAsync(Guid libraryId, object[] rows, bool preview = false)
    {
        using HttpResponseMessage response = await RequestAsync(
            $"/api/v1/libraries/{libraryId:D}/book-imports{(preview ? "/preview" : string.Empty)}",
            new { source = "goodreads", rows });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement items = (await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("items");
        Assert.Equal(rows.Length, items.GetArrayLength());
        return items;
    }

    private async Task<HttpResponseMessage> RequestAsync(
        string path,
        object? body,
        bool withCsrf = true,
        HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path)
        {
            Content = body is null ? null : JsonContent.Create(body),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
        if (withCsrf)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        return await client.SendAsync(request, Cancellation);
    }

    private async Task<JsonElement> PostAsync(string path, object body)
    {
        using HttpResponseMessage response = await RequestAsync(path, body);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
    }

    private async Task<JsonElement> ListAsync()
    {
        using HttpResponseMessage response = await RequestAsync("/api/v1/to-read", null, method: HttpMethod.Get);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation)).GetProperty("items");
    }

    private async Task<string[]> ListedTitlesAsync() =>
        [.. (await ListAsync()).EnumerateArray().Select(Title)];

    private async Task CompleteSetupAsync()
    {
        string credential = await factory.IssueSetupCredentialAsync(Cancellation);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new { credential, username = "Importer", password = "correct horse battery staple 2026" },
            Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]));
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        accountId = body.GetProperty("accountId").GetGuid();
        csrf = body.GetProperty("csrfToken").GetString()!;
    }

    private async Task<Guid> CreateLibraryAsync(string name) =>
        (await PostAsync("/api/v1/libraries", new { name })).GetProperty("id").GetGuid();

    private async Task<(Guid CopyId, Guid CatalogEntryId)> AddBookAsync(
        Guid libraryId,
        string title,
        string author,
        string? isbn)
    {
        JsonElement book = await PostAsync(
            $"/api/v1/libraries/{libraryId:D}/books",
            new { title, authors = new[] { author }, isbn, format = "Print", copyMedium = "Physical" });
        return (book.GetProperty("id").GetGuid(), book.GetProperty("catalogEntryId").GetGuid());
    }

    private async Task<int> CountAsync(string sql, Guid id) =>
        int.Parse((await ReadLinesAsync($"SELECT ({sql})::text", id))[0], System.Globalization.CultureInfo.InvariantCulture);

    private async Task<string[]> ReadLinesAsync(string sql, Guid id)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Cancellation);
        var lines = new List<string>();
        while (await reader.ReadAsync(Cancellation))
        {
            lines.Add(reader.GetString(0));
        }
        return [.. lines];
    }

    private async Task ExecuteAsync(string sql, Guid id)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        Assert.Equal(code, body.GetProperty("code").GetString());
    }
}
