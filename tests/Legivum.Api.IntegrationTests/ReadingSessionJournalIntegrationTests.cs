using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class ReadingSessionJournalIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>, IAsyncLifetime
{
    private const string Sessions = "/api/v1/reading-sessions";
    private static readonly DateTimeOffset Evening = new(2026, 8, 1, 17, 0, 0, TimeSpan.Zero);
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));
    private HttpClient client = null!;
    private string cookie = string.Empty;
    private string csrf = string.Empty;
    private Guid readingId;
    private Guid foreignReadingId;
    private Guid foreignSessionId;

    public async ValueTask InitializeAsync()
    {
        client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        Guid accountId;
        string credential = await factory.IssueSetupCredentialAsync(timeout.Token);
        using HttpResponseMessage setup = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username = "Reader",
                password = "correct horse battery staple 2026",
            },
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        cookie = string.Join("; ", setup.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]));
        using (JsonDocument body = await ReadJsonAsync(setup))
        {
            accountId = body.RootElement.GetProperty("accountId").GetGuid();
            csrf = body.RootElement.GetProperty("csrfToken").GetString()!;
        }

        (readingId, _) = await InsertReadingAsync(accountId);
        (foreignReadingId, foreignSessionId) = await InsertReadingAsync(Guid.CreateVersion7());
    }

    public ValueTask DisposeAsync()
    {
        client.Dispose();
        timeout.Dispose();
        return ValueTask.CompletedTask;
    }

    // One account per instance setup, so the journal's whole life is one story.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task PastSessions_CanBeRecordedCorrectedTrashedAndRestoredByTheirReaderOnly()
    {
        await RecordIsRepeatableAndValidatedAsync();
        await CorrectionNeedsTheLatestRevisionAsync();
        await TrashHidesTheSessionUntilItIsRestoredAsync();
        await UnknownTimesCarryOnlyTheDurationAsync();
        await OtherAccountsAreNotFoundAsync();
        await PagesKeepEverySessionReachableAsync();
        await TimerStartedWithoutAConnectionIsTakenOnceAsync();
    }

    private async Task TimerStartedWithoutAConnectionIsTakenOnceAsync()
    {
        var id = Guid.CreateVersion7();
        DateTimeOffset start = DateTimeOffset.UtcNow.AddMinutes(-50);
        object Starting(Guid sessionId, DateTimeOffset startedAt) => new
        {
            readingId,
            timeZoneId = "UTC",
            utcOffsetMinutes = 0,
            sessionId,
            startedAt,
        };
        await ExpectProblemAsync(
            HttpStatusCode.BadRequest, "legivum.reading.invalid_request",
            HttpMethod.Post, Sessions, Starting(id, DateTimeOffset.UtcNow.AddMinutes(5)));
        await ExpectProblemAsync(
            HttpStatusCode.Conflict, "legivum.reading.session_conflict",
            HttpMethod.Post, Sessions, Starting(foreignSessionId, start));
        using JsonDocument started = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, Sessions, Starting(id, start));
        Assert.Equal(id, started.RootElement.GetProperty("id").GetGuid());
        Assert.Equal("Web", started.RootElement.GetProperty("source").GetString());
        using JsonDocument again = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Post, Sessions, Starting(id, start));
        Assert.Equal(id, again.RootElement.GetProperty("id").GetGuid());

        // One timer at a time: another start hears of the one that runs.
        using JsonDocument other = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Post, Sessions, Starting(Guid.CreateVersion7(), start));
        Assert.Equal(id, other.RootElement.GetProperty("id").GetGuid());

        await ExpectProblemAsync(
            HttpStatusCode.BadRequest, "legivum.reading.invalid_request",
            HttpMethod.Post, $"{Sessions}/{id:D}/stop",
            new { expectedRevision = 1, endedAt = DateTimeOffset.UtcNow.AddMinutes(5) });
        using JsonDocument stopped = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Post, $"{Sessions}/{id:D}/stop",
            new { expectedRevision = 1, endedAt = start.AddMinutes(20), note = "In the metro" });
        Assert.Equal(1_200, stopped.RootElement.GetProperty("durationSeconds").GetInt64());
        using JsonDocument late = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Post, Sessions, Starting(id, start));
        Assert.Equal(2, late.RootElement.GetProperty("revision").GetInt64());
    }

    private async Task RecordIsRepeatableAndValidatedAsync()
    {
        var id = Guid.CreateVersion7();
        object request = Recording(id, Evening, Evening.AddMinutes(45), " Book one ");
        using JsonDocument created = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, $"{Sessions}/completed", request);
        Assert.Equal(id, created.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(2_700, created.RootElement.GetProperty("durationSeconds").GetInt64());
        Assert.Equal("Book one", created.RootElement.GetProperty("note").GetString());
        Assert.Equal("Manual", created.RootElement.GetProperty("source").GetString());
        Assert.False(created.RootElement.GetProperty("overlapsAnother").GetBoolean());

        using JsonDocument repeated = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Post, $"{Sessions}/completed", request);
        Assert.Equal(1, repeated.RootElement.GetProperty("revision").GetInt64());
        Assert.Equal([id], await ListedAsync());

        // Overlaps are allowed and only reported; touching ends do not overlap.
        using JsonDocument overlapping = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, $"{Sessions}/completed",
            Recording(Guid.CreateVersion7(), Evening.AddMinutes(30), Evening.AddMinutes(60)));
        Assert.True(overlapping.RootElement.GetProperty("overlapsAnother").GetBoolean());
        using JsonDocument following = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, $"{Sessions}/completed",
            Recording(Guid.CreateVersion7(), Evening.AddMinutes(60), Evening.AddMinutes(70)));
        Assert.False(following.RootElement.GetProperty("overlapsAnother").GetBoolean());

        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (object invalid in new[]
                 {
                     Recording(Guid.CreateVersion7(), Evening, Evening.AddMinutes(-1)),
                     Recording(Guid.CreateVersion7(), now.AddMinutes(-5), now.AddMinutes(30)),
                     Recording(Guid.Empty, Evening, Evening.AddMinutes(1)),
                     Recording(Guid.CreateVersion7(), Evening, Evening.AddMinutes(1), offset: 60),
                     Recording(Guid.CreateVersion7(), Evening, Evening.AddMinutes(1), new string('x', 2_001)),
                 })
        {
            await ExpectProblemAsync(
                HttpStatusCode.BadRequest, "legivum.reading.invalid_request",
                HttpMethod.Post, $"{Sessions}/completed", invalid);
        }

        using var withoutCsrf = new HttpRequestMessage(HttpMethod.Post, $"{Sessions}/completed")
        {
            Content = JsonContent.Create(request),
        };
        withoutCsrf.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage refused = await client.SendAsync(withoutCsrf, timeout.Token);
        Assert.False(refused.IsSuccessStatusCode);
    }

    private async Task CorrectionNeedsTheLatestRevisionAsync()
    {
        var id = Guid.CreateVersion7();
        DateTimeOffset start = Evening.AddDays(1);
        using JsonDocument _ = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, $"{Sessions}/completed",
            Recording(id, start, start.AddMinutes(20)));

        using JsonDocument corrected = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Put, $"{Sessions}/{id:D}",
            Correction(1, start.AddHours(-1), start.AddMinutes(30), "Moved"));
        Assert.Equal(2, corrected.RootElement.GetProperty("revision").GetInt64());
        Assert.Equal(5_400, corrected.RootElement.GetProperty("durationSeconds").GetInt64());
        Assert.Equal("Moved", corrected.RootElement.GetProperty("note").GetString());

        await ExpectProblemAsync(
            HttpStatusCode.Conflict, "legivum.reading.revision_conflict",
            HttpMethod.Put, $"{Sessions}/{id:D}",
            Correction(1, start, start.AddMinutes(5), "Stale"));
        await ExpectProblemAsync(
            HttpStatusCode.Conflict, "legivum.reading.revision_conflict",
            HttpMethod.Post, $"{Sessions}/{id:D}/trash", new { expectedRevision = 1 });
        await ExpectProblemAsync(
            HttpStatusCode.BadRequest, "legivum.reading.invalid_request",
            HttpMethod.Put, $"{Sessions}/{id:D}",
            Correction(2, start, start.AddMinutes(-5), "Reversed"));
    }

    private async Task TrashHidesTheSessionUntilItIsRestoredAsync()
    {
        var id = Guid.CreateVersion7();
        DateTimeOffset start = Evening.AddDays(2);
        using JsonDocument _ = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, $"{Sessions}/completed",
            Recording(id, start, start.AddMinutes(20)));

        using JsonDocument trashed = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Post, $"{Sessions}/{id:D}/trash",
            new { expectedRevision = 1 });
        Assert.DoesNotContain(id, await ListedAsync());
        Assert.Equal([id], await ListedAsync(trashed: true));
        await ExpectProblemAsync(
            HttpStatusCode.Conflict, "legivum.reading.session_conflict",
            HttpMethod.Put, $"{Sessions}/{id:D}",
            Correction(2, start, start.AddMinutes(5), null));
        // A trashed session no longer takes up its time.
        using JsonDocument sameTime = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, $"{Sessions}/completed",
            Recording(Guid.CreateVersion7(), start, start.AddMinutes(20)));
        Assert.False(sameTime.RootElement.GetProperty("overlapsAnother").GetBoolean());

        await ExpectProblemAsync(
            HttpStatusCode.Conflict, "legivum.reading.revision_conflict",
            HttpMethod.Post, $"{Sessions}/{id:D}/restore", new { expectedRevision = 1 });
        using JsonDocument restored = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Post, $"{Sessions}/{id:D}/restore",
            new { expectedRevision = 2 });
        Assert.Equal(3, restored.RootElement.GetProperty("revision").GetInt64());
        Assert.True(restored.RootElement.GetProperty("overlapsAnother").GetBoolean());
        Assert.Contains(id, await ListedAsync());
        Assert.Empty(await ListedAsync(trashed: true));
    }

    private async Task UnknownTimesCarryOnlyTheDurationAsync()
    {
        // The day starts at 21:00 UTC in Istanbul; a timed session shares that hour.
        DateTimeOffset day = Evening.AddDays(4).AddHours(4);
        using JsonDocument timed = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, $"{Sessions}/completed",
            Recording(Guid.CreateVersion7(), day, day.AddMinutes(30)));
        Assert.True(timed.RootElement.GetProperty("timesKnown").GetBoolean());

        var id = Guid.CreateVersion7();
        using JsonDocument untimed = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, $"{Sessions}/completed",
            Recording(id, day, day.AddMinutes(50), timesKnown: false));
        Assert.False(untimed.RootElement.GetProperty("timesKnown").GetBoolean());
        Assert.False(untimed.RootElement.GetProperty("overlapsAnother").GetBoolean());
        Assert.Equal(3_000, untimed.RootElement.GetProperty("durationSeconds").GetInt64());

        // Nor does a timed session overlap one whose time nobody knows.
        using JsonDocument later = await ExpectAsync(
            HttpStatusCode.Created, HttpMethod.Post, $"{Sessions}/completed",
            Recording(Guid.CreateVersion7(), day.AddMinutes(35), day.AddMinutes(45)));
        Assert.False(later.RootElement.GetProperty("overlapsAnother").GetBoolean());

        // Remembering the time later makes it an ordinary session.
        using JsonDocument remembered = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Put, $"{Sessions}/{id:D}",
            Correction(1, day, day.AddMinutes(50), null));
        Assert.True(remembered.RootElement.GetProperty("timesKnown").GetBoolean());
        Assert.True(remembered.RootElement.GetProperty("overlapsAnother").GetBoolean());
    }

    private async Task OtherAccountsAreNotFoundAsync()
    {
        const string notFound = "legivum.reading.not_found";
        await ExpectProblemAsync(
            HttpStatusCode.NotFound, notFound, HttpMethod.Post, $"{Sessions}/completed",
            Recording(Guid.CreateVersion7(), Evening, Evening.AddMinutes(5), reading: foreignReadingId));
        await ExpectProblemAsync(
            HttpStatusCode.NotFound, notFound, HttpMethod.Put, $"{Sessions}/{foreignSessionId:D}",
            Correction(1, Evening, Evening.AddMinutes(5), null));
        await ExpectProblemAsync(
            HttpStatusCode.NotFound, notFound, HttpMethod.Post,
            $"{Sessions}/{foreignSessionId:D}/trash", new { expectedRevision = 1 });
        await ExpectProblemAsync(
            HttpStatusCode.NotFound, notFound, HttpMethod.Post,
            $"{Sessions}/{foreignSessionId:D}/restore", new { expectedRevision = 1 });
        // Reusing another account's ID reveals nothing of that session.
        await ExpectProblemAsync(
            HttpStatusCode.Conflict, "legivum.reading.session_conflict",
            HttpMethod.Post, $"{Sessions}/completed",
            Recording(foreignSessionId, Evening, Evening.AddMinutes(5)));

        // An own session cannot be moved to a reading of somebody else.
        Guid own = (await ListedAsync())[0];
        await ExpectProblemAsync(
            HttpStatusCode.NotFound, notFound, HttpMethod.Put, $"{Sessions}/{own:D}",
            Correction(3, Evening, Evening.AddMinutes(5), null, foreignReadingId));
    }

    private async Task PagesKeepEverySessionReachableAsync()
    {
        IReadOnlyList<Guid> all = await ListedAsync();
        var paged = new List<Guid>();
        string? cursor = null;
        do
        {
            string query = cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}";
            using JsonDocument page = await ExpectAsync(
                HttpStatusCode.OK, HttpMethod.Get, $"{Sessions}?readingId={readingId:D}&limit=2{query}");
            paged.AddRange(Ids(page));
            cursor = page.RootElement.GetProperty("nextCursor").GetString();
            Assert.True(paged.Count <= all.Count);
        }
        while (cursor is not null);

        Assert.Equal(all, paged);
        await ExpectProblemAsync(
            HttpStatusCode.BadRequest, "legivum.reading.invalid_request",
            HttpMethod.Get, $"{Sessions}?cursor=nonsense");
    }

    private object Recording(
        Guid sessionId,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        string? note = null,
        short offset = 180,
        Guid? reading = null,
        bool timesKnown = true) =>
        new
        {
            sessionId,
            readingId = reading ?? readingId,
            startedAt,
            endedAt,
            timeZoneId = "Europe/Istanbul",
            utcOffsetMinutes = offset,
            note,
            timesKnown,
        };

    private object Correction(
        long expectedRevision,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        string? note,
        Guid? reading = null) =>
        new
        {
            expectedRevision,
            readingId = reading ?? readingId,
            startedAt,
            endedAt,
            timeZoneId = "Europe/Istanbul",
            utcOffsetMinutes = 180,
            note,
        };

    private async Task<IReadOnlyList<Guid>> ListedAsync(bool trashed = false)
    {
        using JsonDocument list = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Get, $"{Sessions}?readingId={readingId:D}&limit=50&trashed={trashed}");
        Assert.Equal(JsonValueKind.Null, list.RootElement.GetProperty("nextCursor").ValueKind);
        return [.. Ids(list)];
    }

    private static IEnumerable<Guid> Ids(JsonDocument list) =>
        list.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid());

    private async Task ExpectProblemAsync(
        HttpStatusCode status,
        string code,
        HttpMethod method,
        string path,
        object? content = null)
    {
        using JsonDocument body = await ExpectAsync(status, method, path, content);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }

    private async Task<JsonDocument> ExpectAsync(
        HttpStatusCode status,
        HttpMethod method,
        string path,
        object? content = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (content is not null)
        {
            request.Content = JsonContent.Create(content);
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
        Assert.Equal(status, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonDocument>(timeout.Token))!;

    // A reading with one finished session outside the times used above; the
    // session belongs to the reading only for accounts other than the reader's.
    private async Task<(Guid ReadingId, Guid SessionId)> InsertReadingAsync(Guid accountId)
    {
        var id = Guid.CreateVersion7();
        var sessionId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(timeout.Token);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO reading.readings
                (id, account_id, work_id, title_snapshot, created_at, updated_at)
            VALUES (@id, @account_id, @work_id, 'The Republic', NOW(), NOW());

            INSERT INTO reading.sessions
                (id, account_id, reading_id, started_at, ended_at, time_zone_id,
                 utc_offset_minutes, source, revision, created_at, updated_at)
            SELECT @session_id, @account_id, @id, NOW() - INTERVAL '1 hour', NOW(),
                   'UTC', 0, 'Web', 1, NOW(), NOW()
            WHERE @is_foreign;
            """,
            connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("work_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("session_id", sessionId);
        command.Parameters.AddWithValue("is_foreign", readingId != Guid.Empty);
        await command.ExecuteNonQueryAsync(timeout.Token);
        return (id, sessionId);
    }
}
