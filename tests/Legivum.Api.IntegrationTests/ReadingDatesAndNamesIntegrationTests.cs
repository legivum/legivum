using System.Net;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class ReadingDatesAndNamesIntegrationTests(AssistantTestInstance instance)
    : IClassFixture<AssistantTestInstance>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReadingHistory_KeepsUnknownDatesUnknown_AndPutsThemLast()
    {
        TestBook book = instance.PrivateBook;
        await RecordReadAsync(book);
        await RecordReadAsync(book);
        await RecordReadAsync(book, finishedYear: 2023);
        await RecordReadAsync(book, finishedOn: "2023-06-01");
        await RecordReadAsync(book, finishedOn: "2022-12-31");
        await using McpClient client = await ConnectAsync(instance.Owner, ["books:read", "reading:read"]);

        async Task<string[]> WalkAsync(Dictionary<string, object?> arguments)
        {
            var seen = new List<string>();
            string? cursor = null;
            do
            {
                JsonElement page = await CallAsync(
                    client,
                    "list_reading_history",
                    new(arguments) { ["limit"] = 1, ["cursor"] = cursor });
                JsonElement item = Assert.Single(page.GetProperty("readings").EnumerateArray());
                seen.Add(item.GetProperty("finishedOn").GetString() ??
                    (item.GetProperty("finishedYear") is { ValueKind: JsonValueKind.Number } year
                        ? year.GetRawText()
                        : "unknown"));
                cursor = page.GetProperty("nextCursor").GetString();
            }
            while (cursor is not null && seen.Count < 10);
            return [.. seen];
        }

        Assert.Equal(["2023-06-01", "2023", "2022-12-31", "unknown", "unknown"], await WalkAsync([]));
        Assert.Equal(
            ["2023-06-01", "2023"],
            await WalkAsync(new() { ["finishedFrom"] = "2023-01-01", ["finishedTo"] = "2023-12-31" }));
        // Part of a year does not say that the book was read in that part.
        Assert.Equal(["2023-06-01"], await WalkAsync(new() { ["finishedFrom"] = "2023-01-02" }));
        Assert.Equal(
            ["2023-06-01", "2022-12-31"],
            await WalkAsync(new() { ["finishedTo"] = "2023-12-30" }));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Readings_ShowTheNameTheBookHasNow()
    {
        TestBook book = instance.SharedBook;
        Guid attempt = await RecordAsync(new
        {
            targetKind = "LibraryCatalogEntry",
            targetId = book.CatalogEntryId,
            copyId = book.CopyId,
        });
        await instance.ExecuteSqlAsync(
            """
            INSERT INTO reading.sessions
                (id, account_id, reading_id, started_at, ended_at, time_zone_id, utc_offset_minutes,
                 source, revision, times_known, created_at, updated_at)
            SELECT gen_random_uuid(), reading.account_id, reading.id, NOW() - INTERVAL '1 hour', NOW(),
                   'Europe/Istanbul', 180, 'Manual', 1, TRUE, NOW(), NOW()
            FROM reading.readings reading
            JOIN reading.attempts attempt ON attempt.reading_id = reading.id
            WHERE attempt.id = @id
            """,
            ("id", attempt));
        await instance.ExecuteSqlAsync(
            """
            UPDATE catalog.editions SET printed_title = 'Kervankıran'
            WHERE id = (SELECT edition_id FROM reading.attempts WHERE id = @id)
            """,
            ("id", attempt));

        await using McpClient client = await ConnectAsync(instance.Owner, ["books:read", "reading:read"]);
        JsonElement current = await CallAsync(client, "list_current_reading", []);
        Assert.Equal(
            "Kervankıran",
            Assert.Single(current.GetProperty("readings").EnumerateArray()).GetProperty("title").GetString());
        JsonElement detail = await CallAsync(client, "get_book", new() { ["bookId"] = book.CopyId });
        Assert.Equal("Kervankıran", detail.GetProperty("readings")[0].GetProperty("title").GetString());

        using HttpClient http = instance.CreateClient();
        using JsonDocument list = await GetAsOwnerAsync(http, "/api/v1/readings?limit=20");
        JsonElement listed = Assert.Single(
            list.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("title").GetString() == "Kervankıran");
        using JsonDocument one = await GetAsOwnerAsync(
            http, $"/api/v1/readings/{listed.GetProperty("id").GetGuid():D}");
        Assert.Equal("Kervankıran", one.RootElement.GetProperty("title").GetString());
        using JsonDocument sessions = await GetAsOwnerAsync(http, "/api/v1/reading-sessions?limit=20");
        Assert.Equal(
            "Kervankıran",
            Assert.Single(sessions.RootElement.GetProperty("items").EnumerateArray())
                .GetProperty("readingTitle").GetString());
    }

    // Records a book read earlier, with only what the reader remembers.
    private Task<Guid> RecordReadAsync(TestBook book, string? finishedOn = null, int? finishedYear = null) =>
        RecordAsync(new
        {
            targetKind = "LibraryCatalogEntry",
            targetId = book.CatalogEntryId,
            copyId = book.CopyId,
            status = "Completed",
            finishedOn,
            finishedYear,
        });

    private async Task<Guid> RecordAsync(object request)
    {
        using HttpClient http = instance.CreateClient();
        using JsonDocument created = await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Post, "/api/v1/readings", request),
            HttpStatusCode.Created,
            Cancellation);
        // The attempt recorded last comes first.
        return created.RootElement.GetProperty("attempts")[0].GetProperty("id").GetGuid();
    }

    private Task<JsonDocument> GetAsOwnerAsync(HttpClient http, string path) =>
        AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Get, path),
            HttpStatusCode.OK,
            Cancellation);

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
        Assert.NotEqual(true, result.IsError);
        return Assert.IsType<JsonElement>(result.StructuredContent);
    }
}
