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

public sealed class LibraryInvitationAcceptanceIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task AcceptExisting_IsAtomicSingleUseAndPreservesPendingOnConflict()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid ownerId, string ownerCookie, string ownerCsrf) = await CompleteSetupAsync(
            client,
            factory,
            timeout.Token);
        Guid libraryId = await CreateLibraryAsync(
            client,
            ownerCookie,
            ownerCsrf,
            timeout.Token);
        (Guid recipientId, string recipientCookie, string recipientCsrf) =
            await CreateActorAsync(
                client,
                factory.ConnectionString,
                "InvitationRecipient",
                timeout.Token);
        (Guid invitationId, string credential) = await CreateInvitationAsync(
            client,
            libraryId,
            ownerCookie,
            ownerCsrf,
            "Editor",
            timeout.Token);

        using HttpResponseMessage malformed = await AcceptAsync(
            client,
            recipientCookie,
            recipientCsrf,
            "v1.invalid",
            timeout.Token);
        await AssertProblemAsync(
            malformed,
            HttpStatusCode.BadRequest,
            "legivum.libraries.invitation_invalid",
            timeout.Token);

        using HttpResponseMessage missingCsrf = await AcceptAsync(
            client,
            recipientCookie,
            csrf: null,
            credential,
            timeout.Token);
        await AssertProblemAsync(
            missingCsrf,
            HttpStatusCode.BadRequest,
            "legivum.libraries.csrf_invalid",
            timeout.Token);

        Task<HttpResponseMessage>[] attempts =
        [
            AcceptAsync(
                client,
                recipientCookie,
                recipientCsrf,
                credential,
                timeout.Token),
            AcceptAsync(
                client,
                recipientCookie,
                recipientCsrf,
                credential,
                timeout.Token),
        ];
        HttpResponseMessage[] responses = await Task.WhenAll(attempts);
        try
        {
            HttpResponseMessage accepted = Assert.Single(
                responses,
                response => response.StatusCode == HttpStatusCode.OK);
            HttpResponseMessage rejected = Assert.Single(
                responses,
                response => response.StatusCode == HttpStatusCode.BadRequest);
            using JsonDocument acceptedBody = await ReadJsonAsync(accepted, timeout.Token);
            Assert.Equal(libraryId, acceptedBody.RootElement.GetProperty("libraryId").GetGuid());
            Assert.Equal("Editor", acceptedBody.RootElement.GetProperty("role").GetString());
            string rejectedJson = await rejected.Content.ReadAsStringAsync(timeout.Token);
            Assert.DoesNotContain(credential, rejectedJson, StringComparison.Ordinal);
            using JsonDocument rejectedBody = JsonDocument.Parse(rejectedJson);
            Assert.Equal(
                "legivum.libraries.invitation_invalid",
                rejectedBody.RootElement.GetProperty("code").GetString());
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }

        Assert.Equal(
            (1, 1, 2),
            await ReadAcceptanceCountsAsync(
                factory.ConnectionString,
                libraryId,
                recipientId,
                invitationId,
                timeout.Token));

        (Guid memberConflictId, string memberConflictCredential) =
            await CreateInvitationAsync(
                client,
                libraryId,
                ownerCookie,
                ownerCsrf,
                "Viewer",
                timeout.Token);
        using HttpResponseMessage alreadyMember = await AcceptAsync(
            client,
            recipientCookie,
            recipientCsrf,
            memberConflictCredential,
            timeout.Token);
        await AssertProblemAsync(
            alreadyMember,
            HttpStatusCode.Conflict,
            "legivum.libraries.already_member",
            timeout.Token);
        Assert.False(await IsInvitationConsumedAsync(
            factory.ConnectionString,
            memberConflictId,
            timeout.Token));

        (Guid staleIssuerId, string staleIssuerCredential) =
            await CreateInvitationAsync(
                client,
                libraryId,
                ownerCookie,
                ownerCsrf,
                "Admin",
                timeout.Token);
        await SetMembershipRoleAsync(
            factory.ConnectionString,
            libraryId,
            ownerId,
            "Editor",
            timeout.Token);
        using HttpResponseMessage staleIssuer = await AcceptAsync(
            client,
            recipientCookie,
            recipientCsrf,
            staleIssuerCredential,
            timeout.Token);
        await AssertProblemAsync(
            staleIssuer,
            HttpStatusCode.BadRequest,
            "legivum.libraries.invitation_invalid",
            timeout.Token);
        Assert.False(await IsInvitationConsumedAsync(
            factory.ConnectionString,
            staleIssuerId,
            timeout.Token));

        await SetMembershipRoleAsync(
            factory.ConnectionString,
            libraryId,
            ownerId,
            "Admin",
            timeout.Token);
        (Guid racedInvitationId, string racedCredential) =
            await CreateInvitationAsync(
                client,
                libraryId,
                ownerCookie,
                ownerCsrf,
                "Viewer",
                timeout.Token);
        (Guid AccountId, string Cookie, string Csrf) racedRecipient =
            await CreateActorAsync(
                client,
                factory.ConnectionString,
                "RacedInvitationRecipient",
                timeout.Token);

        await using (var demotionConnection = new NpgsqlConnection(factory.ConnectionString))
        {
            await demotionConnection.OpenAsync(timeout.Token);
            await using NpgsqlTransaction demotion =
                await demotionConnection.BeginTransactionAsync(timeout.Token);
            await using (var command = new NpgsqlCommand(
                """
                UPDATE libraries.library_memberships
                SET role = 'Editor'
                WHERE library_id = @library_id AND account_id = @account_id;
                """,
                demotionConnection,
                demotion))
            {
                command.Parameters.AddWithValue("library_id", libraryId);
                command.Parameters.AddWithValue("account_id", ownerId);
                Assert.Equal(1, await command.ExecuteNonQueryAsync(timeout.Token));
            }

            Task<HttpResponseMessage> racedAcceptance = AcceptAsync(
                client,
                racedRecipient.Cookie,
                racedRecipient.Csrf,
                racedCredential,
                timeout.Token);
            await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
            Assert.False(racedAcceptance.IsCompleted);
            await demotion.CommitAsync(timeout.Token);

            using HttpResponseMessage deniedAfterDemotion = await racedAcceptance;
            await AssertProblemAsync(
                deniedAfterDemotion,
                HttpStatusCode.BadRequest,
                "legivum.libraries.invitation_invalid",
                timeout.Token);
        }
        Assert.False(await IsInvitationConsumedAsync(
            factory.ConnectionString,
            racedInvitationId,
            timeout.Token));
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
                username = "AcceptanceOwner",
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
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/libraries")
        {
            Content = JsonContent.Create(new { name = "Acceptance library" }),
        };
        AddMutationHeaders(request, cookie, csrf);
        request.Headers.TryAddWithoutValidation(
            "Idempotency-Key",
            Guid.NewGuid().ToString("D"));
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<(Guid InvitationId, string Credential)> CreateInvitationAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        string role,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/invitations")
        {
            Content = JsonContent.Create(new { role }),
        };
        AddMutationHeaders(request, cookie, csrf);
        request.Headers.TryAddWithoutValidation(
            "Idempotency-Key",
            Guid.NewGuid().ToString("D"));
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (
            body.RootElement.GetProperty("id").GetGuid(),
            Assert.IsType<string>(body.RootElement.GetProperty("credential").GetString()));
    }

    private static Task<HttpResponseMessage> AcceptAsync(
        HttpClient client,
        string cookie,
        string? csrf,
        string credential,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/invitations/accept")
        {
            Content = JsonContent.Create(new { credential }),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        return client.SendAsync(request, cancellationToken);
    }

    private static async Task<(Guid AccountId, string Cookie, string Csrf)> CreateActorAsync(
        HttpClient client,
        string connectionString,
        string username,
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
                (@account_id, @username, upper(@username), 'Active', FALSE,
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
            command.Parameters.AddWithValue("username", username);
            command.Parameters.AddWithValue("security_stamp", Guid.NewGuid());
            command.Parameters.AddWithValue("session_id", Guid.CreateVersion7());
            command.Parameters.AddWithValue("token_hash", tokenHash);
            command.Parameters.AddWithValue("now", now);
            command.Parameters.AddWithValue("idle_expires_at", now.AddDays(30));
            command.Parameters.AddWithValue("absolute_expires_at", now.AddDays(90));
            Assert.Equal(2, await command.ExecuteNonQueryAsync(cancellationToken));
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

    private static async Task<(int Memberships, int Consumed, int Audits)> ReadAcceptanceCountsAsync(
        string connectionString,
        Guid libraryId,
        Guid accountId,
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                (SELECT count(*) FROM libraries.library_memberships
                 WHERE library_id = @library_id AND account_id = @account_id),
                (SELECT count(*) FROM libraries.library_invitations
                 WHERE id = @invitation_id AND consumed_at IS NOT NULL),
                (SELECT count(*) FROM identity.security_audit_events
                 WHERE resource_id IN (@library_id, @invitation_id)
                   AND reason IN ('InvitationAccepted', 'InvitedRoleAssigned'));
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("invitation_id", invitationId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    private static async Task<bool> IsInvitationConsumedAsync(
        string connectionString,
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT consumed_at IS NOT NULL FROM libraries.library_invitations WHERE id = @id;",
            connection);
        command.Parameters.AddWithValue("id", invitationId);
        return Convert.ToBoolean(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static async Task SetMembershipRoleAsync(
        string connectionString,
        Guid libraryId,
        Guid accountId,
        string role,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            UPDATE libraries.library_memberships
            SET role = @role
            WHERE library_id = @library_id AND account_id = @account_id;
            """,
            connection);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("account_id", accountId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static void AddMutationHeaders(
        HttpRequestMessage request,
        string cookie,
        string csrf)
    {
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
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
