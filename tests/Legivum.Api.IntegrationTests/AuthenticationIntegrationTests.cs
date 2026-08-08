using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class AuthenticationIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private const string Password = "correct horse battery staple 2026";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AuthenticationLifecycle_IsUniformCsrfProtectedRevocableAndUpgradeAware()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });

        (string setupCookie, string setupCsrf) = await CompleteSetupAsync(
            client,
            factory,
            timeout.Token);
        using HttpResponseMessage me = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/v1/auth/me",
            setupCookie,
            csrfToken: null,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.True(me.Headers.CacheControl?.NoStore);
        using JsonDocument meBody = await ReadJsonAsync(me, timeout.Token);
        Assert.Equal("FirstAdmin", meBody.RootElement.GetProperty("username").GetString());
        Assert.True(meBody.RootElement.GetProperty("isInstanceAdmin").GetBoolean());
        string meCsrf = Assert.IsType<string>(
            meBody.RootElement.GetProperty("csrfToken").GetString());
        Assert.NotEmpty(meCsrf);

        using HttpResponseMessage missingCsrf = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/v1/auth/logout",
            setupCookie,
            csrfToken: null,
            timeout.Token);
        await AssertProblemAsync(
            missingCsrf,
            HttpStatusCode.BadRequest,
            "legivum.identity.csrf_invalid",
            timeout.Token);
        Assert.False(missingCsrf.Headers.Contains("Set-Cookie"));

        using HttpResponseMessage missingSessionAndCsrf = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/v1/auth/logout",
            cookie: string.Empty,
            csrfToken: null,
            timeout.Token);
        await AssertProblemAsync(
            missingSessionAndCsrf,
            HttpStatusCode.BadRequest,
            "legivum.identity.csrf_invalid",
            timeout.Token);
        Assert.False(missingSessionAndCsrf.Headers.Contains("Set-Cookie"));

        using HttpResponseMessage logout = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/v1/auth/logout",
            setupCookie,
            meCsrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains(
            logout.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("legivum_session=", StringComparison.Ordinal) &&
                value.Contains("expires=", StringComparison.OrdinalIgnoreCase));

        using HttpResponseMessage revokedMe = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/v1/auth/me",
            setupCookie,
            csrfToken: null,
            timeout.Token);
        await AssertProblemAsync(
            revokedMe,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);

        using HttpResponseMessage replayLogout = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/v1/auth/logout",
            setupCookie,
            setupCsrf,
            timeout.Token);
        Assert.Equal(HttpStatusCode.NoContent, replayLogout.StatusCode);

        using HttpResponseMessage knownFailure = await LoginAsync(
            client,
            "FirstAdmin",
            "incorrect password",
            timeout.Token);
        using HttpResponseMessage unknownFailure = await LoginAsync(
            client,
            "UnknownAdmin",
            "incorrect password",
            timeout.Token);
        string? knownFailureTitle = await AssertUniformUnauthorizedAsync(
            knownFailure,
            timeout.Token);
        string? unknownFailureTitle = await AssertUniformUnauthorizedAsync(
            unknownFailure,
            timeout.Token);
        Assert.Equal(
            knownFailureTitle,
            unknownFailureTitle);

        await ReplaceWithLegacyPasswordHashAsync(factory.ConnectionString, timeout.Token);
        using HttpResponseMessage login = await LoginAsync(
            client,
            "  firstadmin  ",
            Password,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        string loginCookie = ReadSessionCookie(login);
        AssertSessionCookiePolicy(login);
        using JsonDocument loginBody = await ReadJsonAsync(login, timeout.Token);
        Assert.NotEmpty(Assert.IsType<string>(
            loginBody.RootElement.GetProperty("csrfToken").GetString()));
        await AssertCurrentHashPolicyAsync(factory.ConnectionString, timeout.Token);

        using HttpResponseMessage loggedInMe = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/v1/auth/me",
            loginCookie,
            csrfToken: null,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, loggedInMe.StatusCode);

        await ExpireActiveSessionAsync(factory.ConnectionString, timeout.Token);
        using HttpResponseMessage expiredMe = await SendAsync(
            client,
            HttpMethod.Get,
            "/api/v1/auth/me",
            loginCookie,
            csrfToken: null,
            timeout.Token);
        await AssertProblemAsync(
            expiredMe,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            timeout.Token);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using HttpResponseMessage limitedFailure = await LoginAsync(
                client,
                "RateLimitedSubject",
                "incorrect password",
                timeout.Token);
            await AssertUniformUnauthorizedAsync(limitedFailure, timeout.Token);
        }
        using HttpResponseMessage rateLimited = await LoginAsync(
            client,
            "RateLimitedSubject",
            "incorrect password",
            timeout.Token);
        await AssertProblemAsync(
            rateLimited,
            HttpStatusCode.TooManyRequests,
            "legivum.identity.login_rate_limited",
            timeout.Token);
        Assert.Equal(TimeSpan.FromSeconds(60), rateLimited.Headers.RetryAfter?.Delta);
    }

    private static async Task<(string Cookie, string Csrf)> CompleteSetupAsync(
        HttpClient client,
        IdentityAccessWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new { credential, username = "FirstAdmin", password = Password },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        string antiforgeryCookie = Assert.Single(
            response.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("legivum_antiforgery=", StringComparison.Ordinal));
        Assert.Contains("httponly", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
        string cookie = ReadCookieHeader(response);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        string csrf = Assert.IsType<string>(
            body.RootElement.GetProperty("csrfToken").GetString());
        return (cookie, csrf);
    }

    private static Task<HttpResponseMessage> LoginAsync(
        HttpClient client,
        string username,
        string password,
        CancellationToken cancellationToken) =>
        client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { username, password },
            cancellationToken);

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string cookie,
        string? csrfToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrfToken is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrfToken);
        }
        return await client.SendAsync(request, cancellationToken);
    }

    private static string ReadSessionCookie(HttpResponseMessage response)
    {
        string setCookie = Assert.Single(
            response.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("legivum_session=", StringComparison.Ordinal));
        return setCookie.Split(';', 2)[0];
    }

    private static string ReadCookieHeader(HttpResponseMessage response) =>
        string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));

    private static void AssertSessionCookiePolicy(HttpResponseMessage response)
    {
        string setCookie = Assert.Single(
            response.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("legivum_session=", StringComparison.Ordinal));
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string?> AssertUniformUnauthorizedAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        Assert.False(response.Headers.Contains("Set-Cookie"));
        return await AssertProblemAsync(
            response,
            HttpStatusCode.Unauthorized,
            "legivum.identity.unauthorized",
            cancellationToken);
    }

    private static async Task<string?> AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode,
        CancellationToken cancellationToken)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(expectedCode, body.RootElement.GetProperty("code").GetString());
        string serialized = body.RootElement.GetRawText();
        Assert.DoesNotContain(Password, serialized, StringComparison.Ordinal);
        Assert.False(body.RootElement.TryGetProperty("username", out _));
        return body.RootElement.GetProperty("title").GetString();
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));

    private static async Task ReplaceWithLegacyPasswordHashAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        var hasher = new PasswordHasher<object>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
            IterationCount = 100_000,
        }));
        string legacyHash = hasher.HashPassword(new object(), Password);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE identity.local_credentials SET password_hash = @hash, updated_at = NOW()",
            connection);
        command.Parameters.AddWithValue("hash", legacyHash);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task AssertCurrentHashPolicyAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT password_hash FROM identity.local_credentials",
            connection);
        string passwordHash = Assert.IsType<string>(
            await command.ExecuteScalarAsync(cancellationToken));
        byte[] payload = Convert.FromBase64String(passwordHash);
        Assert.Equal(220_000u, BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(5, 4)));
    }

    private static async Task ExpireActiveSessionAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            UPDATE identity.web_sessions
            SET idle_expires_at = created_at + INTERVAL '1 microsecond'
            WHERE revoked_at IS NULL;
            """,
            connection);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }
}
