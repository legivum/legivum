using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Legivum.Modules.Reading.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class SyncReadingProgressIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private static readonly string[] RevisionConflictCodes =
    [
        "legivum.reading.revision_conflict",
        "legivum.sync.revision_conflict",
    ];
    private static readonly JsonSerializerOptions BaselineJsonOptions =
        new() { WriteIndented = true };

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

        using HttpResponseMessage oversizedUnit = await PutAsync(
            client,
            Guid.CreateVersion7(),
            new
            {
                readingAttemptId = attemptId,
                expectedRevision = 2,
                unit = new string('P', 4_096),
                value = 50,
            },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            oversizedUnit,
            HttpStatusCode.BadRequest,
            "legivum.sync.invalid_request",
            timeout.Token);
        using HttpResponseMessage numericUnit = await PutAsync(
            client,
            Guid.CreateVersion7(),
            new
            {
                readingAttemptId = attemptId,
                expectedRevision = 2,
                unit = "1",
                value = 50,
            },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            numericUnit,
            HttpStatusCode.BadRequest,
            "legivum.sync.invalid_request",
            timeout.Token);
        Assert.Equal(
            (Revision: 2L, Progress: 1, Receipts: 2),
            await ReadStateAsync(factory.ConnectionString, attemptId, accountId, timeout.Token));

        Guid concurrentAttemptId = await InsertReadingAsync(
            factory.ConnectionString,
            accountId,
            timeout.Token);
        using WebApplicationFactory<Program> gatedFactory = CreateGatedFactory(factory, 32);
        using HttpClient gatedClient = gatedFactory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                HandleCookies = false,
            });
        (string gatedCookie, string gatedCsrf) = await LoginAsync(
            gatedClient,
            timeout.Token);
        Guid concurrentOperationId = Guid.CreateVersion7();
        var concurrentBody = new
        {
            readingAttemptId = concurrentAttemptId,
            expectedRevision = 1,
            unit = "Percent",
            value = 10,
        };
        HttpResponseMessage[] concurrentResponses = await Task.WhenAll(
            Enumerable.Range(0, 32).Select(_ => PutAsync(
                gatedClient,
                concurrentOperationId,
                concurrentBody,
                gatedCookie,
                gatedCsrf,
                timeout.Token)));
        foreach (HttpResponseMessage response in concurrentResponses)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using JsonDocument responseBody = await ReadJsonAsync(response, timeout.Token);
                Assert.Equal(2, responseBody.RootElement
                    .GetProperty("resultingRevision").GetInt64());
            }
        }
        Assert.Equal(
            (Revision: 2L, Progress: 1, Receipts: 3),
            await ReadStateAsync(
                factory.ConnectionString,
                concurrentAttemptId,
                accountId,
                timeout.Token));

        Guid mismatchedAttemptId = await InsertReadingAsync(
            factory.ConnectionString,
            accountId,
            timeout.Token);
        using WebApplicationFactory<Program> mismatchedFactory = CreateGatedFactory(factory, 2);
        using HttpClient mismatchedClient = mismatchedFactory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                HandleCookies = false,
            });
        (string mismatchedCookie, string mismatchedCsrf) = await LoginAsync(
            mismatchedClient,
            timeout.Token);
        Guid mismatchedOperationId = Guid.CreateVersion7();
        HttpResponseMessage[] mismatchedResponses = await Task.WhenAll(
            PutAsync(
                mismatchedClient,
                mismatchedOperationId,
                new
                {
                    readingAttemptId = mismatchedAttemptId,
                    expectedRevision = 1,
                    unit = "Percent",
                    value = 20,
                },
                mismatchedCookie,
                mismatchedCsrf,
                timeout.Token),
            PutAsync(
                mismatchedClient,
                mismatchedOperationId,
                new
                {
                    readingAttemptId = mismatchedAttemptId,
                    expectedRevision = 1,
                    unit = "Percent",
                    value = 30,
                },
                mismatchedCookie,
                mismatchedCsrf,
                timeout.Token));
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            mismatchedResponses.Select(response => response.StatusCode)
                .OrderBy(status => status == HttpStatusCode.OK ? 0 : 1));
        HttpResponseMessage mismatchedConflict = Assert.Single(
            mismatchedResponses,
            response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertProblemAsync(
            mismatchedConflict,
            HttpStatusCode.Conflict,
            "legivum.sync.operation_id_reused",
            timeout.Token);
        foreach (HttpResponseMessage response in mismatchedResponses)
        {
            response.Dispose();
        }
        Assert.Equal(
            (Revision: 2L, Progress: 1, Receipts: 4),
            await ReadStateAsync(
                factory.ConnectionString,
                mismatchedAttemptId,
                accountId,
                timeout.Token));

        Guid competingAttemptId = await InsertReadingAsync(
            factory.ConnectionString,
            accountId,
            timeout.Token);
        using WebApplicationFactory<Program> competingFactory = CreateGatedFactory(factory, 2);
        using HttpClient competingClient = competingFactory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                HandleCookies = false,
            });
        (string competingCookie, string competingCsrf) = await LoginAsync(
            competingClient,
            timeout.Token);
        HttpResponseMessage[] competingResponses = await Task.WhenAll(
            PutAsync(
                competingClient,
                Guid.CreateVersion7(),
                new
                {
                    readingAttemptId = competingAttemptId,
                    expectedRevision = 1,
                    unit = "Page",
                    value = 40,
                },
                competingCookie,
                competingCsrf,
                timeout.Token),
            PutAsync(
                competingClient,
                Guid.CreateVersion7(),
                new
                {
                    readingAttemptId = competingAttemptId,
                    expectedRevision = 1,
                    unit = "Page",
                    value = 50,
                },
                competingCookie,
                competingCsrf,
                timeout.Token));
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            competingResponses.Select(response => response.StatusCode)
                .OrderBy(status => status == HttpStatusCode.OK ? 0 : 1));
        HttpResponseMessage revisionConflict = Assert.Single(
            competingResponses,
            response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertProblemAsync(
            revisionConflict,
            HttpStatusCode.Conflict,
            "legivum.sync.revision_conflict",
            timeout.Token);
        foreach (HttpResponseMessage response in competingResponses)
        {
            response.Dispose();
        }
        Assert.Equal(
            (Revision: 2L, Progress: 1, Receipts: 6),
            await ReadStateAsync(
                factory.ConnectionString,
                competingAttemptId,
                accountId,
                timeout.Token));

        Guid onlineCompetingAttemptId = await InsertReadingAsync(
            factory.ConnectionString,
            accountId,
            timeout.Token);
        await using (var blocker = new NpgsqlConnection(factory.ConnectionString))
        {
            await blocker.OpenAsync(timeout.Token);
            await using NpgsqlTransaction blockerTransaction =
                await blocker.BeginTransactionAsync(timeout.Token);
            await AcquireProgressLockAsync(
                blocker,
                blockerTransaction,
                onlineCompetingAttemptId,
                timeout.Token);

            Task<HttpResponseMessage> onlineProgress = PostProgressAsync(
                client,
                onlineCompetingAttemptId,
                new { expectedRevision = 1, unit = "Page", value = 60 },
                cookie,
                csrf,
                timeout.Token);
            Task<HttpResponseMessage> syncedProgress = PutAsync(
                client,
                Guid.CreateVersion7(),
                new
                {
                    readingAttemptId = onlineCompetingAttemptId,
                    expectedRevision = 1,
                    unit = "Page",
                    value = 70,
                },
                cookie,
                csrf,
                timeout.Token);

            try
            {
                await WaitForProgressLockWaitersAsync(
                    factory.ConnectionString,
                    onlineCompetingAttemptId,
                    expectedWaiters: 2,
                    timeout.Token);
            }
            finally
            {
                await blockerTransaction.CommitAsync(timeout.Token);
            }

            HttpResponseMessage[] onlineCompetingResponses = await Task.WhenAll(
                onlineProgress,
                syncedProgress);
            Assert.Equal(
                [HttpStatusCode.OK, HttpStatusCode.Conflict],
                onlineCompetingResponses.Select(response => response.StatusCode)
                    .OrderBy(status => status == HttpStatusCode.OK ? 0 : 1));
            HttpResponseMessage onlineCompetingConflict = Assert.Single(
                onlineCompetingResponses,
                response => response.StatusCode == HttpStatusCode.Conflict);
            using (JsonDocument conflictBody = await ReadJsonAsync(
                onlineCompetingConflict,
                timeout.Token))
            {
                Assert.Contains(
                    conflictBody.RootElement.GetProperty("code").GetString(),
                    RevisionConflictCodes);
            }
            foreach (HttpResponseMessage response in onlineCompetingResponses)
            {
                response.Dispose();
            }
        }
        Assert.Equal(
            (Revision: 2L, Progress: 1, Receipts: 7),
            await ReadStateAsync(
                factory.ConnectionString,
                onlineCompetingAttemptId,
                accountId,
                timeout.Token));

        Guid lostResponseAttemptId = await InsertReadingAsync(
            factory.ConnectionString,
            accountId,
            timeout.Token);
        Guid lostResponseOperationId = Guid.CreateVersion7();
        var lostResponseBody = new
        {
            readingAttemptId = lostResponseAttemptId,
            expectedRevision = 1,
            unit = "Page",
            value = 75,
        };
        using (HttpResponseMessage ignoredCommittedResponse = await PutAsync(
            client,
            lostResponseOperationId,
            lostResponseBody,
            cookie,
            csrf,
            timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, ignoredCommittedResponse.StatusCode);
        }
        using HttpResponseMessage retryAfterLostResponse = await PutAsync(
            client,
            lostResponseOperationId,
            lostResponseBody,
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, retryAfterLostResponse.StatusCode);
        using JsonDocument retryAfterLostResponseBody = await ReadJsonAsync(
            retryAfterLostResponse,
            timeout.Token);
        Assert.Equal(2, retryAfterLostResponseBody.RootElement
            .GetProperty("resultingRevision").GetInt64());
        Assert.Equal(
            (Revision: 2L, Progress: 1, Receipts: 8),
            await ReadStateAsync(
                factory.ConnectionString,
                lostResponseAttemptId,
                accountId,
                timeout.Token));

        Guid sequentialAttemptId = await InsertReadingAsync(
            factory.ConnectionString,
            accountId,
            timeout.Token);
        long sequentialStarted = Stopwatch.GetTimestamp();
        for (var index = 0; index < 1_000; index++)
        {
            using HttpResponseMessage sequential = await PutAsync(
                client,
                Guid.CreateVersion7(),
                new
                {
                    readingAttemptId = sequentialAttemptId,
                    expectedRevision = index + 1,
                    unit = "Page",
                    value = index + 1,
                },
                cookie,
                csrf,
                timeout.Token);
            Assert.Equal(HttpStatusCode.OK, sequential.StatusCode);
        }
        TimeSpan sequentialElapsed = Stopwatch.GetElapsedTime(sequentialStarted);
        Console.WriteLine(
            "M2-SYNC-001 sequential baseline: {0} operations in {1:F0} ms; " +
            "{2} logical processors; {3}",
            1_000,
            sequentialElapsed.TotalMilliseconds,
            Environment.ProcessorCount,
            RuntimeInformation.FrameworkDescription);
        await WriteSequentialBaselineAsync(sequentialElapsed, timeout.Token);
        Assert.Equal(
            (Revision: 1_001L, Progress: 1_000, Receipts: 1_008),
            await ReadStateAsync(
                factory.ConnectionString,
                sequentialAttemptId,
                accountId,
                timeout.Token));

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

    private static async Task<(string Cookie, string Csrf)> LoginAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new
            {
                username = "Sync Reader",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (cookie, body.RootElement.GetProperty("csrfToken").GetString()!);
    }

    private static WebApplicationFactory<Program> CreateGatedFactory(
        IdentityAccessWebApplicationFactory source,
        int participants)
    {
        var stageGate = new StageGate(participants);
        return source.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                ServiceDescriptor registration = Assert.Single(
                    services,
                    descriptor => descriptor.ServiceType == typeof(IReadingProgressMutationPort));
                Assert.NotNull(registration.ImplementationFactory);
                services.Remove(registration);
                services.AddScoped<IReadingProgressMutationPort>(provider =>
                    new GatedReadingProgressMutationPort(
                        (IReadingProgressMutationPort)registration.ImplementationFactory(provider),
                        stageGate));
            }));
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

    private static Task<HttpResponseMessage> PostProgressAsync(
        HttpClient client,
        Guid attemptId,
        object body,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/reading-attempts/{attemptId:D}/progress")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        return client.SendAsync(request, cancellationToken);
    }

    private static async Task AcquireProgressLockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid attemptId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0));",
            connection,
            transaction);
        command.Parameters.AddWithValue("lock_key", $"reading-progress:{attemptId:D}");
        _ = await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task WaitForProgressLockWaitersAsync(
        string connectionString,
        Guid attemptId,
        int expectedWaiters,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)::integer
            FROM pg_locks AS locks
            CROSS JOIN (
                SELECT hashtextextended(@lock_key, 0) AS value
            ) AS key
            WHERE locks.locktype = 'advisory'
              AND locks.objsubid = 1
              AND locks.classid::bigint = ((key.value >> 32) & 4294967295)
              AND locks.objid::bigint = (key.value & 4294967295)
              AND NOT locks.granted;
            """,
            connection);
        command.Parameters.AddWithValue("lock_key", $"reading-progress:{attemptId:D}");

        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 10;
        while (Stopwatch.GetTimestamp() < deadline)
        {
            int waiters = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
            if (waiters >= expectedWaiters)
            {
                return;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken);
        }

        int observedWaiters = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        Assert.Fail(
            $"Expected {expectedWaiters} writers to wait for the shared progress lock, " +
            $"but observed {observedWaiters}.");
    }

    private static async Task WriteSequentialBaselineAsync(
        TimeSpan elapsed,
        CancellationToken cancellationToken)
    {
        const int operationCount = 1_000;
        string repositoryRoot = FindRepositoryRoot();
        string directory = Path.Combine(
            repositoryRoot,
            "artifacts",
            "performance",
            "M2-SYNC-001");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "sequential-baseline.json");
        string temporaryPath = $"{path}.{Environment.ProcessId}.tmp";
        string? sourceVersion = typeof(SyncReadingProgressIntegrationTests)
            .Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        var report = new
        {
            schemaVersion = 1,
            workItem = "M2-SYNC-001",
            measurement = "sequential-reading-progress",
            measuredAtUtc = DateTimeOffset.UtcNow,
            operationCount,
            elapsedMilliseconds = Math.Round(elapsed.TotalMilliseconds, 3),
            operationsPerSecond = Math.Round(operationCount / elapsed.TotalSeconds, 3),
            sourceVersion,
            environment = new
            {
                framework = RuntimeInformation.FrameworkDescription,
                operatingSystem = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                logicalProcessorCount = Environment.ProcessorCount,
            },
        };
        string json = JsonSerializer.Serialize(report, BaselineJsonOptions);
        await File.WriteAllTextAsync(temporaryPath, json, cancellationToken);
        File.Move(temporaryPath, path, overwrite: true);
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Legivum.slnx")))
            {
                return current.FullName;
            }
            current = current.Parent;
        }

        throw new InvalidOperationException("The Legivum repository root could not be located.");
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

    private sealed class StageGate(int participants)
    {
        private readonly TaskCompletionSource _released =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining = participants;

        internal async Task WaitAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                _released.TrySetResult();
            }
            await _released.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class GatedReadingProgressMutationPort(
        IReadingProgressMutationPort inner,
        StageGate gate) : IReadingProgressMutationPort
    {
        public Task<bool> IsOwnedAsync(
            Guid accountId,
            Guid attemptId,
            CancellationToken cancellationToken) =>
            inner.IsOwnedAsync(accountId, attemptId, cancellationToken);

        public async Task<ReadingProgressMutationResult> StageAsync(
            Guid accountId,
            Guid attemptId,
            AppendReadingProgressRequest request,
            CancellationToken cancellationToken)
        {
            await gate.WaitAsync(cancellationToken);
            return await inner.StageAsync(accountId, attemptId, request, cancellationToken);
        }
    }
}
