using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryCatalogReuseIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private static readonly string[] CatalogAuthors = ["Catalog Author"];

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PromoteAndReuse_AreAuthorizedHiddenAndIdempotent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid adminId, string cookie, string csrf) = await CompleteSetupAsync(
            client,
            factory,
            timeout.Token);
        Guid sourceLibraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            "Source",
            timeout.Token);
        Guid targetLibraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            "Target",
            timeout.Token);
        Guid catalogEntryId = await AddManualBookAsync(
            client,
            sourceLibraryId,
            cookie,
            csrf,
            timeout.Token);

        using HttpResponseMessage anonymousPromotion = await SendPromotionAsync(
            client,
            sourceLibraryId,
            catalogEntryId,
            RemoveSessionCookie(cookie),
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            anonymousPromotion,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);

        using HttpResponseMessage missingCsrfPromotion = await SendPromotionAsync(
            client,
            sourceLibraryId,
            catalogEntryId,
            cookie,
            csrf: null,
            timeout.Token);
        await AssertProblemAsync(
            missingCsrfPromotion,
            HttpStatusCode.BadRequest,
            "legivum.libraries.csrf_invalid",
            timeout.Token);

        await SetRoleAsync(
            factory.ConnectionString,
            sourceLibraryId,
            adminId,
            "Viewer",
            timeout.Token);
        using HttpResponseMessage viewerPromotion = await SendPromotionAsync(
            client,
            sourceLibraryId,
            catalogEntryId,
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            viewerPromotion,
            HttpStatusCode.Forbidden,
            "legivum.catalog.promotion_forbidden",
            timeout.Token);
        await SetRoleAsync(
            factory.ConnectionString,
            sourceLibraryId,
            adminId,
            "Owner",
            timeout.Token);

        (Guid nonAdminId, string nonAdminCookie, string nonAdminCsrf) =
            await CreateSecondActorAsync(client, factory.ConnectionString, timeout.Token);
        await AddMembershipAsync(
            factory.ConnectionString,
            sourceLibraryId,
            nonAdminId,
            "Editor",
            timeout.Token);
        using HttpResponseMessage nonAdminPromotion = await SendPromotionAsync(
            client,
            sourceLibraryId,
            catalogEntryId,
            nonAdminCookie,
            nonAdminCsrf,
            timeout.Token);
        await AssertProblemAsync(
            nonAdminPromotion,
            HttpStatusCode.Forbidden,
            "legivum.catalog.promotion_forbidden",
            timeout.Token);
        using HttpResponseMessage hiddenPromotion = await SendPromotionAsync(
            client,
            Guid.CreateVersion7(),
            catalogEntryId,
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            hiddenPromotion,
            HttpStatusCode.NotFound,
            "legivum.catalog.entry_not_found",
            timeout.Token);

        using HttpResponseMessage promoted = await SendPromotionAsync(
            client,
            sourceLibraryId,
            catalogEntryId,
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.Created, promoted.StatusCode);
        Assert.True(promoted.Headers.CacheControl?.NoStore);
        using JsonDocument promotedBody = await ReadJsonAsync(promoted, timeout.Token);
        Guid sharedEditionId = promotedBody.RootElement
            .GetProperty("sharedEditionId")
            .GetGuid();
        Assert.NotEqual(Guid.Empty, sharedEditionId);
        Assert.Equal(
            catalogEntryId,
            promotedBody.RootElement.GetProperty("catalogEntryId").GetGuid());

        using HttpResponseMessage promotionReplay = await SendPromotionAsync(
            client,
            sourceLibraryId,
            catalogEntryId,
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, promotionReplay.StatusCode);
        using JsonDocument promotionReplayBody = await ReadJsonAsync(
            promotionReplay,
            timeout.Token);
        Assert.Equal(
            sharedEditionId,
            promotionReplayBody.RootElement.GetProperty("sharedEditionId").GetGuid());

        // Text read off its cover finds the shared edition without any other source.
        using HttpResponseMessage found = await GetAsync(
            client,
            "/api/v1/intake/books?text=REUSABLE%20EDITION",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        using JsonDocument foundBody = await ReadJsonAsync(found, timeout.Token);
        Assert.Equal("Found", foundBody.RootElement.GetProperty("status").GetString());
        Assert.Equal(
            sharedEditionId,
            foundBody.RootElement.GetProperty("candidates")[0].GetProperty("sharedEditionId").GetGuid());

        Guid reuseRequestId = Guid.NewGuid();
        using HttpResponseMessage anonymousReuse = await SendReuseAsync(
            client,
            targetLibraryId,
            RemoveSessionCookie(cookie),
            csrf,
            Guid.NewGuid(),
            sharedEditionId,
            "Physical",
            timeout.Token);
        await AssertProblemAsync(
            anonymousReuse,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);
        using HttpResponseMessage missingCsrfReuse = await SendReuseAsync(
            client,
            targetLibraryId,
            cookie,
            csrf: null,
            reuseRequestId,
            sharedEditionId,
            "Physical",
            timeout.Token);
        await AssertProblemAsync(
            missingCsrfReuse,
            HttpStatusCode.BadRequest,
            "legivum.libraries.csrf_invalid",
            timeout.Token);

        await SetRoleAsync(
            factory.ConnectionString,
            targetLibraryId,
            adminId,
            "Viewer",
            timeout.Token);
        using HttpResponseMessage viewerReuse = await SendReuseAsync(
            client,
            targetLibraryId,
            cookie,
            csrf,
            reuseRequestId,
            sharedEditionId,
            "Physical",
            timeout.Token);
        await AssertProblemAsync(
            viewerReuse,
            HttpStatusCode.Forbidden,
            "legivum.libraries.book_add_forbidden",
            timeout.Token);
        await SetRoleAsync(
            factory.ConnectionString,
            targetLibraryId,
            adminId,
            "Owner",
            timeout.Token);

        using HttpResponseMessage localAsShared = await SendReuseAsync(
            client,
            targetLibraryId,
            cookie,
            csrf,
            Guid.NewGuid(),
            catalogEntryId,
            "Physical",
            timeout.Token);
        await AssertProblemAsync(
            localAsShared,
            HttpStatusCode.NotFound,
            "legivum.catalog.shared_edition_not_found",
            timeout.Token);
        using HttpResponseMessage hiddenTarget = await SendReuseAsync(
            client,
            Guid.CreateVersion7(),
            cookie,
            csrf,
            Guid.NewGuid(),
            sharedEditionId,
            "Physical",
            timeout.Token);
        await AssertProblemAsync(
            hiddenTarget,
            HttpStatusCode.NotFound,
            "legivum.libraries.not_found",
            timeout.Token);

        using HttpResponseMessage created = await SendReuseAsync(
            client,
            targetLibraryId,
            cookie,
            csrf,
            reuseRequestId,
            sharedEditionId,
            "Physical",
            timeout.Token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using JsonDocument createdBody = await ReadJsonAsync(created, timeout.Token);
        Guid copyId = createdBody.RootElement.GetProperty("id").GetGuid();
        using HttpResponseMessage replay = await SendReuseAsync(
            client,
            targetLibraryId,
            cookie,
            csrf,
            reuseRequestId,
            sharedEditionId,
            "Physical",
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using JsonDocument replayBody = await ReadJsonAsync(replay, timeout.Token);
        Assert.Equal(copyId, replayBody.RootElement.GetProperty("id").GetGuid());

        using HttpResponseMessage conflict = await SendReuseAsync(
            client,
            targetLibraryId,
            cookie,
            csrf,
            reuseRequestId,
            Guid.CreateVersion7(),
            "Physical",
            timeout.Token);
        await AssertProblemAsync(
            conflict,
            HttpStatusCode.Conflict,
            "legivum.libraries.idempotency_conflict",
            timeout.Token);

        await AddMembershipAsync(
            factory.ConnectionString,
            targetLibraryId,
            nonAdminId,
            "Editor",
            timeout.Token);
        using HttpResponseMessage actorScoped = await SendReuseAsync(
            client,
            targetLibraryId,
            nonAdminCookie,
            nonAdminCsrf,
            reuseRequestId,
            sharedEditionId,
            "Physical",
            timeout.Token);
        Assert.Equal(HttpStatusCode.Created, actorScoped.StatusCode);

        Guid raceTargetLibraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            "Race target",
            timeout.Token);
        Guid raceOne = Guid.NewGuid();
        Guid raceTwo = Guid.NewGuid();
        HttpResponseMessage[] concurrent = await Task.WhenAll(
            SendReuseAsync(
                client,
                raceTargetLibraryId,
                cookie,
                csrf,
                raceOne,
                sharedEditionId,
                "Physical",
                timeout.Token),
            SendReuseAsync(
                client,
                raceTargetLibraryId,
                cookie,
                csrf,
                raceTwo,
                sharedEditionId,
                "Physical",
                timeout.Token));
        try
        {
            Assert.All(
                concurrent,
                response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        }
        finally
        {
            foreach (HttpResponseMessage response in concurrent)
            {
                response.Dispose();
            }
        }
        Assert.Equal(
            (1, 2),
            await ReadBindingCopyCountsAsync(
                factory.ConnectionString,
                raceTargetLibraryId,
                sharedEditionId,
                timeout.Token));
        Assert.Equal(
            (1, 2),
            await ReadBindingCopyCountsAsync(
                factory.ConnectionString,
                targetLibraryId,
                sharedEditionId,
                timeout.Token));

        using HttpResponseMessage list = await GetAsync(
            client,
            $"/api/v1/libraries/{targetLibraryId:D}/books",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using JsonDocument listBody = await ReadJsonAsync(list, timeout.Token);
        JsonElement item = listBody.RootElement.GetProperty("items")[0];
        Assert.Equal("Shared", item.GetProperty("scope").GetString());
        Assert.Equal(sharedEditionId, item.GetProperty("sharedEditionId").GetGuid());

        using HttpResponseMessage sourceList = await GetAsync(
            client,
            $"/api/v1/libraries/{sourceLibraryId:D}/books",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, sourceList.StatusCode);
        using JsonDocument sourceListBody = await ReadJsonAsync(sourceList, timeout.Token);
        JsonElement sourceItem = sourceListBody.RootElement.GetProperty("items")[0];
        Assert.Equal("Library", sourceItem.GetProperty("scope").GetString());
        Assert.Equal(sharedEditionId, sourceItem.GetProperty("sharedEditionId").GetGuid());
    }

    private static async Task<(Guid AccountId, string Cookie, string Csrf)> CompleteSetupAsync(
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
                username = "CatalogAdmin",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (
            body.RootElement.GetProperty("accountId").GetGuid(),
            cookie,
            Assert.IsType<string>(body.RootElement.GetProperty("csrfToken").GetString()));
    }

    private static async Task<Guid> CreateLibraryAsync(
        HttpClient client,
        string cookie,
        string csrf,
        string name,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/libraries")
        {
            Content = JsonContent.Create(new { name }),
        };
        AddMutationHeaders(request, cookie, csrf, Guid.NewGuid());
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> AddManualBookAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books")
        {
            Content = JsonContent.Create(new
            {
                title = "Reusable edition",
                authors = CatalogAuthors,
                isbn = "9780306406157",
                format = "Print",
                copyMedium = "Physical",
            }),
        };
        AddMutationHeaders(request, cookie, csrf, Guid.NewGuid());
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("catalogEntryId").GetGuid();
    }

    private static Task<HttpResponseMessage> SendPromotionAsync(
        HttpClient client,
        Guid libraryId,
        Guid catalogEntryId,
        string cookie,
        string? csrf,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/catalog-entries/{catalogEntryId:D}/promote");
        AddMutationHeaders(request, cookie, csrf, requestId: null);
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> SendReuseAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string? csrf,
        Guid requestId,
        Guid sharedEditionId,
        string copyMedium,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books/from-shared")
        {
            Content = JsonContent.Create(new { sharedEditionId, copyMedium }),
        };
        AddMutationHeaders(request, cookie, csrf, requestId);
        return client.SendAsync(request, cancellationToken);
    }

    private static void AddMutationHeaders(
        HttpRequestMessage request,
        string cookie,
        string? csrf,
        Guid? requestId)
    {
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        if (requestId is Guid value)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", value.ToString("D"));
        }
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

    private static async Task<(Guid AccountId, string Cookie, string Csrf)> CreateSecondActorAsync(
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
                (@account_id, 'CatalogEditor', 'CATALOGEDITOR', 'Active', FALSE,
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
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string antiforgeryCookie = Assert.Single(
            response.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("legivum_antiforgery=", StringComparison.Ordinal))
            .Split(';', 2)[0];
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (
            accountId,
            $"{sessionCookie}; {antiforgeryCookie}",
            Assert.IsType<string>(body.RootElement.GetProperty("csrfToken").GetString()));
    }

    private static async Task AddMembershipAsync(
        string connectionString,
        Guid libraryId,
        Guid accountId,
        string role,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO libraries.library_memberships
                (library_id, account_id, role, joined_at)
            VALUES (@library_id, @account_id, @role, NOW());
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("role", role);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task SetRoleAsync(
        string connectionString,
        Guid libraryId,
        Guid accountId,
        string role,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE libraries.library_memberships
            SET role = @role
            WHERE library_id = @library_id AND account_id = @account_id;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("role", role);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task<(int Bindings, int Copies)> ReadBindingCopyCountsAsync(
        string connectionString,
        Guid libraryId,
        Guid sharedEditionId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                (SELECT count(*) FROM catalog.library_editions
                 WHERE library_id = @library_id AND edition_id = @edition_id),
                (SELECT count(*) FROM libraries.copies
                 WHERE library_id = @library_id);
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("edition_id", sharedEditionId);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    private static string RemoveSessionCookie(string cookie) => string.Join(
        "; ",
        cookie.Split("; ", StringSplitOptions.RemoveEmptyEntries)
            .Where(pair => !pair.StartsWith("legivum_session=", StringComparison.Ordinal)));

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
