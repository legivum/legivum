using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryInvitationNewAccountIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task AcceptNew_IsSameOriginAtomicAndCreatesNonAdministratorMember()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (string ownerCookie, string ownerCsrf) = await CompleteSetupAsync(
            client,
            factory,
            timeout.Token);
        Guid libraryId = await CreateLibraryAsync(
            client,
            ownerCookie,
            ownerCsrf,
            timeout.Token);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            var provisioner = scope.ServiceProvider
                .GetRequiredService<IInvitedAccountProvisioner>();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                provisioner.ProvisionAsync(
                    new InvitedAccountProvisioningRequest(
                        "NoAmbientTransaction",
                        "reader password is sufficiently long",
                        libraryId,
                        Guid.CreateVersion7(),
                        "Viewer"),
                    timeout.Token));
        }
        (Guid invitationId, string credential) = await CreateInvitationAsync(
            client,
            libraryId,
            ownerCookie,
            ownerCsrf,
            timeout.Token);

        using HttpResponseMessage inspected = await InspectAsync(
            client,
            credential,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, inspected.StatusCode);
        Assert.False(inspected.Headers.Contains("Set-Cookie"));
        using (JsonDocument inspectedBody = await ReadJsonAsync(inspected, timeout.Token))
        {
            Assert.Equal(
                "Invited readers",
                inspectedBody.RootElement.GetProperty("libraryName").GetString());
            Assert.Equal("Editor", inspectedBody.RootElement.GetProperty("role").GetString());
            Assert.True(
                inspectedBody.RootElement.GetProperty("allowsAccountCreation").GetBoolean());
        }

        using HttpResponseMessage crossSite = await AcceptNewAsync(
            client,
            credential,
            "InvitedReader",
            origin: "https://attacker.example",
            timeout.Token);
        await AssertProblemAsync(
            crossSite,
            HttpStatusCode.Forbidden,
            "legivum.libraries.cross_site_request_denied",
            timeout.Token);
        Assert.False(crossSite.Headers.Contains("Set-Cookie"));
        Assert.False(await IsInvitationConsumedAsync(
            factory.ConnectionString,
            invitationId,
            timeout.Token));

        using HttpResponseMessage accepted = await AcceptNewAsync(
            client,
            credential,
            "InvitedReader",
            origin: "https://library.example",
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.True(accepted.Headers.CacheControl?.NoStore);
        using JsonDocument acceptedBody = await ReadJsonAsync(accepted, timeout.Token);
        Guid accountId = acceptedBody.RootElement.GetProperty("accountId").GetGuid();
        Assert.Equal("InvitedReader", acceptedBody.RootElement.GetProperty("username").GetString());
        Assert.False(acceptedBody.RootElement.GetProperty("isInstanceAdmin").GetBoolean());
        Assert.Equal(libraryId, acceptedBody.RootElement.GetProperty("libraryId").GetGuid());
        Assert.Equal("Editor", acceptedBody.RootElement.GetProperty("role").GetString());
        Assert.False(string.IsNullOrWhiteSpace(
            acceptedBody.RootElement.GetProperty("csrfToken").GetString()));
        string cookie = string.Join(
            "; ",
            accepted.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));
        Assert.Contains("legivum_session=v1.", cookie, StringComparison.Ordinal);
        Assert.Contains("legivum_antiforgery=", cookie, StringComparison.Ordinal);

        Assert.Equal(
            (1, 1, 1, 1, 3),
            await ReadProvisioningCountsAsync(
                factory.ConnectionString,
                accountId,
                libraryId,
                invitationId,
                timeout.Token));
        using (var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me"))
        {
            meRequest.Headers.TryAddWithoutValidation("Cookie", cookie);
            using HttpResponseMessage me = await client.SendAsync(meRequest, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            using JsonDocument meBody = await ReadJsonAsync(me, timeout.Token);
            Assert.Equal(accountId, meBody.RootElement.GetProperty("accountId").GetGuid());
            Assert.False(meBody.RootElement.GetProperty("isInstanceAdmin").GetBoolean());
        }

        (Guid conflictInvitationId, string conflictCredential) = await CreateInvitationAsync(
            client,
            libraryId,
            ownerCookie,
            ownerCsrf,
            timeout.Token);
        using HttpResponseMessage usernameConflict = await AcceptNewAsync(
            client,
            conflictCredential,
            "InvitationOwner",
            origin: "https://library.example",
            timeout.Token);
        await AssertProblemAsync(
            usernameConflict,
            HttpStatusCode.Conflict,
            "legivum.identity.username_unavailable",
            timeout.Token);
        Assert.False(usernameConflict.Headers.Contains("Set-Cookie"));
        Assert.False(await IsInvitationConsumedAsync(
            factory.ConnectionString,
            conflictInvitationId,
            timeout.Token));

        (Guid rollbackInvitationId, string rollbackCredential) = await CreateInvitationAsync(
            client,
            libraryId,
            ownerCookie,
            ownerCsrf,
            timeout.Token);
        await InstallMembershipFailureTriggerAsync(factory.ConnectionString, timeout.Token);
        try
        {
            using HttpResponseMessage failed = await AcceptNewAsync(
                client,
                rollbackCredential,
                "RollbackReader",
                origin: "https://library.example",
                timeout.Token);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.False(failed.Headers.Contains("Set-Cookie"));
        }
        finally
        {
            await RemoveMembershipFailureTriggerAsync(factory.ConnectionString, timeout.Token);
        }
        Assert.False(await IsInvitationConsumedAsync(
            factory.ConnectionString,
            rollbackInvitationId,
            timeout.Token));
        Assert.Equal(
            0,
            await CountAccountsAsync(
                factory.ConnectionString,
                "ROLLBACKREADER",
                timeout.Token));

        (Guid racedInvitationId, string racedCredential) =
            await CreateInvitationAsync(
                client,
                libraryId,
                ownerCookie,
                ownerCsrf,
                timeout.Token);
        await using (var demotionConnection = new NpgsqlConnection(factory.ConnectionString))
        {
            await demotionConnection.OpenAsync(timeout.Token);
            await using NpgsqlTransaction demotion =
                await demotionConnection.BeginTransactionAsync(timeout.Token);
            await using (var command = new NpgsqlCommand(
                """
                UPDATE identity.accounts
                SET is_instance_admin = FALSE
                WHERE normalized_username = 'INVITATIONOWNER';
                """,
                demotionConnection,
                demotion))
            {
                Assert.Equal(1, await command.ExecuteNonQueryAsync(timeout.Token));
            }

            Task<HttpResponseMessage> racedAcceptance = AcceptNewAsync(
                client,
                racedCredential,
                "RacedNewReader",
                origin: "https://library.example",
                timeout.Token);
            await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
            Assert.False(racedAcceptance.IsCompleted);
            await demotion.CommitAsync(timeout.Token);

            using HttpResponseMessage deniedAfterDemotion = await racedAcceptance;
            await AssertProblemAsync(
                deniedAfterDemotion,
                HttpStatusCode.Forbidden,
                "legivum.libraries.account_creation_not_allowed",
                timeout.Token);
        }
        Assert.False(await IsInvitationConsumedAsync(
            factory.ConnectionString,
            racedInvitationId,
            timeout.Token));
        Assert.Equal(
            0,
            await CountAccountsAsync(
                factory.ConnectionString,
                "RACEDNEWREADER",
                timeout.Token));
        await SetInstanceAdministratorAsync(
            factory.ConnectionString,
            isAdministrator: true,
            timeout.Token);

        (Guid staleInvitationId, string staleCredential) = await CreateInvitationAsync(
            client,
            libraryId,
            ownerCookie,
            ownerCsrf,
            timeout.Token);
        await SetInstanceAdministratorAsync(
            factory.ConnectionString,
            isAdministrator: false,
            timeout.Token);
        using HttpResponseMessage staleIssuer = await AcceptNewAsync(
            client,
            staleCredential,
            "StaleReader",
            origin: "https://library.example",
            timeout.Token);
        await AssertProblemAsync(
            staleIssuer,
            HttpStatusCode.Forbidden,
            "legivum.libraries.account_creation_not_allowed",
            timeout.Token);
        Assert.False(staleIssuer.Headers.Contains("Set-Cookie"));
        Assert.False(await IsInvitationConsumedAsync(
            factory.ConnectionString,
            staleInvitationId,
            timeout.Token));
        Assert.Equal(
            0,
            await CountAccountsAsync(
                factory.ConnectionString,
                "STALEREADER",
                timeout.Token));

        HttpResponseMessage? limited = null;
        for (int attempt = 0; attempt < 20 && limited is null; attempt++)
        {
            HttpResponseMessage response = await InspectAsync(
                client,
                "v1.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                timeout.Token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                limited = response;
            }
            else
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                response.Dispose();
            }
        }
        using (limited)
        {
            Assert.NotNull(limited);
            Assert.True(limited.Headers.TryGetValues("Retry-After", out IEnumerable<string>? values));
            Assert.Equal("60", Assert.Single(values));
            Assert.False(limited.Headers.Contains("Set-Cookie"));
        }
        HttpResponseMessage[] repeatedLimits = await Task.WhenAll(
            Enumerable.Range(0, 8)
                .Select(_ => InspectAsync(
                    client,
                    "v1.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                    timeout.Token)));
        try
        {
            Assert.All(
                repeatedLimits,
                response => Assert.Equal(
                    HttpStatusCode.TooManyRequests,
                    response.StatusCode));
        }
        finally
        {
            foreach (HttpResponseMessage response in repeatedLimits)
            {
                response.Dispose();
            }
        }
        Assert.Equal(
            1,
            await CountRateLimitAuditsAsync(factory.ConnectionString, timeout.Token));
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
                username = "InvitationOwner",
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
            Content = JsonContent.Create(new { name = "Invited readers" }),
        };
        AddMutationHeaders(request, cookie, csrf);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<(Guid Id, string Credential)> CreateInvitationAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/invitations")
        {
            Content = JsonContent.Create(new { role = "Editor" }),
        };
        AddMutationHeaders(request, cookie, csrf);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (
            body.RootElement.GetProperty("id").GetGuid(),
            Assert.IsType<string>(body.RootElement.GetProperty("credential").GetString()));
    }

    private static Task<HttpResponseMessage> AcceptNewAsync(
        HttpClient client,
        string credential,
        string username,
        string origin,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/invitations/accept-new")
        {
            Content = JsonContent.Create(new
            {
                credential,
                username,
                password = "reader password is sufficiently long",
            }),
        };
        request.Headers.TryAddWithoutValidation("Origin", origin);
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> InspectAsync(
        HttpClient client,
        string credential,
        CancellationToken cancellationToken) =>
        client.PostAsJsonAsync(
            "/api/v1/invitations/inspect",
            new { credential },
            cancellationToken);

    private static async Task<(int Accounts, int Credentials, int Sessions, int Memberships, int Audits)>
        ReadProvisioningCountsAsync(
            string connectionString,
            Guid accountId,
            Guid libraryId,
            Guid invitationId,
            CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
              (SELECT count(*) FROM identity.accounts WHERE id = @account_id),
              (SELECT count(*) FROM identity.local_credentials WHERE account_id = @account_id),
              (SELECT count(*) FROM identity.web_sessions WHERE account_id = @account_id),
              (SELECT count(*) FROM libraries.library_memberships
               WHERE account_id = @account_id AND library_id = @library_id),
              (SELECT count(*) FROM identity.security_audit_events
               WHERE (resource_id IN (@account_id, @library_id, @invitation_id))
                 AND reason IN ('InvitationAccepted', 'InvitedRoleAssigned'));
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("invitation_id", invitationId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetInt32(3),
            reader.GetInt32(4));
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

    private static async Task<int> CountAccountsAsync(
        string connectionString,
        string normalizedUsername,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM identity.accounts WHERE normalized_username = @username;",
            connection);
        command.Parameters.AddWithValue("username", normalizedUsername);
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static async Task SetInstanceAdministratorAsync(
        string connectionString,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            UPDATE identity.accounts
            SET is_instance_admin = @is_administrator
            WHERE normalized_username = 'INVITATIONOWNER';
            """,
            connection);
        command.Parameters.AddWithValue("is_administrator", isAdministrator);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task<int> CountRateLimitAuditsAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM identity.security_audit_events
            WHERE event = 'LibraryInvitationAbuse'
              AND outcome = 'Denied'
              AND reason = 'RateLimited'
              AND octet_length(anonymous_subject_digest) = 32;
            """,
            connection);
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static async Task InstallMembershipFailureTriggerAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        await ExecuteAsync(
            connectionString,
            """
            CREATE OR REPLACE FUNCTION libraries.test_fail_invited_membership()
            RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              RAISE EXCEPTION 'injected membership failure';
            END;
            $$;
            CREATE TRIGGER test_fail_invited_membership
            BEFORE INSERT ON libraries.library_memberships
            FOR EACH ROW EXECUTE FUNCTION libraries.test_fail_invited_membership();
            """,
            cancellationToken);

    private static async Task RemoveMembershipFailureTriggerAsync(
        string connectionString,
        CancellationToken cancellationToken) =>
        await ExecuteAsync(
            connectionString,
            """
            DROP TRIGGER IF EXISTS test_fail_invited_membership ON libraries.library_memberships;
            DROP FUNCTION IF EXISTS libraries.test_fail_invited_membership();
            """,
            cancellationToken);

    private static async Task ExecuteAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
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
