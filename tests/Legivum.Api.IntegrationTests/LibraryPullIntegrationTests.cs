using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryPullIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task PullLibraries_IsAuthenticatedBoundedAndRequiresCatchUpBeforeLease()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid accountId, string cookie) = await CompleteSetupAsync(
            client,
            timeout.Token);
        Guid visibleLibraryId = Guid.CreateVersion7();
        Guid foreignLibraryId = Guid.CreateVersion7();
        await SeedLibrariesAsync(
            factory.ConnectionString,
            accountId,
            visibleLibraryId,
            foreignLibraryId,
            timeout.Token);

        using HttpResponseMessage anonymous = await GetAsync(
            client,
            "/api/v1/sync/libraries",
            string.Empty,
            timeout.Token);
        await AssertProblemAsync(
            anonymous,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);

        foreach (int invalidLimit in new[] { 0, 501 })
        {
            using HttpResponseMessage invalid = await GetAsync(
                client,
                $"/api/v1/sync/libraries?limit={invalidLimit}",
                cookie,
                timeout.Token);
            await AssertProblemAsync(
                invalid,
                HttpStatusCode.BadRequest,
                "legivum.sync.limit_invalid",
                timeout.Token);
        }

        IDataProtectionProvider dataProtection =
            factory.Services.GetRequiredService<IDataProtectionProvider>();
        string staleCursor = CreateChangesCursor(
            dataProtection,
            accountId,
            DateTimeOffset.UtcNow.AddDays(-30).AddMinutes(-1));
        using HttpResponseMessage stale = await GetAsync(
            client,
            "/api/v1/sync/libraries?cursor=" + Uri.EscapeDataString(staleCursor),
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            stale,
            HttpStatusCode.Gone,
            "legivum.sync.cursor_stale",
            timeout.Token);

        string foreignStaleCursor = CreateChangesCursor(
            dataProtection,
            Guid.CreateVersion7(),
            DateTimeOffset.UtcNow.AddDays(-30).AddMinutes(-1));
        using HttpResponseMessage foreignStale = await GetAsync(
            client,
            "/api/v1/sync/libraries?cursor=" + Uri.EscapeDataString(foreignStaleCursor),
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            foreignStale,
            HttpStatusCode.BadRequest,
            "legivum.sync.cursor_invalid",
            timeout.Token);

        using HttpResponseMessage baseline = await GetAsync(
            client,
            "/api/v1/sync/libraries?limit=1",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
        Assert.True(baseline.Headers.CacheControl?.NoStore);
        using JsonDocument baselineBody = await ReadJsonAsync(baseline, timeout.Token);
        Assert.Equal("Baseline", baselineBody.RootElement.GetProperty("phase").GetString());
        JsonElement library = Assert.Single(
            baselineBody.RootElement.GetProperty("libraries").EnumerateArray());
        Assert.Equal(visibleLibraryId, library.GetProperty("libraryId").GetGuid());
        Assert.Equal("Private sync library", library.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, baselineBody.RootElement
            .GetProperty("offlineAccessExpiresAtUtc").ValueKind);
        string catchUpCursor = baselineBody.RootElement.GetProperty("nextCursor").GetString()!;

        char replacement = catchUpCursor[^1] == 'A' ? 'B' : 'A';
        using HttpResponseMessage tampered = await GetAsync(
            client,
            "/api/v1/sync/libraries?cursor=" +
                Uri.EscapeDataString(catchUpCursor[..^1] + replacement),
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            tampered,
            HttpStatusCode.BadRequest,
            "legivum.sync.cursor_invalid",
            timeout.Token);

        using HttpResponseMessage catchUp = await GetAsync(
            client,
            "/api/v1/sync/libraries?cursor=" + Uri.EscapeDataString(catchUpCursor),
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, catchUp.StatusCode);
        using JsonDocument catchUpBody = await ReadJsonAsync(catchUp, timeout.Token);
        Assert.Equal("Changes", catchUpBody.RootElement.GetProperty("phase").GetString());
        Assert.Empty(catchUpBody.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal(JsonValueKind.String, catchUpBody.RootElement
            .GetProperty("offlineAccessExpiresAtUtc").ValueKind);
        string steadyCursor = catchUpBody.RootElement.GetProperty("nextCursor").GetString()!;

        await RevokeLibraryAsync(
            factory.ConnectionString,
            accountId,
            visibleLibraryId,
            timeout.Token);
        using HttpResponseMessage removed = await GetAsync(
            client,
            "/api/v1/sync/libraries?cursor=" + Uri.EscapeDataString(steadyCursor),
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        string removedJson = await removed.Content.ReadAsStringAsync(timeout.Token);
        Assert.DoesNotContain("Private sync library", removedJson, StringComparison.Ordinal);
        using JsonDocument removedBody = JsonDocument.Parse(removedJson);
        JsonElement tombstone = Assert.Single(
            removedBody.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal(visibleLibraryId, tombstone.GetProperty("libraryId").GetGuid());
        Assert.Equal("Removed", tombstone.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, tombstone.GetProperty("library").ValueKind);
    }

    private async Task<(Guid AccountId, string Cookie)> CompleteSetupAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username = "LibraryPullOwner",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (body.RootElement.GetProperty("accountId").GetGuid(), cookie);
    }

    private static async Task SeedLibrariesAsync(
        string connectionString,
        Guid accountId,
        Guid visibleLibraryId,
        Guid foreignLibraryId,
        CancellationToken cancellationToken)
    {
        Guid foreignAccountId = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO identity.accounts
                (id, username, normalized_username, status, is_instance_admin,
                 security_stamp, created_at, updated_at)
            VALUES (@foreign_account_id, 'PullForeign', 'PULLFOREIGN', 'Active', FALSE,
                    @stamp, NOW(), NOW());

            INSERT INTO libraries.libraries
                (id, name, created_by_account_id, creation_request_id, created_at, updated_at)
            VALUES
                (@visible_library_id, 'Private sync library', @account_id, @visible_request, NOW(), NOW()),
                (@foreign_library_id, 'Foreign library canary', @foreign_account_id, @foreign_request, NOW(), NOW());

            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at, sync_version)
            VALUES
                (@visible_library_id, @account_id, 'Owner', NOW(), 0),
                (@foreign_library_id, @foreign_account_id, 'Owner', NOW(), 0);
            """,
            connection);
        command.Parameters.AddWithValue("foreign_account_id", foreignAccountId);
        command.Parameters.AddWithValue("stamp", Guid.NewGuid());
        command.Parameters.AddWithValue("visible_library_id", visibleLibraryId);
        command.Parameters.AddWithValue("foreign_library_id", foreignLibraryId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("visible_request", Guid.CreateVersion7());
        command.Parameters.AddWithValue("foreign_request", Guid.CreateVersion7());
        Assert.Equal(5, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task RevokeLibraryAsync(
        string connectionString,
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            DELETE FROM libraries.library_memberships
            WHERE account_id = @account_id AND library_id = @library_id;

            UPDATE libraries.account_library_sync_states
            SET current_version = 1
            WHERE account_id = @account_id;

            INSERT INTO libraries.library_change_journal
                (account_id, library_id, state, version, occurred_at, removed_expires_at)
            VALUES (@account_id, @library_id, 'Removed', 1, NOW(), NOW() + INTERVAL '35 days')
            ON CONFLICT (account_id, library_id) DO UPDATE
            SET state = 'Removed', version = 1, occurred_at = NOW(),
                removed_expires_at = NOW() + INTERVAL '35 days';
            """,
            connection);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("library_id", libraryId);
        Assert.Equal(3, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string path,
        string cookie,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }
        return client.SendAsync(request, cancellationToken);
    }

    private static string CreateChangesCursor(
        IDataProtectionProvider provider,
        Guid accountId,
        DateTimeOffset lineageStartedAtUtc)
    {
        byte[] payload = new byte[42];
        payload[0] = 1;
        payload[1] = 2;
        accountId.TryWriteBytes(payload.AsSpan(2, 16), bigEndian: true, out _);
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(18, 8), 0);
        BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(26, 8), 0);
        BinaryPrimitives.WriteInt64BigEndian(
            payload.AsSpan(34, 8),
            lineageStartedAtUtc.UtcTicks);
        IDataProtector protector = provider.CreateProtector(
            "Legivum.Sync.LibraryPullCursor",
            "v1",
            accountId.ToString("N"));
        return WebEncoders.Base64UrlEncode(protector.Protect(payload));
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
        Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));
}
