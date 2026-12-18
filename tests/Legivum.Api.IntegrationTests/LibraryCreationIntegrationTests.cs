using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryCreationIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateLibrary_IsAtomicIdempotentAndServerOwned()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (string cookie, string csrf) = await CompleteSetupAsync(
            client,
            factory,
            timeout.Token);
        Guid idempotencyKey = Guid.NewGuid();
        Guid injectedOwner = Guid.NewGuid();

        using HttpResponseMessage missingCsrf = await SendCreateAsync(
            client,
            cookie,
            csrf: null,
            idempotencyKey.ToString("D"),
            new { name = "Rejected" },
            timeout.Token);
        await AssertProblemAsync(
            missingCsrf,
            HttpStatusCode.BadRequest,
            "legivum.libraries.csrf_invalid",
            timeout.Token);

        using HttpResponseMessage missingKey = await SendCreateAsync(
            client,
            cookie,
            csrf,
            idempotencyKey: null,
            new { name = "Rejected" },
            timeout.Token);
        await AssertProblemAsync(
            missingKey,
            HttpStatusCode.BadRequest,
            "legivum.libraries.invalid_request",
            timeout.Token);

        using HttpResponseMessage malformedKey = await SendCreateAsync(
            client,
            cookie,
            csrf,
            "not-a-uuid",
            new { name = "Rejected" },
            timeout.Token);
        await AssertProblemAsync(
            malformedKey,
            HttpStatusCode.BadRequest,
            "legivum.libraries.invalid_request",
            timeout.Token);

        using HttpResponseMessage invalidPayload = await SendCreateAsync(
            client,
            cookie,
            csrf,
            Guid.NewGuid().ToString("D"),
            new { name = "\n" },
            timeout.Token);
        await AssertProblemAsync(
            invalidPayload,
            HttpStatusCode.BadRequest,
            "legivum.libraries.invalid_request",
            timeout.Token);

        string anonymousCookie = string.Join(
            "; ",
            cookie.Split("; ", StringSplitOptions.RemoveEmptyEntries)
                .Where(pair => !pair.StartsWith(
                    "legivum_session=",
                    StringComparison.Ordinal)));
        using HttpResponseMessage anonymous = await SendCreateAsync(
            client,
            anonymousCookie,
            csrf,
            Guid.NewGuid().ToString("D"),
            new { name = "Rejected" },
            timeout.Token);
        await AssertProblemAsync(
            anonymous,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
        Assert.Equal(
            0,
            await ReadTotalLibraryCountAsync(
                factory.ConnectionString,
                timeout.Token));

        using HttpResponseMessage created = await CreateAsync(
            client,
            cookie,
            csrf,
            idempotencyKey,
            new
            {
                name = "  Philosophy  ",
                description = "Ancient\nphilosophy",
                isVisibleOnProfile = true,
                ownerAccountId = injectedOwner,
            },
            timeout.Token);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        using JsonDocument createdBody = await ReadJsonAsync(created, timeout.Token);
        Guid libraryId = createdBody.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(7, libraryId.Version);
        Assert.Equal("Philosophy", createdBody.RootElement.GetProperty("name").GetString());
        Assert.True(createdBody.RootElement.GetProperty("isVisibleOnProfile").GetBoolean());
        Assert.Equal("Owner", createdBody.RootElement.GetProperty("role").GetString());
        Assert.NotEqual(injectedOwner, await ReadCreatorIdAsync(
            factory.ConnectionString,
            libraryId,
            timeout.Token));
        Assert.Equal(
            (1, 1, 1),
            await ReadCommittedCountsAsync(
                factory.ConnectionString,
                libraryId,
                timeout.Token));

        Guid raceKey = Guid.NewGuid();
        Task<HttpResponseMessage>[] raceAttempts =
        [
            CreateAsync(
                client,
                cookie,
                csrf,
                raceKey,
                new { name = "Concurrent" },
                timeout.Token),
            CreateAsync(
                client,
                cookie,
                csrf,
                raceKey,
                new { name = "Concurrent" },
                timeout.Token),
        ];
        HttpResponseMessage[] raceResponses = await Task.WhenAll(raceAttempts);
        try
        {
            Assert.Single(
                raceResponses,
                response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(
                raceResponses,
                response => response.StatusCode == HttpStatusCode.OK);
            Guid[] raceIds = await Task.WhenAll(
                raceResponses.Select(async response =>
                {
                    using JsonDocument body = await ReadJsonAsync(
                        response,
                        timeout.Token);
                    return body.RootElement.GetProperty("id").GetGuid();
                }));
            Guid raceLibraryId = Assert.Single(raceIds.Distinct());
            Assert.Equal(
                (1, 1, 1),
                await ReadCommittedCountsAsync(
                    factory.ConnectionString,
                    raceLibraryId,
                    timeout.Token));
        }
        finally
        {
            foreach (HttpResponseMessage response in raceResponses)
            {
                response.Dispose();
            }
        }

        (string secondCookie, string secondCsrf) = await CreateSecondActorAsync(
            client,
            factory.ConnectionString,
            timeout.Token);
        using HttpResponseMessage secondActor = await CreateAsync(
            client,
            secondCookie,
            secondCsrf,
            idempotencyKey,
            new
            {
                name = "Philosophy",
                description = "Ancient\nphilosophy",
                isVisibleOnProfile = true,
            },
            timeout.Token);
        Assert.Equal(HttpStatusCode.Created, secondActor.StatusCode);
        using JsonDocument secondActorBody = await ReadJsonAsync(
            secondActor,
            timeout.Token);
        Guid secondLibraryId = secondActorBody.RootElement.GetProperty("id").GetGuid();
        Assert.NotEqual(libraryId, secondLibraryId);
        Assert.Equal(
            (1, 1, 1),
            await ReadCommittedCountsAsync(
                factory.ConnectionString,
                secondLibraryId,
                timeout.Token));

        using HttpResponseMessage replay = await CreateAsync(
            client,
            cookie,
            csrf,
            idempotencyKey,
            new
            {
                name = "Philosophy",
                description = "Ancient\nphilosophy",
                isVisibleOnProfile = true,
            },
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using JsonDocument replayBody = await ReadJsonAsync(replay, timeout.Token);
        Assert.Equal(libraryId, replayBody.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(
            (1, 1, 1),
            await ReadCommittedCountsAsync(
                factory.ConnectionString,
                libraryId,
                timeout.Token));

        using HttpResponseMessage conflict = await CreateAsync(
            client,
            cookie,
            csrf,
            idempotencyKey,
            new { name = "Philosophy", description = "Different" },
            timeout.Token);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using JsonDocument conflictBody = await ReadJsonAsync(conflict, timeout.Token);
        Assert.Equal(
            "legivum.libraries.idempotency_conflict",
            conflictBody.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            (1, 1, 1),
            await ReadCommittedCountsAsync(
                factory.ConnectionString,
                libraryId,
                timeout.Token));

        using var logoutRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/v1/auth/logout");
        logoutRequest.Headers.TryAddWithoutValidation("Cookie", cookie);
        logoutRequest.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        using HttpResponseMessage logout = await client.SendAsync(
            logoutRequest,
            timeout.Token);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        int countBeforeRevokedAttempt = await ReadTotalLibraryCountAsync(
            factory.ConnectionString,
            timeout.Token);
        using HttpResponseMessage revoked = await CreateAsync(
            client,
            cookie,
            csrf,
            Guid.NewGuid(),
            new { name = "Rejected" },
            timeout.Token);
        await AssertProblemAsync(
            revoked,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
        Assert.Equal(
            countBeforeRevokedAttempt,
            await ReadTotalLibraryCountAsync(
                factory.ConnectionString,
                timeout.Token));
        Assert.Equal(
            (3, 3, 3),
            await ReadGlobalLibraryCountsAsync(
                factory.ConnectionString,
                timeout.Token));
    }

    private static async Task<(string Cookie, string Csrf)> CompleteSetupAsync(
        HttpClient client,
        IdentityAccessWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username = "LibraryOwner",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        string csrf = Assert.IsType<string>(
            body.RootElement.GetProperty("csrfToken").GetString());
        return (cookie, csrf);
    }

    private static Task<HttpResponseMessage> CreateAsync(
        HttpClient client,
        string cookie,
        string csrf,
        Guid idempotencyKey,
        object body,
        CancellationToken cancellationToken)
        => SendCreateAsync(
            client,
            cookie,
            csrf,
            idempotencyKey.ToString("D"),
            body,
            cancellationToken);

    private static Task<HttpResponseMessage> SendCreateAsync(
        HttpClient client,
        string cookie,
        string? csrf,
        string? idempotencyKey,
        object body,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/libraries")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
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

    private static async Task<(string Cookie, string Csrf)> CreateSecondActorAsync(
        HttpClient client,
        string connectionString,
        CancellationToken cancellationToken)
    {
        Guid accountId = Guid.CreateVersion7();
        byte[] secret = RandomNumberGenerator.GetBytes(32);
        string sessionToken = $"v1.{WebEncoders.Base64UrlEncode(secret)}";
        byte[] tokenHash = SHA256.HashData(secret);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        const string sql = """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES
                (@account_id, 'SecondOwner', 'SECONDOWNER', 'Active', FALSE,
                 @security_stamp, @now, @now);
            INSERT INTO identity.web_sessions
                (id, account_id, security_stamp, token_hash, token_version, device_label,
                 created_at, last_seen_at, idle_expires_at, absolute_expires_at)
            VALUES
                (@session_id, @account_id, @security_stamp, @token_hash, 1, 'Web',
                 @now, @now, @idle_expires_at, @absolute_expires_at);
            """;
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("account_id", accountId);
            command.Parameters.AddWithValue("security_stamp", Guid.NewGuid());
            command.Parameters.AddWithValue("session_id", Guid.CreateVersion7());
            command.Parameters.AddWithValue("token_hash", tokenHash);
            command.Parameters.AddWithValue("now", now);
            command.Parameters.AddWithValue("idle_expires_at", now.AddDays(30));
            command.Parameters.AddWithValue("absolute_expires_at", now.AddDays(90));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        CryptographicOperations.ZeroMemory(secret);
        CryptographicOperations.ZeroMemory(tokenHash);

        string sessionCookie = $"legivum_session={sessionToken}";
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.TryAddWithoutValidation("Cookie", sessionCookie);
        using HttpResponseMessage response = await client.SendAsync(
            request,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string antiforgeryCookie = Assert.Single(
            response.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith(
                "legivum_antiforgery=",
                StringComparison.Ordinal))
            .Split(';', 2)[0];
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        string csrf = Assert.IsType<string>(
            body.RootElement.GetProperty("csrfToken").GetString());
        return ($"{sessionCookie}; {antiforgeryCookie}", csrf);
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));

    private static async Task<Guid> ReadCreatorIdAsync(
        string connectionString,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT created_by_account_id FROM libraries.libraries WHERE id = @id;",
            connection);
        command.Parameters.AddWithValue("id", libraryId);
        return Assert.IsType<Guid>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<(int Libraries, int Memberships, int Audits)> ReadCommittedCountsAsync(
        string connectionString,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                (SELECT count(*) FROM libraries.libraries WHERE id = @id),
                (SELECT count(*) FROM libraries.library_memberships
                 WHERE library_id = @id AND role = 'Owner'),
                (SELECT count(*) FROM identity.security_audit_events
                 WHERE library_id = @id
                   AND event = 'LibraryMembershipChanged'
                   AND resource_id = @id
                   AND authorization_summary = 'Owner');
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", libraryId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    private static async Task<int> ReadTotalLibraryCountAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM libraries.libraries;",
            connection);
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static async Task<(int Libraries, int Memberships, int Audits)> ReadGlobalLibraryCountsAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                (SELECT count(*) FROM libraries.libraries),
                (SELECT count(*) FROM libraries.library_memberships),
                (SELECT count(*) FROM identity.security_audit_events
                 WHERE event = 'LibraryMembershipChanged');
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }
}
