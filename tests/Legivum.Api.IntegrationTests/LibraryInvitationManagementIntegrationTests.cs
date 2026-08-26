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

public sealed class LibraryInvitationManagementIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ManageInvitations_IsAuthorizedOneTimeAndRevisionSafe()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(
            client,
            factory,
            timeout.Token);
        Guid libraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            timeout.Token);

        using HttpResponseMessage memberInvitation = await CreateInvitationAsync(
            client,
            libraryId,
            cookie,
            csrf,
            Guid.NewGuid(),
            "Editor",
            timeout.Token);
        using JsonDocument memberInvitationBody = await ReadJsonAsync(
            memberInvitation,
            timeout.Token);
        string memberCredential = Assert.IsType<string>(
            memberInvitationBody.RootElement.GetProperty("credential").GetString());
        (Guid memberAccountId, string memberCookie, string memberCsrf) =
            await AcceptNewAccountAsync(client, memberCredential, timeout.Token);

        using HttpResponseMessage editorList = await GetMembersAsync(
            client,
            libraryId,
            memberCookie,
            timeout.Token);
        await AssertProblemAsync(
            editorList,
            HttpStatusCode.Forbidden,
            "legivum.libraries.member_forbidden",
            timeout.Token);

        using HttpResponseMessage firstMemberPage = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/members?limit=1",
            cookie,
            timeout.Token);
        using JsonDocument firstMemberBody = await ReadJsonAsync(
            firstMemberPage,
            timeout.Token);
        JsonElement invitedMember = Assert.Single(
            firstMemberBody.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(memberAccountId, invitedMember.GetProperty("accountId").GetGuid());
        Assert.Equal("InvitationMember", invitedMember.GetProperty("username").GetString());
        Assert.Equal("Editor", invitedMember.GetProperty("role").GetString());
        string memberCursor = Assert.IsType<string>(
            firstMemberBody.RootElement.GetProperty("nextCursor").GetString());
        using HttpResponseMessage secondMemberPage = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/members?limit=1&cursor={Uri.EscapeDataString(memberCursor)}",
            cookie,
            timeout.Token);
        using JsonDocument secondMemberBody = await ReadJsonAsync(
            secondMemberPage,
            timeout.Token);
        JsonElement ownerMember = Assert.Single(
            secondMemberBody.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(accountId, ownerMember.GetProperty("accountId").GetGuid());
        Assert.Equal("Owner", ownerMember.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, secondMemberBody.RootElement.GetProperty("nextCursor").ValueKind);

        using HttpResponseMessage missingMemberCsrf = await ChangeMemberRoleAsync(
            client,
            libraryId,
            memberAccountId,
            cookie,
            csrf: null,
            "Admin",
            timeout.Token);
        await AssertProblemAsync(
            missingMemberCsrf,
            HttpStatusCode.BadRequest,
            "legivum.libraries.csrf_invalid",
            timeout.Token);
        using HttpResponseMessage changedMember = await ChangeMemberRoleAsync(
            client,
            libraryId,
            memberAccountId,
            cookie,
            csrf,
            "Admin",
            timeout.Token);
        Assert.Equal(HttpStatusCode.NoContent, changedMember.StatusCode);

        using HttpResponseMessage adminList = await GetMembersAsync(
            client,
            libraryId,
            memberCookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, adminList.StatusCode);

        Guid otherLibraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            timeout.Token);
        using HttpResponseMessage crossLibraryTarget = await ChangeMemberRoleAsync(
            client,
            otherLibraryId,
            memberAccountId,
            cookie,
            csrf,
            "Viewer",
            timeout.Token);
        await AssertProblemAsync(
            crossLibraryTarget,
            HttpStatusCode.NotFound,
            "legivum.libraries.member_not_found",
            timeout.Token);

        using HttpResponseMessage ownerProtected = await ChangeMemberRoleAsync(
            client,
            libraryId,
            accountId,
            memberCookie,
            memberCsrf,
            "Viewer",
            timeout.Token);
        await AssertProblemAsync(
            ownerProtected,
            HttpStatusCode.Conflict,
            "legivum.libraries.member_owner_protected",
            timeout.Token);
        using HttpResponseMessage invalidMemberRole = await ChangeMemberRoleAsync(
            client,
            libraryId,
            memberAccountId,
            cookie,
            csrf,
            "Owner",
            timeout.Token);
        await AssertProblemAsync(
            invalidMemberRole,
            HttpStatusCode.BadRequest,
            "legivum.libraries.member_invalid",
            timeout.Token);

        using HttpResponseMessage changedToViewer = await ChangeMemberRoleAsync(
            client,
            libraryId,
            memberAccountId,
            cookie,
            csrf,
            "Viewer",
            timeout.Token);
        Assert.Equal(HttpStatusCode.NoContent, changedToViewer.StatusCode);
        using HttpResponseMessage viewerList = await GetMembersAsync(
            client,
            libraryId,
            memberCookie,
            timeout.Token);
        await AssertProblemAsync(
            viewerList,
            HttpStatusCode.Forbidden,
            "legivum.libraries.member_forbidden",
            timeout.Token);
        using HttpResponseMessage restoredAdmin = await ChangeMemberRoleAsync(
            client,
            libraryId,
            memberAccountId,
            cookie,
            csrf,
            "Admin",
            timeout.Token);
        Assert.Equal(HttpStatusCode.NoContent, restoredAdmin.StatusCode);

        using HttpResponseMessage removedMember = await RemoveMemberAsync(
            client,
            libraryId,
            memberAccountId,
            cookie,
            csrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.NoContent, removedMember.StatusCode);
        using HttpResponseMessage removedAgain = await RemoveMemberAsync(
            client,
            libraryId,
            memberAccountId,
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            removedAgain,
            HttpStatusCode.NotFound,
            "legivum.libraries.member_not_found",
            timeout.Token);
        using HttpResponseMessage formerMemberList = await GetMembersAsync(
            client,
            libraryId,
            memberCookie,
            timeout.Token);
        await AssertProblemAsync(
            formerMemberList,
            HttpStatusCode.Forbidden,
            "legivum.libraries.member_forbidden",
            timeout.Token);
        Assert.Equal(
            4,
            await CountMembershipChangeAuditsAsync(
                factory.ConnectionString,
                libraryId,
                timeout.Token));

        Guid requestId = Guid.NewGuid();

        using HttpResponseMessage missingCsrf = await CreateInvitationAsync(
            client,
            libraryId,
            cookie,
            csrf: null,
            requestId,
            "Editor",
            timeout.Token);
        await AssertProblemAsync(
            missingCsrf,
            HttpStatusCode.BadRequest,
            "legivum.libraries.csrf_invalid",
            timeout.Token);

        using HttpResponseMessage ownerRole = await CreateInvitationAsync(
            client,
            libraryId,
            cookie,
            csrf,
            Guid.NewGuid(),
            "Owner",
            timeout.Token);
        await AssertProblemAsync(
            ownerRole,
            HttpStatusCode.BadRequest,
            "legivum.libraries.invitation_invalid",
            timeout.Token);

        using HttpResponseMessage created = await CreateInvitationAsync(
            client,
            libraryId,
            cookie,
            csrf,
            requestId,
            "Editor",
            timeout.Token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        string createdJson = await created.Content.ReadAsStringAsync(timeout.Token);
        using JsonDocument createdBody = JsonDocument.Parse(createdJson);
        Guid invitationId = createdBody.RootElement.GetProperty("id").GetGuid();
        string credential = Assert.IsType<string>(
            createdBody.RootElement.GetProperty("credential").GetString());
        Assert.Equal(46, credential.Length);
        Assert.Equal("Editor", createdBody.RootElement.GetProperty("role").GetString());
        Assert.True(createdBody.RootElement.GetProperty("allowsAccountCreation").GetBoolean());
        Assert.Equal(1, createdBody.RootElement.GetProperty("revision").GetInt64());
        await AssertStoredCredentialAsync(
            factory.ConnectionString,
            invitationId,
            credential,
            timeout.Token);

        using HttpResponseMessage replay = await CreateInvitationAsync(
            client,
            libraryId,
            cookie,
            csrf,
            requestId,
            "Editor",
            timeout.Token);
        await AssertProblemAsync(
            replay,
            HttpStatusCode.Conflict,
            "legivum.libraries.invitation_credential_already_issued",
            timeout.Token);
        Assert.DoesNotContain(
            credential,
            await replay.Content.ReadAsStringAsync(timeout.Token),
            StringComparison.Ordinal);

        using HttpResponseMessage conflict = await CreateInvitationAsync(
            client,
            libraryId,
            cookie,
            csrf,
            requestId,
            "Viewer",
            timeout.Token);
        await AssertProblemAsync(
            conflict,
            HttpStatusCode.Conflict,
            "legivum.libraries.idempotency_conflict",
            timeout.Token);

        using HttpResponseMessage listed = await GetInvitationsAsync(
            client,
            libraryId,
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        string listedJson = await listed.Content.ReadAsStringAsync(timeout.Token);
        Assert.DoesNotContain(credential, listedJson, StringComparison.Ordinal);
        using JsonDocument listedBody = JsonDocument.Parse(listedJson);
        JsonElement item = Assert.Single(
            listedBody.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(invitationId, item.GetProperty("id").GetGuid());
        Assert.True(item.GetProperty("allowsAccountCreation").GetBoolean());
        Assert.True(item.GetProperty("effectiveAllowsAccountCreation").GetBoolean());

        await SetInstanceAdministratorAsync(
            factory.ConnectionString,
            accountId,
            isAdministrator: false,
            timeout.Token);
        using HttpResponseMessage staleCapability = await GetInvitationsAsync(
            client,
            libraryId,
            cookie,
            timeout.Token);
        using JsonDocument staleBody = await ReadJsonAsync(staleCapability, timeout.Token);
        JsonElement staleItem = Assert.Single(
            staleBody.RootElement.GetProperty("items").EnumerateArray());
        Assert.True(staleItem.GetProperty("allowsAccountCreation").GetBoolean());
        Assert.False(staleItem.GetProperty("effectiveAllowsAccountCreation").GetBoolean());
        using HttpResponseMessage capabilityDowngradeReplay =
            await CreateInvitationAsync(
                client,
                libraryId,
                cookie,
                csrf,
                requestId,
                "Editor",
                timeout.Token);
        await AssertProblemAsync(
            capabilityDowngradeReplay,
            HttpStatusCode.Conflict,
            "legivum.libraries.idempotency_conflict",
            timeout.Token);

        using HttpResponseMessage staleRevision = await RevokeInvitationAsync(
            client,
            libraryId,
            invitationId,
            cookie,
            csrf,
            expectedRevision: 2,
            timeout.Token);
        await AssertProblemAsync(
            staleRevision,
            HttpStatusCode.Conflict,
            "legivum.libraries.invitation_revision_conflict",
            timeout.Token);

        using HttpResponseMessage revoked = await RevokeInvitationAsync(
            client,
            libraryId,
            invitationId,
            cookie,
            csrf,
            expectedRevision: 1,
            timeout.Token);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);

        using HttpResponseMessage revokedAgain = await RevokeInvitationAsync(
            client,
            libraryId,
            invitationId,
            cookie,
            csrf,
            expectedRevision: 2,
            timeout.Token);
        await AssertProblemAsync(
            revokedAgain,
            HttpStatusCode.Conflict,
            "legivum.libraries.invitation_not_pending",
            timeout.Token);

        using HttpResponseMessage empty = await GetInvitationsAsync(
            client,
            libraryId,
            cookie,
            timeout.Token);
        using JsonDocument emptyBody = await ReadJsonAsync(empty, timeout.Token);
        Assert.Empty(emptyBody.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(
            2,
            await CountInvitationAuditEventsAsync(
                factory.ConnectionString,
                invitationId,
                timeout.Token));

        Guid concurrentRequestId = Guid.NewGuid();
        Task<HttpResponseMessage>[] concurrentCreates =
        [
            CreateInvitationAsync(
                client,
                libraryId,
                cookie,
                csrf,
                concurrentRequestId,
                "Viewer",
                timeout.Token),
            CreateInvitationAsync(
                client,
                libraryId,
                cookie,
                csrf,
                concurrentRequestId,
                "Viewer",
                timeout.Token),
        ];
        HttpResponseMessage[] concurrentResponses = await Task.WhenAll(concurrentCreates);
        try
        {
            HttpResponseMessage concurrentCreated = Assert.Single(
                concurrentResponses,
                response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(
                concurrentResponses,
                response => response.StatusCode == HttpStatusCode.Conflict);
            using JsonDocument concurrentBody = await ReadJsonAsync(
                concurrentCreated,
                timeout.Token);
            Assert.False(
                concurrentBody.RootElement
                    .GetProperty("allowsAccountCreation")
                    .GetBoolean());
            Assert.Equal(
                1,
                await CountInvitationsByRequestAsync(
                    factory.ConnectionString,
                    libraryId,
                    concurrentRequestId,
                    timeout.Token));
        }
        finally
        {
            foreach (HttpResponseMessage response in concurrentResponses)
            {
                response.Dispose();
            }
        }

        await SetMembershipRoleAsync(
            factory.ConnectionString,
            libraryId,
            "Editor",
            timeout.Token);

        using HttpResponseMessage forbiddenCreate = await CreateInvitationAsync(
            client,
            libraryId,
            cookie,
            csrf,
            Guid.NewGuid(),
            "Viewer",
            timeout.Token);
        await AssertProblemAsync(
            forbiddenCreate,
            HttpStatusCode.Forbidden,
            "legivum.libraries.invitation_forbidden",
            timeout.Token);

        using HttpResponseMessage forbiddenList = await GetInvitationsAsync(
            client,
            libraryId,
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            forbiddenList,
            HttpStatusCode.Forbidden,
            "legivum.libraries.invitation_forbidden",
            timeout.Token);
        Assert.Equal(
            2,
            await CountManagementDenialAuditsAsync(
                factory.ConnectionString,
                libraryId,
                timeout.Token));

        using HttpResponseMessage anonymous = await GetInvitationsAsync(
            client,
            libraryId,
            cookie: string.Empty,
            timeout.Token);
        await AssertProblemAsync(
            anonymous,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);

        await SetMembershipRoleAsync(
            factory.ConnectionString,
            libraryId,
            "Admin",
            timeout.Token);
        await SetInstanceAdministratorAsync(
            factory.ConnectionString,
            accountId,
            isAdministrator: true,
            timeout.Token);
        using HttpResponseMessage capabilityUpgradeReplay =
            await CreateInvitationAsync(
                client,
                libraryId,
                cookie,
                csrf,
                concurrentRequestId,
                "Viewer",
                timeout.Token);
        await AssertProblemAsync(
            capabilityUpgradeReplay,
            HttpStatusCode.Conflict,
            "legivum.libraries.idempotency_conflict",
            timeout.Token);
        using HttpResponseMessage invalidLimit = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/invitations?limit=51",
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            invalidLimit,
            HttpStatusCode.BadRequest,
            "legivum.libraries.invitation_cursor_invalid",
            timeout.Token);
        using HttpResponseMessage invalidCursor = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/invitations?cursor=tampered",
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            invalidCursor,
            HttpStatusCode.BadRequest,
            "legivum.libraries.invitation_cursor_invalid",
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
                command.Parameters.AddWithValue("account_id", accountId);
                Assert.Equal(1, await command.ExecuteNonQueryAsync(timeout.Token));
            }

            Task<HttpResponseMessage> racedCreate = CreateInvitationAsync(
                client,
                libraryId,
                cookie,
                csrf,
                Guid.NewGuid(),
                "Viewer",
                timeout.Token);
            await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
            Assert.False(racedCreate.IsCompleted);
            await demotion.CommitAsync(timeout.Token);

            using HttpResponseMessage deniedAfterDemotion = await racedCreate;
            await AssertProblemAsync(
                deniedAfterDemotion,
                HttpStatusCode.Forbidden,
                "legivum.libraries.invitation_forbidden",
                timeout.Token);
        }
    }

    private static async Task<(Guid AccountId, string Cookie, string Csrf)> CompleteSetupAsync(
        HttpClient client,
        IdentityAccessWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        string setupCredential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential = setupCredential,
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
            Content = JsonContent.Create(new { name = "Invitation library" }),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> CreateInvitationAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string? csrf,
        Guid requestId,
        string role,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/invitations")
        {
            Content = JsonContent.Create(new
            {
                role,
                allowsAccountCreation = true,
            }),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        request.Headers.TryAddWithoutValidation("Idempotency-Key", requestId.ToString("D"));
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> RevokeInvitationAsync(
        HttpClient client,
        Guid libraryId,
        Guid invitationId,
        string cookie,
        string csrf,
        long expectedRevision,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/invitations/{invitationId:D}/revoke")
        {
            Content = JsonContent.Create(new { expectedRevision }),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> GetInvitationsAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        CancellationToken cancellationToken) =>
        GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/invitations",
            cookie,
            cancellationToken);

    private static Task<HttpResponseMessage> GetMembersAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        CancellationToken cancellationToken) =>
        GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/members",
            cookie,
            cancellationToken);

    private static Task<HttpResponseMessage> ChangeMemberRoleAsync(
        HttpClient client,
        Guid libraryId,
        Guid accountId,
        string cookie,
        string? csrf,
        string role,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Patch,
            $"/api/v1/libraries/{libraryId:D}/members/{accountId:D}")
        {
            Content = JsonContent.Create(new { role }),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> RemoveMemberAsync(
        HttpClient client,
        Guid libraryId,
        Guid accountId,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"/api/v1/libraries/{libraryId:D}/members/{accountId:D}");
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        return client.SendAsync(request, cancellationToken);
    }

    private static async Task<(Guid AccountId, string Cookie, string Csrf)> AcceptNewAccountAsync(
        HttpClient client,
        string credential,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/invitations/accept-new")
        {
            Content = JsonContent.Create(new
            {
                credential,
                username = "InvitationMember",
                password = "another correct horse battery staple 2026",
            }),
        };
        request.Headers.TryAddWithoutValidation("Origin", "https://library.example");
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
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

    private static async Task AssertStoredCredentialAsync(
        string connectionString,
        Guid invitationId,
        string credential,
        CancellationToken cancellationToken)
    {
        byte[] entropy = WebEncoders.Base64UrlDecode(credential[3..]);
        byte[] expectedHash = SHA256.HashData(entropy);
        CryptographicOperations.ZeroMemory(entropy);
        const string sql = """
            SELECT credential_hash
            FROM libraries.library_invitations
            WHERE id = @id;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", invitationId);
        byte[] actualHash = Assert.IsType<byte[]>(
            await command.ExecuteScalarAsync(cancellationToken));
        Assert.Equal(expectedHash, actualHash);
        Assert.False(actualHash.AsSpan().SequenceEqual(
            System.Text.Encoding.UTF8.GetBytes(credential)));
    }

    private static async Task SetInstanceAdministratorAsync(
        string connectionString,
        Guid accountId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        const string sql = "UPDATE identity.accounts SET is_instance_admin = @value WHERE id = @id;";
        await ExecuteAsync(
            connectionString,
            sql,
            cancellationToken,
            ("value", isAdministrator),
            ("id", accountId));
    }

    private static Task SetMembershipRoleAsync(
        string connectionString,
        Guid libraryId,
        string role,
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            connectionString,
            "UPDATE libraries.library_memberships SET role = @role WHERE library_id = @id;",
            cancellationToken,
            ("role", role),
            ("id", libraryId));

    private static async Task<int> CountInvitationAuditEventsAsync(
        string connectionString,
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM identity.security_audit_events
            WHERE event = 'LibraryInvitationChanged' AND resource_id = @id;
            """,
            connection);
        command.Parameters.AddWithValue("id", invitationId);
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountManagementDenialAuditsAsync(
        string connectionString,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM identity.security_audit_events
            WHERE event = 'LibraryInvitationManagement'
              AND outcome = 'Denied'
              AND library_id = @library_id;
            """,
            connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountMembershipChangeAuditsAsync(
        string connectionString,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM identity.security_audit_events
            WHERE event = 'LibraryMemberChanged'
              AND reason IN ('MemberRoleChanged', 'MemberRemoved')
              AND library_id = @library_id;
            """,
            connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountInvitationsByRequestAsync(
        string connectionString,
        Guid libraryId,
        Guid requestId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM libraries.library_invitations
            WHERE library_id = @library_id AND creation_request_id = @request_id;
            """,
            connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("request_id", requestId);
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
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
