using System.Net;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// What an assistant may change beside the list to read and the categories.
public sealed class AssistantChangeIntegrationTests(AssistantTestInstance instance)
    : IClassFixture<AssistantTestInstance>
{
    private static readonly string[] Everything =
    [
        "books:read", "books:write", "locations:read", "locations:write", "reading:read", "reading:write",
        "sessions:write", "goals:read", "goals:write", "notes:read", "reading-notes:read", "reading-notes:write",
    ];

    private static readonly string[] Somebody = ["Somebody"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Reading_IsWrittenDownOnceAndByTheRulesOfTheReader()
    {
        (Guid keyId, McpClient client) = await ConnectAsync(instance.Owner, Everything);
        await using McpClient own = client;
        Guid book = await AddBookAsync("Mavi Vapur");

        // Nothing is open yet, so there is nothing to finish.
        await ErrorAsync(client, "change_reading_status", new() { ["bookId"] = book, ["status"] = "Completed" });
        await ErrorAsync(client, "record_reading_progress", new() { ["bookId"] = book, ["page"] = 5 });
        JsonElement started = await CallAsync(client, "start_reading", new() { ["bookId"] = book, ["startedOn"] = "2026-01-02" });
        Assert.Equal("Reading", started.GetProperty("reading").GetProperty("status").GetString());
        await ErrorAsync(client, "start_reading", new() { ["bookId"] = book });

        JsonElement progress = await CallAsync(client, "record_reading_progress", new() { ["bookId"] = book, ["page"] = 42 });
        Assert.Equal(42, progress.GetProperty("reading").GetProperty("progress").GetProperty("value").GetDecimal());
        await ErrorAsync(client, "record_reading_progress", new() { ["bookId"] = book });
        await ErrorAsync(client, "record_reading_progress", new() { ["bookId"] = book, ["page"] = 1, ["percent"] = 1 });
        await ErrorAsync(client, "record_reading_progress", new() { ["bookId"] = book, ["percent"] = 101 });

        Assert.True((await CallAsync(client, "change_reading_status", new() { ["bookId"] = book, ["status"] = "Paused" })).GetProperty("changed").GetBoolean());
        Assert.False((await CallAsync(client, "change_reading_status", new() { ["bookId"] = book, ["status"] = "Paused" })).GetProperty("changed").GetBoolean());
        await ErrorAsync(client, "change_reading_status", new() { ["bookId"] = book, ["status"] = "Paused", ["finishedOn"] = "2026-02-03" });
        await ErrorAsync(client, "change_reading_status", new() { ["bookId"] = book, ["status"] = "Completed", ["finishedOn"] = "2999-01-01" });
        JsonElement finished = await CallAsync(
            client, "change_reading_status", new() { ["bookId"] = book, ["status"] = "Completed", ["finishedOn"] = "2026-02-03" });
        Assert.Equal("2026-02-03", finished.GetProperty("reading").GetProperty("finishedOn").GetString());

        // An earlier reading, by its year alone; told twice, kept once.
        JsonElement past = await CallAsync(client, "add_past_reading", new() { ["bookId"] = book, ["finishedYear"] = 2010 });
        Assert.Equal(2010, past.GetProperty("reading").GetProperty("finishedYear").GetInt32());
        Assert.False((await CallAsync(client, "add_past_reading", new() { ["bookId"] = book, ["finishedYear"] = 2010 })).GetProperty("changed").GetBoolean());
        await ErrorAsync(client, "add_past_reading", new() { ["bookId"] = book, ["finishedYear"] = 2999 });

        Assert.Equal(3.25m, (await CallAsync(client, "rate_book", new() { ["bookId"] = book, ["stars"] = 3.25 })).GetProperty("stars").GetDecimal());
        Assert.False((await CallAsync(client, "rate_book", new() { ["bookId"] = book, ["stars"] = 3.25 })).GetProperty("changed").GetBoolean());
        JsonElement rated = await CallAsync(client, "rate_book", new() { ["bookId"] = book, ["stars"] = 5 });
        Assert.Equal(3.25m, rated.GetProperty("previousStars").GetDecimal());
        await ErrorAsync(client, "rate_book", new() { ["bookId"] = book, ["stars"] = 3.1 });
        await ErrorAsync(client, "rate_book", new() { ["bookId"] = Guid.NewGuid(), ["stars"] = 3 });

        JsonElement seen = await CallAsync(client, "get_book", new() { ["bookId"] = book });
        Assert.Equal(2, seen.GetProperty("readings").GetArrayLength());

        // Seven changes, seven entries, and none for what was refused or the same.
        Assert.Equal(
            "BookRated 2, PastReadingAdded 1, ProgressRecorded 1, ReadingStarted 1, ReadingStatusChanged 2",
            await LogAsync(keyId));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Timer_RunsOnceAndStops()
    {
        (Guid keyId, McpClient client) = await ConnectAsync(instance.Owner, ["reading:read", "sessions:write"]);
        await using McpClient own = client;
        Guid book = await AddBookAsync("Yıldız Tozu");
        await ErrorAsync(client, "stop_reading_session", []);
        await ErrorAsync(client, "start_reading_session", new() { ["bookId"] = book });
        (_, McpClient reader) = await ConnectAsync(instance.Owner, Everything);
        await using (reader)
        {
            await CallAsync(reader, "start_reading", new() { ["bookId"] = book });
        }

        JsonElement started = await CallAsync(client, "start_reading_session", new() { ["bookId"] = book });
        Assert.Equal("Yıldız Tozu", started.GetProperty("bookTitle").GetString());
        JsonElement again = await CallAsync(client, "start_reading_session", []);
        Assert.Equal(started.GetProperty("startedAt").GetString(), again.GetProperty("startedAt").GetString());
        JsonElement current = await CallAsync(client, "list_current_reading", []);
        Assert.Equal("Yıldız Tozu", current.GetProperty("runningSession").GetProperty("bookTitle").GetString());
        JsonElement stopped = await CallAsync(client, "stop_reading_session", []);
        Assert.NotEqual(JsonValueKind.Null, stopped.GetProperty("endedAt").ValueKind);
        current = await CallAsync(client, "list_current_reading", []);
        Assert.Equal(JsonValueKind.Null, current.GetProperty("runningSession").ValueKind);
        Assert.Equal("SessionStarted 1, SessionStopped 1", await LogAsync(keyId));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NotesAndGoal_CanBeGivenBack()
    {
        (Guid keyId, McpClient client) = await ConnectAsync(instance.Owner, Everything);
        await using McpClient own = client;
        Guid book = await AddBookAsync("Taş ve Gölge");
        await ErrorAsync(client, "add_reading_note", new() { ["bookId"] = book });
        JsonElement added = await CallAsync(
            client, "add_reading_note", new() { ["bookId"] = book, ["quote"] = "Taş susar.", ["text"] = "Güzel", ["page"] = 7 });
        Guid note = added.GetProperty("note").GetProperty("noteId").GetGuid();
        Assert.False((await CallAsync(
            client, "add_reading_note", new() { ["bookId"] = book, ["quote"] = "Taş susar.", ["text"] = "Güzel", ["page"] = 7 })).GetProperty("changed").GetBoolean());

        JsonElement changed = await CallAsync(client, "change_reading_note", new() { ["noteId"] = note, ["text"] = "", ["page"] = 0 });
        Assert.Equal("Taş susar.", changed.GetProperty("note").GetProperty("quote").GetString());
        Assert.Equal(JsonValueKind.Null, changed.GetProperty("note").GetProperty("text").ValueKind);
        Assert.Equal(JsonValueKind.Null, changed.GetProperty("note").GetProperty("page").ValueKind);
        Assert.Equal("Güzel", changed.GetProperty("previous").GetProperty("text").GetString());
        // A note without any words would be a deleted one.
        await ErrorAsync(client, "change_reading_note", new() { ["noteId"] = note, ["quote"] = "" });
        await ErrorAsync(client, "change_reading_note", new() { ["noteId"] = Guid.NewGuid(), ["text"] = "x" });
        JsonElement listed = await CallAsync(client, "list_reading_notes", new() { ["bookId"] = book });
        Assert.Equal(note, Assert.Single(listed.GetProperty("notes").EnumerateArray()).GetProperty("noteId").GetGuid());

        // Another member cannot touch it, and learns nothing.
        (_, McpClient guest) = await ConnectAsync(instance.Guest, Everything);
        await using (guest)
        {
            await ErrorAsync(guest, "change_reading_note", new() { ["noteId"] = note, ["text"] = "Mine" });
        }

        Assert.Equal(12, (await CallAsync(client, "set_reading_goal", new() { ["targetBooks"] = 12 })).GetProperty("targetBooks").GetInt32());
        Assert.Equal(12, (await CallAsync(client, "set_reading_goal", new() { ["targetBooks"] = 20 })).GetProperty("previousTargetBooks").GetInt32());
        await ErrorAsync(client, "set_reading_goal", new() { ["targetBooks"] = 0 });
        await ErrorAsync(client, "set_reading_goal", new() { ["targetBooks"] = 5, ["year"] = 1200 });
        Assert.Equal("GoalSet 2, NoteAdded 1, NoteChanged 1", await LogAsync(keyId));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Book_IsCorrectedMovedAndArchived_ByWhoMayEditIt()
    {
        (Guid keyId, McpClient client) = await ConnectAsync(instance.Owner, Everything);
        await using McpClient own = client;
        Guid library = instance.SharedLibraryId;
        Guid book = await AddBookAsync("Kuzey Isigi", library, "Kapağı yırtık");
        JsonElement corrected = await CallAsync(client, "edit_book", new()
        {
            ["bookId"] = book,
            ["title"] = "Kuzey Işığı",
            ["translators"] = (string[])["Bir Çevirmen"],
            ["pageCount"] = 210,
            ["isbn"] = "978-0-306-40615-7",
        });
        Assert.Equal(
            ["title: Kuzey Isigi > Kuzey Işığı", "translators:  > Bir Çevirmen", "pageCount:  > 210", "isbn:  > 9780306406157"],
            Details(corrected));
        // Said again it is no change; an impossible value changes nothing.
        Assert.False((await CallAsync(client, "edit_book", new() { ["bookId"] = book, ["pageCount"] = 210 })).GetProperty("changed").GetBoolean());
        await ErrorAsync(client, "edit_book", new() { ["bookId"] = book, ["isbn"] = "9780306406158", ["title"] = "Yanlış" });
        Assert.Equal(["pageCount: 210 > "], Details(await CallAsync(
            client, "edit_book", new() { ["bookId"] = book, ["clear"] = (string[])["PageCount"] })));

        JsonElement overview = await CallAsync(client, "get_library_overview", []);
        JsonElement place = overview.GetProperty("libraries").EnumerateArray()
            .Single(item => item.GetProperty("libraryId").GetGuid() == library)
            .GetProperty("places")[0];
        Assert.Equal(
            [$"place:  > {place.GetProperty("name").GetString()}"],
            Details(await CallAsync(client, "move_book", new() { ["bookId"] = book, ["placeId"] = place.GetProperty("placeId").GetGuid() })));
        await ErrorAsync(client, "move_book", new() { ["bookId"] = book, ["placeId"] = Guid.NewGuid() });

        Assert.Equal(["archived: no > yes"], Details(await CallAsync(client, "archive_book", new() { ["bookId"] = book, ["archived"] = true })));
        await ErrorAsync(client, "move_book", new() { ["bookId"] = book, ["placeId"] = null });
        Assert.Equal(["archived: yes > no"], Details(await CallAsync(client, "archive_book", new() { ["bookId"] = book, ["archived"] = false })));
        // The rest of the copy is as it was.
        Assert.Equal("Kapağı yırtık", (await CallAsync(client, "get_book", new() { ["bookId"] = book })).GetProperty("note").GetString());

        // A viewer has the permission of the key, but not of the library.
        (_, McpClient guest) = await ConnectAsync(instance.Guest, Everything);
        await using (guest)
        {
            await ErrorAsync(guest, "edit_book", new() { ["bookId"] = book, ["title"] = "Mine" });
            await ErrorAsync(guest, "archive_book", new() { ["bookId"] = book, ["archived"] = true });
            await ErrorAsync(guest, "edit_book", new() { ["bookId"] = instance.PrivateBook.CopyId, ["title"] = "Mine" });
        }
        Assert.Equal("BookCorrected 2, CopyArchived 1, CopyMoved 1, CopyRestored 1", await LogAsync(keyId));
        Assert.Equal("WriteBooksPlacesReadingsTimerGoalNotesReadSensitive", await instance.ScalarAsync<string>(
            "SELECT DISTINCT authorization_summary FROM identity.security_audit_events WHERE resource_id = @key AND event = 'AssistantDataChanged'",
            ("key", keyId)));
        Assert.DoesNotContain(
            instance.Factory.CapturedLogs.Snapshot(),
            entry => entry.Contains("Kuzey", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task WhatAnAssistantChanged_StaysWhenTheImportIsUndone()
    {
        string imports = $"/api/v1/libraries/{instance.PrivateLibraryId:D}/book-imports";
        var importId = Guid.NewGuid();
        // By title: what the assistant does with the book, and why it stays.
        (string Title, string? Reason, string? Tool, Dictionary<string, object?> Arguments)[] books =
        [
            ("Imported and corrected", "Details", "edit_book", new() { ["pageCount"] = 210 }),
            ("Imported and archived", "Copy", "archive_book", new() { ["archived"] = true }),
            ("Imported and rated", "Reading", "rate_book", new() { ["stars"] = 5 }),
            ("Imported and noted", "Reading", "add_reading_note", new() { ["text"] = "Güzel" }),
            ("Imported and read on", "Reading", "record_reading_progress", new() { ["page"] = 42 }),
            ("Imported and read before", "Reading", "add_past_reading", new() { ["finishedYear"] = 2010 }),
            ("Imported and left alone", null, null, []),
        ];
        using HttpClient http = instance.CreateClient();
        Task<JsonDocument> SendAsync(HttpMethod method, string path, object? body = null) => AssistantTestInstance.SendAsync(
            http, AssistantTestInstance.Mutation(instance.Owner, method, path, body), HttpStatusCode.OK, Cancellation);
        (await SendAsync(HttpMethod.Post, imports, new
        {
            source = "goodreads",
            importId,
            rows = books.Select((book, index) => new
            {
                sourceId = $"assistant-{index}",
                book = new { title = book.Title, authors = Somebody, format = "Print", copyMedium = "Physical" },
                place = "Shelf",
                // An earlier reading is refused while the book is being read.
                status = book.Tool == "add_past_reading" ? "Finished" : "Reading",
            }),
        })).Dispose();

        (_, McpClient client) = await ConnectAsync(instance.Owner, Everything);
        await using (client)
        {
            foreach (var book in books.Where(book => book.Tool is not null))
            {
                book.Arguments["bookId"] = await instance.ScalarAsync<Guid>(
                    "SELECT copy_id FROM intake.import_rows WHERE import_id = @id AND title = @title",
                    ("id", importId), ("title", book.Title));
                JsonElement answer = await CallAsync(client, book.Tool!, book.Arguments);
                Assert.True(answer.GetProperty("changed").GetBoolean(), book.Title);
            }
        }

        using JsonDocument preview = await SendAsync(HttpMethod.Get, $"{imports}/{importId:D}/undo");
        Assert.Equal(
            books.Where(book => book.Reason is not null).Select(book => $"{book.Title}: {book.Reason}"),
            preview.RootElement.GetProperty("kept").EnumerateArray().Select(item =>
                $"{item.GetProperty("title").GetString()}: {item.GetProperty("reason").GetString()}"));
        using JsonDocument undone = await SendAsync(HttpMethod.Post, $"{imports}/{importId:D}/undo",
            new { confirmationToken = preview.RootElement.GetProperty("confirmationToken").GetString() });
        Assert.Equal(6, undone.RootElement.GetProperty("keptCount").GetInt32());
        Assert.Equal(6, await instance.ScalarAsync<long>(
            "SELECT count(*) FROM catalog.editions WHERE printed_title LIKE 'Imported and %'"));
    }

    private static string[] Details(JsonElement change) =>
    [
        .. change.GetProperty("details").EnumerateArray().Select(detail =>
            $"{detail.GetProperty("detail").GetString()}: {detail.GetProperty("before").GetString()} > {detail.GetProperty("after").GetString()}"),
    ];

    private Task<string> LogAsync(Guid keyId) => instance.ScalarAsync<string>(
        """
        SELECT coalesce(string_agg(reason || ' ' || times, ', ' ORDER BY reason), '')
        FROM (
            SELECT reason, count(*) AS times
            FROM identity.security_audit_events
            WHERE event = 'AssistantDataChanged' AND resource_id = @key
            GROUP BY reason) AS changes
        """,
        ("key", keyId));

    private async Task<Guid> AddBookAsync(string title, Guid? library = null, string? note = null)
    {
        using HttpClient http = instance.CreateClient();
        using JsonDocument book = await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(
                instance.Owner,
                HttpMethod.Post,
                $"/api/v1/libraries/{library ?? instance.PrivateLibraryId:D}/books",
                new { title, authors = Somebody, format = "Print", copyMedium = "Physical", note }),
            HttpStatusCode.Created,
            Cancellation);
        return book.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<(Guid KeyId, McpClient Client)> ConnectAsync(TestAccount account, string[] permissions)
    {
        TestKey key = await instance.MintKeyAsync(account, permissions);
        return (key.Id, await instance.ConnectAsync(key.Token, Cancellation));
    }

    private static async Task<JsonElement> CallAsync(
        McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: Cancellation);
        Assert.True(
            result.IsError is not true,
            $"{tool}: {string.Join(' ', result.Content.OfType<TextContentBlock>().Select(block => block.Text))}");
        return Assert.IsType<JsonElement>(result.StructuredContent);
    }

    private static async Task ErrorAsync(
        McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: Cancellation);
        Assert.True(result.IsError is true, $"{tool} was not refused.");
    }
}
