using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class PasswordResetIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private const string OriginalPassword = "correct horse battery staple 2026";
    private const string NewPassword = "a brand new reading lamp 2026";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ResetLink_ReplacesPasswordEndsSessionsAndIsSingleUse()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = PasswordResetTestClient.Create(factory);
        string browserSession = await PasswordResetTestClient.CompleteSetupAsync(
            client,
            factory,
            "ReaderAdmin",
            OriginalPassword,
            timeout.Token);
        string secondSession = await PasswordResetTestClient.LoginAsync(
            client,
            "ReaderAdmin",
            OriginalPassword,
            timeout.Token);

        // The operator can recover a forgotten username from the console.
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IReadOnlyList<AccountListingItem> accounts = await scope.ServiceProvider
                .GetRequiredService<IAccountListing>()
                .ListAsync(timeout.Token);
            AccountListingItem account = Assert.Single(accounts);
            Assert.Equal("ReaderAdmin", account.Username);
            Assert.True(account.IsInstanceAdmin);
            Assert.True(account.IsActive);
        }

        await Assert.ThrowsAsync<PasswordResetUnavailableException>(() =>
            PasswordResetTestClient.IssueAsync(factory, "NobodyHere", timeout.Token));

        // A new link replaces the previous one. Usernames match case-insensitively.
        string replaced = await PasswordResetTestClient.IssueAsync(
            factory,
            "readeradmin",
            timeout.Token);
        string current = await PasswordResetTestClient.IssueAsync(
            factory,
            "ReaderAdmin",
            timeout.Token);
        await AssertInvalidAsync(
            await CompleteAsync(client, replaced, NewPassword, timeout.Token),
            timeout.Token);

        // A password outside the policy says so and leaves the link usable.
        await AssertProblemAsync(
            await CompleteAsync(client, current, "too short", timeout.Token),
            "legivum.identity.password_reset_password_invalid",
            timeout.Token);

        // Malformed credentials spend no budget, and another credential's
        // budget is separate: a stranger cannot rate limit the owner's link.
        for (int attempt = 0; attempt < 8; attempt++)
        {
            await AssertInvalidAsync(
                await CompleteAsync(client, "v1.not-a-credential", NewPassword, timeout.Token),
                timeout.Token);
        }
        string stranger = "v1." + Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        for (int attempt = 0; attempt < 5; attempt++)
        {
            await AssertInvalidAsync(
                await CompleteAsync(client, stranger, NewPassword, timeout.Token),
                timeout.Token);
        }
        using (HttpResponseMessage strangerLimited = await CompleteAsync(
            client,
            stranger,
            NewPassword,
            timeout.Token))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, strangerLimited.StatusCode);
        }

        string expired = await PasswordResetTestClient.IssueAsync(
            factory,
            "ReaderAdmin",
            timeout.Token);
        await ExpireAsync(timeout.Token);
        await AssertInvalidAsync(
            await CompleteAsync(client, expired, NewPassword, timeout.Token),
            timeout.Token);

        // A session that outlives the reset only because it was created from
        // the old credential at the same moment is ended by the stamp.
        string racingSession = await PasswordResetTestClient.LoginAsync(
            client,
            "ReaderAdmin",
            OriginalPassword,
            timeout.Token);
        Guid accountId;
        Guid stampBefore;
        await using (var before = new NpgsqlConnection(factory.ConnectionString))
        {
            await before.OpenAsync(timeout.Token);
            await using var command = new NpgsqlCommand(
                "SELECT id, security_stamp FROM identity.accounts;",
                before);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(timeout.Token);
            Assert.True(await reader.ReadAsync(timeout.Token));
            accountId = reader.GetGuid(0);
            stampBefore = reader.GetGuid(1);
        }

        string valid = await PasswordResetTestClient.IssueAsync(
            factory,
            "ReaderAdmin",
            timeout.Token);
        using (HttpResponseMessage success = await CompleteAsync(
            client,
            valid,
            NewPassword,
            timeout.Token))
        {
            Assert.Equal(HttpStatusCode.NoContent, success.StatusCode);
            Assert.True(success.Headers.CacheControl?.NoStore);
            Assert.False(success.Headers.Contains("Set-Cookie"));
        }

        // Every existing session ends; only the new password signs in.
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await PasswordResetTestClient.MeAsync(client, browserSession, timeout.Token));
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await PasswordResetTestClient.MeAsync(client, secondSession, timeout.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PasswordResetTestClient.LoginAsync(
                client,
                "ReaderAdmin",
                OriginalPassword,
                timeout.Token));
        string renewed = await PasswordResetTestClient.LoginAsync(
            client,
            "ReaderAdmin",
            NewPassword,
            timeout.Token);
        Assert.Equal(
            HttpStatusCode.OK,
            await PasswordResetTestClient.MeAsync(client, renewed, timeout.Token));

        await using (var revive = new NpgsqlConnection(factory.ConnectionString))
        {
            await revive.OpenAsync(timeout.Token);
            await using var command = new NpgsqlCommand(
                "UPDATE identity.web_sessions SET revoked_at = NULL " +
                "WHERE security_stamp = @stamp AND token_version = 1;",
                revive);
            command.Parameters.AddWithValue("stamp", stampBefore);
            Assert.True(await command.ExecuteNonQueryAsync(timeout.Token) >= 3);
        }
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await PasswordResetTestClient.MeAsync(client, racingSession, timeout.Token));
        Assert.Equal(
            HttpStatusCode.OK,
            await PasswordResetTestClient.MeAsync(client, renewed, timeout.Token));

        // Native device sessions follow the same rule.
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            var devices = scope.ServiceProvider
                .GetRequiredService<Legivum.Modules.IdentityAccess.Features.NativeAuthorization.NativeGrantSessionStore>();
            Guid staleDevice = await devices.CreateAsync(accountId, stampBefore, timeout.Token);
            Assert.Null(await devices.FindActiveAsync(staleDevice, timeout.Token));
            Guid stampAfter;
            await using (var after = new NpgsqlConnection(factory.ConnectionString))
            {
                await after.OpenAsync(timeout.Token);
                await using var command = new NpgsqlCommand(
                    "SELECT security_stamp FROM identity.accounts;",
                    after);
                stampAfter = (Guid)(await command.ExecuteScalarAsync(timeout.Token))!;
            }
            Assert.NotEqual(stampBefore, stampAfter);
            Guid currentDevice = await devices.CreateAsync(accountId, stampAfter, timeout.Token);
            Assert.NotNull(await devices.FindActiveAsync(currentDevice, timeout.Token));
        }

        // The credential is single-use. Its budget is five attempts a minute.
        for (int attempt = 0; attempt < 4; attempt++)
        {
            await AssertInvalidAsync(
                await CompleteAsync(client, valid, "yet another password 2026", timeout.Token),
                timeout.Token);
        }
        using (HttpResponseMessage limited = await CompleteAsync(
            client,
            valid,
            "yet another password 2026",
            timeout.Token))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.Equal("60", limited.Headers.RetryAfter?.ToString());
        }

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(timeout.Token);
        Assert.Equal(0L, await ScalarAsync(
            connection,
            "SELECT count(*) FROM identity.password_resets;",
            timeout.Token));
        Assert.Equal(4L, await ScalarAsync(
            connection,
            "SELECT count(*) FROM identity.security_audit_events WHERE event = 'PasswordResetLinkIssued';",
            timeout.Token));
        Assert.Equal(1L, await ScalarAsync(
            connection,
            "SELECT count(*) FROM identity.security_audit_events " +
            "WHERE event = 'PasswordResetCompleted' AND reason = 'PasswordReplacedSessionsRevoked';",
            timeout.Token));
        // A hash in an older format is upgraded at sign-in, in place.
        string legacyHash = new Microsoft.AspNetCore.Identity.PasswordHasher<object>(
            Microsoft.Extensions.Options.Options.Create(new Microsoft.AspNetCore.Identity.PasswordHasherOptions
            {
                CompatibilityMode = Microsoft.AspNetCore.Identity.PasswordHasherCompatibilityMode.IdentityV2,
            })).HashPassword(new object(), NewPassword);
        await using (var legacy = new NpgsqlCommand(
            "UPDATE identity.local_credentials SET password_hash = @hash;",
            connection))
        {
            legacy.Parameters.AddWithValue("hash", legacyHash);
            Assert.Equal(1, await legacy.ExecuteNonQueryAsync(timeout.Token));
        }
        await PasswordResetTestClient.LoginAsync(client, "ReaderAdmin", NewPassword, timeout.Token);
        await using (var upgraded = new NpgsqlCommand(
            "SELECT password_hash FROM identity.local_credentials;",
            connection))
        {
            string upgradedHash = Assert.IsType<string>(await upgraded.ExecuteScalarAsync(timeout.Token));
            Assert.NotEqual(legacyHash, upgradedHash);
            Assert.Equal(0x01, Convert.FromBase64String(upgradedHash)[0]);
        }

        string token = valid["v1.".Length..];
        Assert.Equal(0L, await ScalarAsync(
            connection,
            "SELECT count(*) FROM identity.security_audit_events " +
            $"WHERE strpos(row_to_json(security_audit_events)::text, '{token}') > 0 " +
            $"OR strpos(row_to_json(security_audit_events)::text, '{NewPassword}') > 0;",
            timeout.Token));
    }

    private static Task<HttpResponseMessage> CompleteAsync(
        HttpClient client,
        string credential,
        string password,
        CancellationToken cancellationToken) =>
        client.PostAsJsonAsync(
            "/api/v1/password-reset/complete",
            new { credential, password },
            cancellationToken);

    private static Task AssertInvalidAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        AssertProblemAsync(response, "legivum.identity.password_reset_invalid", cancellationToken);

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        string code,
        CancellationToken cancellationToken)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using JsonDocument body = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        }
    }

    private async Task ExpireAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE identity.password_resets SET issued_at = NOW() - INTERVAL '1 hour', " +
            "expires_at = NOW() - INTERVAL '1 second';",
            connection);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task<long> ScalarAsync(
        NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(
            await command.ExecuteScalarAsync(cancellationToken),
            System.Globalization.CultureInfo.InvariantCulture);
    }
}

public sealed class PasswordResetConcurrencyIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ResetLink_ConcurrentUse_SucceedsExactlyOnce()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = PasswordResetTestClient.Create(factory);
        await PasswordResetTestClient.CompleteSetupAsync(
            client,
            factory,
            "RaceAdmin",
            "correct horse battery staple 2026",
            timeout.Token);
        string credential = await PasswordResetTestClient.IssueAsync(
            factory,
            "RaceAdmin",
            timeout.Token);

        HttpResponseMessage[] responses = await Task.WhenAll(
            client.PostAsJsonAsync(
                "/api/v1/password-reset/complete",
                new { credential, password = "first racing password 2026" },
                timeout.Token),
            client.PostAsJsonAsync(
                "/api/v1/password-reset/complete",
                new { credential, password = "second racing password 2026" },
                timeout.Token));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }
    }
}

internal static class PasswordResetTestClient
{
    internal static HttpClient Create(IdentityAccessWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });

    internal static async Task<string> IssueAsync(
        IdentityAccessWebApplicationFactory factory,
        string username,
        CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        PasswordResetLinkCredential credential = await scope.ServiceProvider
            .GetRequiredService<IPasswordResetLinkIssuer>()
            .IssueAsync(username, cancellationToken);
        return $"v{credential.Version}.{credential.Token}";
    }

    internal static async Task<string> CompleteSetupAsync(
        HttpClient client,
        IdentityAccessWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new { credential, username, password },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return SessionCookie(response);
    }

    internal static async Task<string> LoginAsync(
        HttpClient client,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { username, password },
            cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Sign-in failed with {response.StatusCode}.");
        }
        return SessionCookie(response);
    }

    internal static async Task<HttpStatusCode> MeAsync(
        HttpClient client,
        string cookie,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }

    private static string SessionCookie(HttpResponseMessage response) =>
        string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));
}
