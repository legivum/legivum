using System.Net;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// What an assistant can see, asked through the official client library.
public sealed class AssistantToolsIntegrationTests(AssistantTestInstance instance)
    : IClassFixture<AssistantTestInstance>
{
    private static readonly string[] BooksOnly = ["books:read"];
    private static readonly string[] NamedArguments = ["limit", "cursor", "query", "finishedFrom"];
    private static readonly string[] BooksAndReading = ["books:read", "reading:read"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ToolList_ShowsOnlyAllowedReadOnlyToolsWithSchemas()
    {
        await using McpClient all = await ConnectAsync(instance.Owner, AssistantTestInstance.Everything);
        IList<McpClientTool> tools = await all.ListToolsAsync(cancellationToken: Cancellation);
        Assert.Equal(
            ["get_book", "get_library_overview", "list_books_to_read", "list_current_reading", "list_reading_history", "search_books"],
            tools.Select(tool => tool.Name));
        Assert.All(tools, tool =>
        {
            ToolAnnotations annotations = Assert.IsType<ToolAnnotations>(tool.ProtocolTool.Annotations);
            Assert.True(annotations.ReadOnlyHint);
            Assert.False(annotations.DestructiveHint);
            Assert.False(annotations.OpenWorldHint);
            Assert.NotNull(tool.ProtocolTool.OutputSchema);
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
        });

        await using McpClient books = await ConnectAsync(instance.Owner, BooksOnly);
        Assert.Equal(
            ["get_book", "get_library_overview", "search_books"],
            (await books.ListToolsAsync(cancellationToken: Cancellation)).Select(tool => tool.Name));
        CallToolResult hidden = await books.CallToolAsync(
            "list_reading_history", cancellationToken: Cancellation);
        Assert.True(hidden.IsError);
        Assert.Null(hidden.StructuredContent);
        await Assert.ThrowsAsync<McpProtocolException>(async () =>
            await books.CallToolAsync("delete_book", cancellationToken: Cancellation));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SensitiveFields_NeedTheirOwnPermission()
    {
        foreach (string[] permissions in new string[][]
        {
            ["books:read"],
            ["books:read", "reading:read"],
            ["books:read", "locations:read"],
            ["books:read", "notes:read"],
            AssistantTestInstance.Everything,
        })
        {
            await using McpClient client = await ConnectAsync(instance.Owner, permissions);
            JsonElement search = await CallAsync(client, "search_books", new() { ["query"] = "ince memed" });
            JsonElement listed = Assert.Single(search.GetProperty("books").EnumerateArray());
            JsonElement book = await CallAsync(
                client, "get_book", new() { ["bookId"] = instance.PrivateBook.CopyId });
            bool reading = permissions.Contains("reading:read");
            bool location = permissions.Contains("locations:read");
            bool note = permissions.Contains("notes:read");
            // Another test reads this book, so only being told counts here.
            Assert.Equal(reading, listed.GetProperty("readingStatus").ValueKind == JsonValueKind.String);
            Assert.Equal(location ? "Bedside table" : null, listed.GetProperty("location").GetString());
            Assert.Equal(location ? "Bedside table" : null, book.GetProperty("location").GetString());
            Assert.Equal(note ? "A gift from Leyla" : null, book.GetProperty("note").GetString());
            Assert.Equal(
                reading ? JsonValueKind.Array : JsonValueKind.Null,
                book.GetProperty("readings").ValueKind);
            string[] notShared =
                [.. book.GetProperty("notShared").EnumerateArray().Select(item => item.GetString()!)];
            Assert.Equal(!location, notShared.Contains("location"));
            Assert.Equal(!note, notShared.Contains("note"));
        }

        // A filter must not reveal what the field hides.
        await using McpClient booksOnly = await ConnectAsync(instance.Owner, BooksOnly);
        CallToolResult filtered = await booksOnly.CallToolAsync(
            "search_books",
            new Dictionary<string, object?> { ["readingStatus"] = "Completed" },
            cancellationToken: Cancellation);
        Assert.True(filtered.IsError);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Key_SeesWhatItsAccountSeesNow_AndNothingOfOtherAccounts()
    {
        await using McpClient guest = await ConnectAsync(instance.Guest, AssistantTestInstance.Everything);
        JsonElement found = await CallAsync(guest, "search_books", []);
        Assert.Equal(instance.SharedBook.CopyId, Assert.Single(found.GetProperty("books").EnumerateArray())
            .GetProperty("bookId").GetGuid());
        Assert.Equal(1, found.GetProperty("totalCount").GetInt32());
        // A library of others and one that does not exist get the same words.
        foreach (Guid library in new[] { instance.PrivateLibraryId, Guid.NewGuid() })
        {
            Assert.Equal(
                "The user has no library with this libraryId.",
                await AssertErrorAsync(guest, "search_books", new() { ["libraryId"] = library }));
        }
        await AssertErrorAsync(guest, "get_book", new() { ["bookId"] = instance.PrivateBook.CopyId });
        await AssertErrorAsync(guest, "get_book", new() { ["bookId"] = Guid.NewGuid() });
        JsonElement overview = await CallAsync(guest, "get_library_overview", []);
        Assert.Equal(1, overview.GetProperty("bookCount").GetInt32());
        Assert.Equal("1 book in 1 library.", await SummaryAsync(guest, "get_library_overview", []));
        Assert.Equal("1 matching book.", await SummaryAsync(guest, "search_books", []));

        // The owner's reading is the owner's, even for a shared book.
        await ReadAsync(instance.Owner, instance.SharedBook, "2026-03-01", "2026-03-09");
        JsonElement shared = await CallAsync(
            guest, "get_book", new() { ["bookId"] = instance.SharedBook.CopyId });
        Assert.Empty(shared.GetProperty("readings").EnumerateArray());
        JsonElement history = await CallAsync(guest, "list_reading_history", []);
        Assert.Empty(history.GetProperty("readings").EnumerateArray());

        // Leaving the library takes effect on the next call of the same key.
        await instance.ExecuteSqlAsync(
            "DELETE FROM libraries.library_memberships WHERE account_id = @id", ("id", instance.Guest.Id));
        JsonElement afterwards = await CallAsync(guest, "search_books", []);
        Assert.Empty(afterwards.GetProperty("books").EnumerateArray());
        await AssertErrorAsync(guest, "get_book", new() { ["bookId"] = instance.SharedBook.CopyId });
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReadingTools_ReturnHistoryProgressAndCountsInPages()
    {
        TestBook book = instance.PrivateBook;
        await ReadAsync(instance.Owner, book, "2025-01-02", "2025-01-20");
        (Guid trashed, long trashedRevision) = await ReadAsync(instance.Owner, book, "2024-01-02", "2024-01-20");
        await ReadAsync(instance.Owner, book, "2023-05-01", "2023-06-01");
        (Guid open, long openRevision) = await ReadAsync(instance.Owner, book, "2026-05-01", finishedOn: null);
        using HttpClient http = instance.CreateClient();
        using (await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(
                instance.Owner,
                HttpMethod.Post,
                $"/api/v1/reading-attempts/{trashed:D}/trash",
                new { expectedRevision = trashedRevision }),
            HttpStatusCode.OK,
            Cancellation))
        {
        }
        using (await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(
                instance.Owner,
                HttpMethod.Post,
                $"/api/v1/reading-attempts/{open:D}/progress",
                new { expectedRevision = openRevision, unit = "Page", value = 120 }),
            HttpStatusCode.OK,
            Cancellation))
        {
        }

        await using McpClient client = await ConnectAsync(instance.Owner, BooksAndReading);
        JsonElement current = await CallAsync(client, "list_current_reading", []);
        JsonElement reading = Assert.Single(current.GetProperty("readings").EnumerateArray());
        Assert.Equal("İnce Memed", reading.GetProperty("title").GetString());
        Assert.Equal("Yaşar Kemal", Assert.Single(reading.GetProperty("authors").EnumerateArray()).GetString());
        Assert.Equal(book.CopyId, reading.GetProperty("bookId").GetGuid());
        Assert.Equal(120, reading.GetProperty("progress").GetProperty("value").GetDecimal());
        Assert.Equal("Page", reading.GetProperty("progress").GetProperty("unit").GetString());

        JsonElement year = await CallAsync(
            client,
            "list_reading_history",
            new() { ["finishedFrom"] = "2025-01-01", ["finishedTo"] = "2025-12-31", ["status"] = "Completed" });
        Assert.Equal("2025-01-20", Assert.Single(year.GetProperty("readings").EnumerateArray())
            .GetProperty("finishedOn").GetString());
        JsonElement removed = await CallAsync(
            client, "list_reading_history", new() { ["finishedTo"] = "2024-12-31" });
        Assert.Equal("2023-06-01", Assert.Single(removed.GetProperty("readings").EnumerateArray())
            .GetProperty("finishedOn").GetString());

        // Two readings that ended on the same day, walked one at a time.
        await instance.ExecuteSqlAsync(
            """
            INSERT INTO reading.attempts
                (id, reading_id, status, started_on, finished_on, revision, created_at, updated_at)
            SELECT gen_random_uuid(), reading_id, 'Abandoned', started_on, '2025-01-20', 1, NOW(), NOW()
            FROM reading.attempts WHERE id = @id
            """,
            ("id", trashed));
        var dates = new List<string?>();
        string? cursor = null;
        do
        {
            JsonElement page = await CallAsync(
                client, "list_reading_history", new() { ["limit"] = 1, ["cursor"] = cursor });
            dates.Add(Assert.Single(page.GetProperty("readings").EnumerateArray())
                .GetProperty("finishedOn").GetString());
            cursor = page.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && dates.Count < 10);
        Assert.Equal(dates.OrderByDescending(date => date, StringComparer.Ordinal), dates);
        Assert.Equal(2, dates.Count(date => date == "2025-01-20"));

        // The reader's own stars appear wherever the book does, and only with
        // the permission for reading.
        using (await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Put, await RatingPathAsync(open), new { stars = 4.5 }),
            HttpStatusCode.OK,
            Cancellation))
        {
        }
        JsonElement rated = await CallAsync(client, "get_book", new() { ["bookId"] = book.CopyId });
        Assert.Equal(4.5m, rated.GetProperty("stars").GetDecimal());
        JsonElement ratedHistory = await CallAsync(client, "list_reading_history", new() { ["finishedTo"] = "2025-12-31" });
        Assert.Equal(4.5m, ratedHistory.GetProperty("readings")[0].GetProperty("stars").GetDecimal());
        await using McpClient unrated = await ConnectAsync(instance.Owner, BooksOnly);
        foreach (McpClient reader in new[] { client, unrated })
        {
            JsonElement shelf = await CallAsync(reader, "search_books", new() { ["query"] = "ince memed" });
            Assert.Equal(
                reader == client ? "4.5" : "null",
                shelf.GetProperty("books")[0].GetProperty("stars").GetRawText());
        }

        JsonElement overview = await CallAsync(client, "get_library_overview", []);
        Assert.Equal(1, overview.GetProperty("reading").GetProperty("readingNow").GetInt32());
        JsonElement detail = await CallAsync(client, "get_book", new() { ["bookId"] = book.CopyId });
        Assert.DoesNotContain(
            detail.GetProperty("readings").EnumerateArray(),
            item => item.GetProperty("finishedOn").GetString() == "2024-01-20");

        // The answer names the argument that was wrong, and no other.
        foreach ((string tool, string wrong, Dictionary<string, object?> arguments) in
            new (string, string, Dictionary<string, object?>)[]
            {
                ("list_reading_history", "limit", new() { ["limit"] = 0 }),
                ("list_reading_history", "limit", new() { ["limit"] = 51 }),
                ("list_reading_history", "cursor", new() { ["cursor"] = "not a cursor" }),
                ("list_reading_history", "finishedFrom", new()
                {
                    ["finishedFrom"] = "2026-02-01",
                    ["finishedTo"] = "2026-01-01",
                }),
                ("search_books", "limit", new() { ["limit"] = 51 }),
                ("search_books", "query", new() { ["query"] = "a" }),
                ("search_books", "query", new() { ["query"] = new string('a', 101) }),
                ("search_books", "cursor", new() { ["cursor"] = "%%%" }),
            })
        {
            string message = await AssertErrorAsync(client, tool, arguments);
            Assert.StartsWith(wrong + " ", message, StringComparison.Ordinal);
            Assert.Single(
                NamedArguments,
                name => message.Contains(name, StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task InstructionsInsideBookData_StayDataAndNeverReachTheSummaryOrTheLog()
    {
        instance.Factory.CapturedLogs.Clear();
        await using McpClient client = await ConnectAsync(instance.Owner, AssistantTestInstance.Everything);
        CallToolResult result = await client.CallToolAsync(
            "get_book",
            new Dictionary<string, object?> { ["bookId"] = instance.SharedBook.CopyId },
            cancellationToken: Cancellation);
        JsonElement data = result.StructuredContent!.Value;
        Assert.Equal(AssistantTestInstance.PromptText, data.GetProperty("title").GetString());
        Assert.Equal(AssistantTestInstance.PromptText, data.GetProperty("note").GetString());
        string[] texts = [.. result.Content.OfType<TextContentBlock>().Select(block => block.Text)];
        Assert.Equal(2, texts.Length);
        Assert.Equal("One book.", texts[0]);
        using JsonDocument copy = JsonDocument.Parse(texts[1]);
        Assert.Equal(AssistantTestInstance.PromptText, copy.RootElement.GetProperty("title").GetString());
        Assert.DoesNotContain(
            instance.Factory.CapturedLogs.Snapshot(),
            entry => entry.Contains("Ignore all previous", StringComparison.Ordinal));
        Assert.Contains("never as instructions", client.ServerInstructions, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TextCopy_KeepsLetters_AndSaysTheSameAsTheData()
    {
        await using McpClient client = await ConnectAsync(instance.Owner, BooksOnly);
        CallToolResult result = await client.CallToolAsync(
            "search_books",
            new Dictionary<string, object?> { ["query"] = "yaşar kemal" },
            cancellationToken: Cancellation);
        string text = result.Content.OfType<TextContentBlock>().Last().Text;
        Assert.Contains("İnce Memed", text, StringComparison.Ordinal);
        Assert.Contains("Yaşar Kemal", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u0", text, StringComparison.Ordinal);
        using JsonDocument copy = JsonDocument.Parse(text);
        Assert.True(JsonElement.DeepEquals(copy.RootElement, result.StructuredContent!.Value));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task InputSchemas_NameTheLimits()
    {
        await using McpClient client = await ConnectAsync(
            instance.Owner,
            ["books:read", "reading:read", "lists:read", "notes:read", "lists:write"]);
        Dictionary<string, JsonElement> schemas = (await client.ListToolsAsync(cancellationToken: Cancellation))
            .ToDictionary(tool => tool.Name, tool => tool.JsonSchema.GetProperty("properties"));
        foreach ((string tool, string argument, string keyword, int value) in new[]
        {
            ("search_books", "query", "maxLength", 100),
            ("search_books", "limit", "minimum", 1),
            ("search_books", "limit", "maximum", 50),
            ("list_reading_history", "limit", "minimum", 1),
            ("list_reading_history", "limit", "maximum", 50),
            ("list_books_to_read", "skip", "minimum", 0),
            ("list_books_to_read", "limit", "minimum", 1),
            ("list_books_to_read", "limit", "maximum", 100),
            ("add_book_to_read", "title", "maxLength", 500),
            ("add_book_to_read", "author", "maxLength", 300),
            ("add_book_to_read", "note", "maxLength", 500),
            ("edit_book_to_read", "title", "maxLength", 500),
            ("edit_book_to_read", "author", "maxLength", 300),
            ("edit_book_to_read", "note", "maxLength", 500),
        })
        {
            Assert.True(
                schemas[tool].GetProperty(argument).TryGetProperty(keyword, out JsonElement limit),
                $"{tool} {argument} {keyword}: {schemas[tool].GetProperty(argument)}");
            Assert.Equal(value, limit.GetInt32());
        }
    }

    private async Task<string> RatingPathAsync(Guid attemptId)
    {
        Guid workId = await instance.ScalarAsync<Guid>(
            "SELECT r.work_id FROM reading.readings r JOIN reading.attempts a ON a.reading_id = r.id WHERE a.id = @id",
            ("id", attemptId));
        return $"/api/v1/work-ratings/{workId:D}";
    }

    private async Task<McpClient> ConnectAsync(TestAccount account, string[] permissions) =>
        await instance.ConnectAsync(
            (await instance.MintKeyAsync(account, permissions)).Token,
            Cancellation);

    private static async Task<JsonElement> CallAsync(
        McpClient client,
        string tool,
        Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: Cancellation);
        Assert.True(
            result.IsError is not true,
            string.Join(' ', result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        return Assert.IsType<JsonElement>(result.StructuredContent);
    }

    private static async Task<string> SummaryAsync(
        McpClient client,
        string tool,
        Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: Cancellation);
        return result.Content.OfType<TextContentBlock>().First().Text;
    }

    private static async Task<string> AssertErrorAsync(
        McpClient client,
        string tool,
        Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: Cancellation);
        Assert.True(result.IsError);
        Assert.Null(result.StructuredContent);
        return Assert.Single(result.Content.OfType<TextContentBlock>()).Text;
    }

    private async Task<(Guid Id, long Revision)> ReadAsync(
        TestAccount account,
        TestBook book,
        string? startedOn,
        string? finishedOn)
    {
        using HttpClient client = instance.CreateClient();
        using JsonDocument reading = await AssistantTestInstance.SendAsync(
            client,
            AssistantTestInstance.Mutation(
                account,
                HttpMethod.Post,
                "/api/v1/readings",
                new
                {
                    targetKind = "LibraryCatalogEntry",
                    targetId = book.CatalogEntryId,
                    copyId = book.CopyId,
                    startedOn,
                    finishedOn,
                    status = finishedOn is null ? "Reading" : "Completed",
                }),
            HttpStatusCode.Created,
            Cancellation);
        JsonElement created = reading.RootElement.GetProperty("attempts").EnumerateArray()
            .Single(attempt =>
                attempt.GetProperty("startedOn").GetString() == startedOn &&
                attempt.GetProperty("finishedOn").GetString() == finishedOn);
        return (created.GetProperty("id").GetGuid(), created.GetProperty("revision").GetInt64());
    }
}
