using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class SyncReadingProgressIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReadingProgressOperation_IsAtomicReplayableAndAccountScoped()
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
        Guid attemptId = await InsertReadingAsync(
            factory.ConnectionString,
            accountId,
            timeout.Token);
        Guid operationId = Guid.CreateVersion7();
        var body = new
        {
            readingAttemptId = attemptId,
            expectedRevision = 1,
            unit = "Page",
            value = 42,
            observedAt = "2026-08-29T07:30:00Z",
        };

        using HttpResponseMessage applied = await PutAsync(
            client,
            operationId,
            body,
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        using JsonDocument appliedBody = await ReadJsonAsync(applied, timeout.Token);
        Assert.Equal("Applied", appliedBody.RootElement.GetProperty("outcome").GetString());
        Assert.Equal(2, appliedBody.RootElement.GetProperty("resultingRevision").GetInt64());

        using HttpResponseMessage replay = await PutAsync(
            client,
            operationId,
            body,
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using JsonDocument replayBody = await ReadJsonAsync(replay, timeout.Token);
        Assert.Equal(appliedBody.RootElement.GetRawText(), replayBody.RootElement.GetRawText());
        Assert.Equal(
            (Revision: 2L, Progress: 1, Receipts: 1),
            await ReadStateAsync(factory.ConnectionString, attemptId, accountId, timeout.Token));

        using HttpResponseMessage reused = await PutAsync(
            client,
            operationId,
            new
            {
                readingAttemptId = attemptId,
                expectedRevision = 1,
                unit = "Page",
                value = 43,
                observedAt = "2026-08-29T07:30:00Z",
            },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            reused,
            HttpStatusCode.Conflict,
            "legivum.sync.operation_id_reused",
            timeout.Token);

        Guid staleOperationId = Guid.CreateVersion7();
        using HttpResponseMessage stale = await PutAsync(
            client,
            staleOperationId,
            body,
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            stale,
            HttpStatusCode.Conflict,
            "legivum.sync.revision_conflict",
            timeout.Token);
        using HttpResponseMessage staleReplay = await PutAsync(
            client,
            staleOperationId,
            body,
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            staleReplay,
            HttpStatusCode.Conflict,
            "legivum.sync.revision_conflict",
            timeout.Token);
        Assert.Equal(
            (Revision: 2L, Progress: 1, Receipts: 2),
            await ReadStateAsync(factory.ConnectionString, attemptId, accountId, timeout.Token));

        using HttpResponseMessage missingCsrf = await PutAsync(
            client,
            Guid.CreateVersion7(),
            body,
            cookie,
            csrf: null,
            timeout.Token);
        await AssertProblemAsync(
            missingCsrf,
            HttpStatusCode.BadRequest,
            "legivum.sync.csrf_invalid",
            timeout.Token);

        Guid foreignAttemptId = await InsertReadingAsync(
            factory.ConnectionString,
            Guid.CreateVersion7(),
            timeout.Token);
        using HttpResponseMessage foreign = await PutAsync(
            client,
            Guid.CreateVersion7(),
            new
            {
                readingAttemptId = foreignAttemptId,
                expectedRevision = 1,
                unit = "Percent",
                value = 25,
            },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            foreign,
            HttpStatusCode.NotFound,
            "legivum.sync.not_found",
            timeout.Token);

        using HttpResponseMessage nonVersion7 = await PutAsync(
            client,
            Guid.NewGuid(),
            body,
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            nonVersion7,
            HttpStatusCode.BadRequest,
            "legivum.sync.invalid_operation_id",
            timeout.Token);

        using HttpResponseMessage invalid = await PutAsync(
            client,
            Guid.CreateVersion7(),
            new
            {
                readingAttemptId = attemptId,
                expectedRevision = 2,
                unit = (string?)null,
                value = 50,
            },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            invalid,
            HttpStatusCode.BadRequest,
            "legivum.sync.invalid_request",
            timeout.Token);
        Assert.Equal(
            (Revision: 2L, Progress: 1, Receipts: 2),
            await ReadStateAsync(factory.ConnectionString, attemptId, accountId, timeout.Token));

        using HttpResponseMessage unauthenticated = await PutAsync(
            client,
            Guid.CreateVersion7(),
            body,
            cookie: Assert.Single(
                cookie.Split("; ", StringSplitOptions.RemoveEmptyEntries),
                value => value.StartsWith(
                    "legivum_antiforgery=",
                    StringComparison.Ordinal)),
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            unauthenticated,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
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
                username = "Sync Reader",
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

    private static async Task<Guid> InsertReadingAsync(
        string connectionString,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        Guid readingId = Guid.CreateVersion7();
        Guid attemptId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO reading.readings
                (id, account_id, work_id, title_snapshot, created_at, updated_at)
            VALUES (@reading_id, @account_id, @work_id, 'Sync book', NOW(), NOW());

            INSERT INTO reading.attempts
                (id, reading_id, status, started_on, revision, progress_sequence,
                 created_at, updated_at)
            VALUES (@attempt_id, @reading_id, 'Reading', CURRENT_DATE, 1, 0,
                    NOW(), NOW());
            """,
            connection);
        command.Parameters.AddWithValue("reading_id", readingId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("work_id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("attempt_id", attemptId);
        Assert.Equal(2, await command.ExecuteNonQueryAsync(cancellationToken));
        return attemptId;
    }

    private static async Task<(long Revision, int Progress, int Receipts)> ReadStateAsync(
        string connectionString,
        Guid attemptId,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT attempt.revision,
                   (SELECT count(*) FROM reading.progress_observations AS progress
                    WHERE progress.attempt_id = @attempt_id),
                   (SELECT count(*) FROM sync.operation_receipts AS receipt
                    WHERE receipt.account_id = @account_id)
            FROM reading.attempts AS attempt
            WHERE attempt.id = @attempt_id;
            """,
            connection);
        command.Parameters.AddWithValue("attempt_id", attemptId);
        command.Parameters.AddWithValue("account_id", accountId);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (reader.GetInt64(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    private static Task<HttpResponseMessage> PutAsync(
        HttpClient client,
        Guid operationId,
        object body,
        string? cookie,
        string? csrf,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Put,
            $"/api/v1/sync/operations/{operationId:D}/reading-progress")
        {
            Content = JsonContent.Create(body),
        };
        if (cookie is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }
        if (csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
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
