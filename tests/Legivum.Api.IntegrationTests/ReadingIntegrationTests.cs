using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class ReadingIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private static readonly string[] PlatoAuthor = ["Plato"];

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Reading_IsPersonalRepeatableProgressAwareAndConcurrent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(
            client,
            timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        (Guid copyId, Guid catalogEntryId) = await AddBookAsync(
            client,
            libraryId,
            cookie,
            csrf,
            timeout.Token);

        // A phone made these IDs while it had no connection.
        var start = new
        {
            targetKind = "LibraryCatalogEntry",
            targetId = catalogEntryId,
            copyId,
            startedOn = "2026-08-01",
            readingId = Guid.CreateVersion7(),
            attemptId = Guid.CreateVersion7(),
        };
        using HttpResponseMessage started = await SendMutationAsync(
            client, HttpMethod.Post, "/api/v1/readings", start, cookie, csrf, timeout.Token);
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        using JsonDocument startedBody = await ReadJsonAsync(started, timeout.Token);
        Guid readingId = startedBody.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(start.readingId, readingId);
        Assert.Equal(
            start.attemptId,
            startedBody.RootElement.GetProperty("attempts")[0].GetProperty("id").GetGuid());
        using HttpResponseMessage repeated = await SendMutationAsync(
            client, HttpMethod.Post, "/api/v1/readings", start, cookie, csrf, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        using JsonDocument repeatedBody = await ReadJsonAsync(repeated, timeout.Token);
        Assert.Single(repeatedBody.RootElement.GetProperty("attempts").EnumerateArray());

        Guid workId = startedBody.RootElement.GetProperty("workId").GetGuid();
        JsonElement firstAttempt = startedBody.RootElement.GetProperty("attempts")[0];
        Guid firstAttemptId = firstAttempt.GetProperty("id").GetGuid();
        Assert.Equal(copyId, firstAttempt.GetProperty("copyId").GetGuid());
        Assert.Equal(1, firstAttempt.GetProperty("revision").GetInt64());

        using HttpResponseMessage activeState = await GetAsync(
            client,
            $"/api/v1/reading-states?workIds={workId:D}",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, activeState.StatusCode);
        using JsonDocument activeStateBody = await ReadJsonAsync(activeState, timeout.Token);
        JsonElement active = activeStateBody.RootElement.GetProperty("items")[0];
        Assert.Equal(readingId, active.GetProperty("readingId").GetGuid());
        Assert.Equal("Reading", active.GetProperty("currentStatus").GetString());
        Assert.False(active.GetProperty("hasCompleted").GetBoolean());

        using HttpResponseMessage duplicateOpen = await SendMutationAsync(
            client,
            HttpMethod.Post,
            "/api/v1/readings",
            new { targetKind = "LibraryCatalogEntry", targetId = catalogEntryId },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            duplicateOpen,
            HttpStatusCode.Conflict,
            "legivum.reading.state_conflict",
            timeout.Token);

        using HttpResponseMessage progress = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/progress",
            new { expectedRevision = 1, unit = "Page", value = 42 },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, progress.StatusCode);
        using JsonDocument progressBody = await ReadJsonAsync(progress, timeout.Token);
        Assert.Equal(2, progressBody.RootElement.GetProperty("revision").GetInt64());
        Assert.Equal(42, progressBody.RootElement
            .GetProperty("latestProgress").GetProperty("value").GetDecimal());

        using HttpResponseMessage currentList = await GetAsync(
            client,
            "/api/v1/readings?limit=20",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, currentList.StatusCode);
        using JsonDocument currentListBody = await ReadJsonAsync(currentList, timeout.Token);
        Assert.Equal(42, currentListBody.RootElement.GetProperty("items")[0]
            .GetProperty("currentAttempt").GetProperty("latestProgress")
            .GetProperty("value").GetDecimal());
        JsonElement listedBook = currentListBody.RootElement.GetProperty("items")[0]
            .GetProperty("book");
        Assert.Equal(libraryId, listedBook.GetProperty("libraryId").GetGuid());
        Assert.Equal(copyId, listedBook.GetProperty("copyId").GetGuid());
        Assert.Equal(catalogEntryId, listedBook.GetProperty("catalogEntryId").GetGuid());
        Assert.Equal(JsonValueKind.Null, listedBook.GetProperty("coverDesign").ValueKind);

        // A generated cover the library chose follows the reading.
        using (HttpResponseMessage design = await SendMutationAsync(
            client,
            HttpMethod.Put,
            $"/api/v1/libraries/{libraryId:D}/catalog-entries/{catalogEntryId:D}/cover/design?expectedRevision=0",
            new { design = "rules:5" },
            cookie,
            csrf,
            timeout.Token,
            includeIdempotencyKey: true))
        {
            Assert.Equal(HttpStatusCode.OK, design.StatusCode);
        }
        using (HttpResponseMessage designedList = await GetAsync(
            client,
            "/api/v1/readings?limit=20",
            cookie,
            timeout.Token))
        {
            using JsonDocument body = await ReadJsonAsync(designedList, timeout.Token);
            Assert.Equal(
                "rules:5",
                body.RootElement.GetProperty("items")[0].GetProperty("book")
                    .GetProperty("coverDesign").GetString());
        }

        using HttpResponseMessage stale = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/progress",
            new { expectedRevision = 1, unit = "Page", value = 43 },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            stale,
            HttpStatusCode.Conflict,
            "legivum.reading.revision_conflict",
            timeout.Token);

        using HttpResponseMessage completed = await SendMutationAsync(
            client,
            HttpMethod.Put,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/status",
            new
            {
                expectedRevision = 2,
                status = "Completed",
                finishedOn = "2026-08-17",
            },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);

        using HttpResponseMessage corrected = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/history",
            new
            {
                expectedRevision = 3,
                status = "Abandoned",
                startedOn = "2026-08-02",
                finishedOn = "2026-08-16",
            },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        using JsonDocument correctedBody = await ReadJsonAsync(corrected, timeout.Token);
        Assert.Equal("Abandoned", correctedBody.RootElement.GetProperty("status").GetString());
        Assert.Equal(4, correctedBody.RootElement.GetProperty("revision").GetInt64());

        var unchangedCorrection = new
        {
            expectedRevision = 4,
            status = "Abandoned",
            startedOn = "2026-08-02",
            finishedOn = "2026-08-16",
        };
        using HttpResponseMessage unchangedCorrected = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/history",
            unchangedCorrection,
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, unchangedCorrected.StatusCode);
        using JsonDocument unchangedCorrectedBody = await ReadJsonAsync(
            unchangedCorrected,
            timeout.Token);
        Assert.Equal(5, unchangedCorrectedBody.RootElement.GetProperty("revision").GetInt64());
        using HttpResponseMessage correctionReplay = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/history",
            unchangedCorrection,
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            correctionReplay,
            HttpStatusCode.Conflict,
            "legivum.reading.revision_conflict",
            timeout.Token);

        using HttpResponseMessage reopened = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/reopen",
            new { expectedRevision = 5 },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        using JsonDocument reopenedBody = await ReadJsonAsync(reopened, timeout.Token);
        Assert.Equal("Paused", reopenedBody.RootElement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, reopenedBody.RootElement.GetProperty("finishedOn").ValueKind);

        using HttpResponseMessage trashed = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/trash",
            new { expectedRevision = 6 },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, trashed.StatusCode);
        using JsonDocument trashedBody = await ReadJsonAsync(trashed, timeout.Token);
        Assert.Equal(JsonValueKind.String, trashedBody.RootElement.GetProperty("trashedAt").ValueKind);
        Assert.Equal(42, trashedBody.RootElement.GetProperty("latestProgress").GetProperty("value").GetDecimal());

        using HttpResponseMessage hiddenState = await GetAsync(
            client,
            $"/api/v1/reading-states?workIds={workId:D}",
            cookie,
            timeout.Token);
        using JsonDocument hiddenStateBody = await ReadJsonAsync(hiddenState, timeout.Token);
        JsonElement hidden = hiddenStateBody.RootElement.GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, hidden.GetProperty("currentStatus").ValueKind);
        Assert.False(hidden.GetProperty("hasCompleted").GetBoolean());

        using HttpResponseMessage restored = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/restore",
            new { expectedRevision = 7 },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        using JsonDocument restoredBody = await ReadJsonAsync(restored, timeout.Token);
        Assert.Equal(JsonValueKind.Null, restoredBody.RootElement.GetProperty("trashedAt").ValueKind);

        using HttpResponseMessage reCompleted = await SendMutationAsync(
            client,
            HttpMethod.Put,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/status",
            new { expectedRevision = 8, status = "Completed", finishedOn = "2026-08-17" },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, reCompleted.StatusCode);

        using HttpResponseMessage completedState = await GetAsync(
            client,
            $"/api/v1/reading-states?workIds={workId:D}",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, completedState.StatusCode);
        using JsonDocument completedStateBody = await ReadJsonAsync(completedState, timeout.Token);
        JsonElement state = completedStateBody.RootElement.GetProperty("items")[0];
        Assert.Equal(readingId, state.GetProperty("readingId").GetGuid());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("currentStatus").ValueKind);
        Assert.True(state.GetProperty("hasCompleted").GetBoolean());

        Guid sharedEditionId = await PromoteAsync(
            client,
            libraryId,
            catalogEntryId,
            cookie,
            csrf,
            timeout.Token);
        using HttpResponseMessage reread = await SendMutationAsync(
            client,
            HttpMethod.Post,
            "/api/v1/readings",
            new
            {
                targetKind = "SharedEdition",
                targetId = sharedEditionId,
                status = "Completed",
                startedOn = "2026-08-17",
                finishedOn = "2026-08-17",
            },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.Created, reread.StatusCode);
        using JsonDocument rereadBody = await ReadJsonAsync(reread, timeout.Token);
        Assert.Equal(2, rereadBody.RootElement.GetProperty("attempts").GetArrayLength());

        using HttpResponseMessage activeReread = await SendMutationAsync(
            client,
            HttpMethod.Post,
            "/api/v1/readings",
            new { targetKind = "SharedEdition", targetId = sharedEditionId },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.Created, activeReread.StatusCode);
        using JsonDocument activeRereadBody = await ReadJsonAsync(activeReread, timeout.Token);
        // A reread through the promoted shared edition still opens the copy.
        Assert.Equal(
            copyId,
            activeRereadBody.RootElement.GetProperty("book").GetProperty("copyId").GetGuid());
        JsonElement activeRereadAttempt = activeRereadBody.RootElement.GetProperty("attempts")
            .EnumerateArray()
            .Single(attempt => attempt.GetProperty("status").GetString() == "Reading");
        Guid activeRereadAttemptId = activeRereadAttempt.GetProperty("id").GetGuid();
        using HttpResponseMessage conflictingReopen = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/reopen",
            new { expectedRevision = 9 },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            conflictingReopen,
            HttpStatusCode.Conflict,
            "legivum.reading.state_conflict",
            timeout.Token);

        using HttpResponseMessage trashActiveReread = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{activeRereadAttemptId:D}/trash",
            new { expectedRevision = 1 },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, trashActiveReread.StatusCode);
        using HttpResponseMessage reopenOldAttempt = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{firstAttemptId:D}/reopen",
            new { expectedRevision = 9 },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, reopenOldAttempt.StatusCode);
        await InsertTerminalAttemptsAsync(
            factory.ConnectionString,
            readingId,
            100,
            timeout.Token);

        using HttpResponseMessage boundedDetail = await GetAsync(
            client,
            $"/api/v1/readings/{readingId:D}",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, boundedDetail.StatusCode);
        using JsonDocument boundedDetailBody = await ReadJsonAsync(boundedDetail, timeout.Token);
        JsonElement boundedAttempts = boundedDetailBody.RootElement.GetProperty("attempts");
        Assert.Equal(100, boundedAttempts.GetArrayLength());
        Assert.True(boundedDetailBody.RootElement.GetProperty("isHistoryTruncated").GetBoolean());
        JsonElement projectedCurrent = boundedAttempts.EnumerateArray().Single(attempt =>
            attempt.GetProperty("trashedAt").ValueKind == JsonValueKind.Null &&
            attempt.GetProperty("status").GetString() is "Reading" or "Paused");
        Assert.Equal(firstAttemptId, projectedCurrent.GetProperty("id").GetGuid());

        using HttpResponseMessage list = await GetAsync(
            client,
            "/api/v1/readings?limit=20",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using JsonDocument listBody = await ReadJsonAsync(list, timeout.Token);
        Assert.Equal(1, listBody.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(readingId, listBody.RootElement.GetProperty("items")[0]
            .GetProperty("id").GetGuid());

        var sessionRequest = new
        {
            readingId,
            timeZoneId = "Europe/Istanbul",
            utcOffsetMinutes = 180,
            note = "Opening notes",
        };
        HttpResponseMessage[] concurrentSessionStarts = await Task.WhenAll(
            SendMutationAsync(
                client,
                HttpMethod.Post,
                "/api/v1/reading-sessions",
                sessionRequest,
                cookie,
                csrf,
                timeout.Token),
            SendMutationAsync(
                client,
                HttpMethod.Post,
                "/api/v1/reading-sessions",
                sessionRequest,
                cookie,
                csrf,
                timeout.Token));
        using HttpResponseMessage sessionStarted = concurrentSessionStarts.Single(
            response => response.StatusCode == HttpStatusCode.Created);
        using HttpResponseMessage duplicateSessionStart = concurrentSessionStarts.Single(
            response => response.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Created, sessionStarted.StatusCode);
        using JsonDocument sessionStartedBody = await ReadJsonAsync(sessionStarted, timeout.Token);
        Guid sessionId = sessionStartedBody.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(readingId, sessionStartedBody.RootElement.GetProperty("readingId").GetGuid());
        Assert.Equal(JsonValueKind.Null, sessionStartedBody.RootElement.GetProperty("endedAt").ValueKind);

        using JsonDocument duplicateSessionBody = await ReadJsonAsync(
            duplicateSessionStart,
            timeout.Token);
        Assert.Equal(sessionId, duplicateSessionBody.RootElement.GetProperty("id").GetGuid());

        using HttpResponseMessage activeSessions = await GetAsync(
            client,
            $"/api/v1/reading-sessions?readingId={readingId:D}&limit=20",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, activeSessions.StatusCode);
        using JsonDocument activeSessionsBody = await ReadJsonAsync(activeSessions, timeout.Token);
        Assert.Equal(sessionId, activeSessionsBody.RootElement.GetProperty("active")
            .GetProperty("id").GetGuid());
        Assert.Empty(activeSessionsBody.RootElement.GetProperty("items").EnumerateArray());

        using HttpResponseMessage sessionStopped = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-sessions/{sessionId:D}/stop",
            new { expectedRevision = 1, note = "Finished the opening section" },
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, sessionStopped.StatusCode);
        using JsonDocument sessionStoppedBody = await ReadJsonAsync(sessionStopped, timeout.Token);
        Assert.Equal(JsonValueKind.String, sessionStoppedBody.RootElement.GetProperty("endedAt").ValueKind);
        Assert.True(sessionStoppedBody.RootElement.GetProperty("durationSeconds").GetInt64() >= 0);
        Assert.Equal("Finished the opening section", sessionStoppedBody.RootElement
            .GetProperty("note").GetString());

        using HttpResponseMessage stoppedSessions = await GetAsync(
            client,
            $"/api/v1/reading-sessions?readingId={readingId:D}&limit=20",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, stoppedSessions.StatusCode);
        using JsonDocument stoppedSessionsBody = await ReadJsonAsync(stoppedSessions, timeout.Token);
        Assert.Equal(JsonValueKind.Null, stoppedSessionsBody.RootElement.GetProperty("active").ValueKind);
        Assert.Equal(sessionId, stoppedSessionsBody.RootElement.GetProperty("items")[0]
            .GetProperty("id").GetGuid());

        (Guid foreignReadingId, Guid foreignAttemptId, Guid foreignSessionId) = await InsertForeignReadingAsync(
            factory.ConnectionString,
            timeout.Token);
        using HttpResponseMessage foreignGet = await GetAsync(
            client,
            $"/api/v1/readings/{foreignReadingId:D}",
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            foreignGet,
            HttpStatusCode.NotFound,
            "legivum.reading.not_found",
            timeout.Token);
        using HttpResponseMessage foreignMutation = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{foreignAttemptId:D}/progress",
            new { expectedRevision = 1, unit = "Percent", value = 20 },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            foreignMutation,
            HttpStatusCode.NotFound,
            "legivum.reading.not_found",
            timeout.Token);
        using HttpResponseMessage foreignTrash = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{foreignAttemptId:D}/trash",
            new { expectedRevision = 1 },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            foreignTrash,
            HttpStatusCode.NotFound,
            "legivum.reading.not_found",
            timeout.Token);
        using HttpResponseMessage foreignSessionStop = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/reading-sessions/{foreignSessionId:D}/stop",
            new { expectedRevision = 1 },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            foreignSessionStop,
            HttpStatusCode.NotFound,
            "legivum.reading.not_found",
            timeout.Token);

        await RemoveMembershipAsync(
            factory.ConnectionString,
            accountId,
            libraryId,
            timeout.Token);
        using HttpResponseMessage inaccessibleLocal = await SendMutationAsync(
            client,
            HttpMethod.Post,
            "/api/v1/readings",
            new { targetKind = "LibraryCatalogEntry", targetId = catalogEntryId },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            inaccessibleLocal,
            HttpStatusCode.NotFound,
            "legivum.reading.not_found",
            timeout.Token);

        // The reading stays personal, but no longer points into the library.
        using HttpResponseMessage listWithoutAccess = await GetAsync(
            client,
            "/api/v1/readings?limit=20",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, listWithoutAccess.StatusCode);
        using JsonDocument listWithoutAccessBody = await ReadJsonAsync(
            listWithoutAccess,
            timeout.Token);
        JsonElement ownReading = listWithoutAccessBody.RootElement.GetProperty("items")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == readingId);
        Assert.Equal(JsonValueKind.Null, ownReading.GetProperty("book").ValueKind);
        using HttpResponseMessage detailWithoutAccess = await GetAsync(
            client,
            $"/api/v1/readings/{readingId:D}",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, detailWithoutAccess.StatusCode);
        using JsonDocument detailWithoutAccessBody = await ReadJsonAsync(
            detailWithoutAccess,
            timeout.Token);
        Assert.Equal(
            JsonValueKind.Null,
            detailWithoutAccessBody.RootElement.GetProperty("book").ValueKind);
    }

    private async Task<(Guid AccountId, string Cookie, string Csrf)> CompleteSetupAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username = "Reader",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (
            body.RootElement.GetProperty("accountId").GetGuid(),
            cookie,
            body.RootElement.GetProperty("csrfToken").GetString()!);
    }

    private static async Task<Guid> CreateLibraryAsync(
        HttpClient client,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await SendMutationAsync(
            client,
            HttpMethod.Post,
            "/api/v1/libraries",
            new { name = "Reading library" },
            cookie,
            csrf,
            cancellationToken,
            includeIdempotencyKey: true);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<(Guid CopyId, Guid CatalogEntryId)> AddBookAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books",
            new
            {
                title = "The Republic",
                authors = PlatoAuthor,
                format = "Print",
                copyMedium = "Physical",
                pageCount = 416,
            },
            cookie,
            csrf,
            cancellationToken,
            includeIdempotencyKey: true);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (
            body.RootElement.GetProperty("id").GetGuid(),
            body.RootElement.GetProperty("catalogEntryId").GetGuid());
    }

    private static async Task<Guid> PromoteAsync(
        HttpClient client,
        Guid libraryId,
        Guid catalogEntryId,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/catalog-entries/{catalogEntryId:D}/promote",
            new { },
            cookie,
            csrf,
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("sharedEditionId").GetGuid();
    }

    private static async Task<(Guid ReadingId, Guid AttemptId, Guid SessionId)> InsertForeignReadingAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        Guid readingId = Guid.CreateVersion7();
        Guid attemptId = Guid.CreateVersion7();
        Guid sessionId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO reading.readings
                (id, account_id, work_id, title_snapshot, created_at, updated_at)
            VALUES (@id, @account_id, @work_id, 'Foreign', NOW(), NOW());

            INSERT INTO reading.attempts
                (id, reading_id, status, started_on, revision, created_at, updated_at)
            VALUES (@attempt_id, @id, 'Reading', CURRENT_DATE, 1, NOW(), NOW());

            INSERT INTO reading.sessions
                (id, account_id, reading_id, started_at, time_zone_id,
                 utc_offset_minutes, source, revision, created_at, updated_at)
            VALUES (@session_id, @account_id, @id, NOW(), 'UTC', 0, 'Web', 1, NOW(), NOW());
            """,
            connection);
        command.Parameters.AddWithValue("id", readingId);
        command.Parameters.AddWithValue("account_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("work_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("attempt_id", attemptId);
        command.Parameters.AddWithValue("session_id", sessionId);
        Assert.Equal(3, await command.ExecuteNonQueryAsync(cancellationToken));
        return (readingId, attemptId, sessionId);
    }

    private static async Task InsertTerminalAttemptsAsync(
        string connectionString,
        Guid readingId,
        int count,
        CancellationToken cancellationToken)
    {
        Guid[] attemptIds = [.. Enumerable.Range(0, count).Select(_ => Guid.CreateVersion7())];
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO reading.attempts
                (id, reading_id, status, started_on, finished_on, revision,
                 created_at, updated_at)
            SELECT generated.id, @reading_id, 'Completed', CURRENT_DATE,
                   CURRENT_DATE, 1,
                   NOW() + generated.ordinality * INTERVAL '1 microsecond',
                   NOW() + generated.ordinality * INTERVAL '1 microsecond'
            FROM unnest(@attempt_ids) WITH ORDINALITY AS generated(id, ordinality);
            """,
            connection);
        command.Parameters.AddWithValue("reading_id", readingId);
        command.Parameters.AddWithValue("attempt_ids", attemptIds);
        Assert.Equal(count, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task RemoveMembershipAsync(
        string connectionString,
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "DELETE FROM libraries.library_memberships WHERE account_id = @account_id AND library_id = @library_id;",
            connection);
        command.Parameters.AddWithValue("account_id", accountId);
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
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> SendMutationAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object content,
        string cookie,
        string csrf,
        CancellationToken cancellationToken,
        bool includeIdempotencyKey = false)
    {
        var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(content),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        if (includeIdempotencyKey)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
        }
        return client.SendAsync(request, cancellationToken);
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
