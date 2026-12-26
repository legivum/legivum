using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Legivum.Modules.IdentityAccess.Features.NativeAuthorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class NativeOAuthIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private const string Password = "correct horse battery staple 2026";
    private const string CapacitorOrigin = "https://localhost";

    // Sign-in is rate limited per subject, and the fixture is shared by the
    // whole class, so the tests share one browser session instead of logging in
    // once per test. The cookie regression test opens its own session because
    // it ends with a logout.
    private static readonly SemaphoreSlim SharedSessionGate = new(1, 1);
    private static string? sharedSessionCookie;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CurrentAccount_WithNativeBearer_ReturnsAccountWithoutBrowserCredentials()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);
        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string code = await AuthorizeAsync(client, cookie, verifier, "native-me", timeout.Token);
        TokenResponse tokens = await ExchangeAsync(client, code, verifier, timeout.Token);

        using HttpRequestMessage me = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get, "/api/v1/auth/me", tokens.AccessToken);
        using HttpResponseMessage response = await client.SendAsync(me, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.True(response.Headers.CacheControl?.NoStore);
        using JsonDocument body = Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(timeout.Token));
        Assert.NotEqual(Guid.Empty, body.RootElement.GetProperty("accountId").GetGuid());
        Assert.Equal("FirstAdmin", body.RootElement.GetProperty("username").GetString());
        Assert.True(body.RootElement.GetProperty("isInstanceAdmin").GetBoolean());
        Assert.Equal(string.Empty, body.RootElement.GetProperty("csrfToken").GetString());

        using HttpRequestMessage revoke = NativeOAuthFlow.Revocation(tokens.RefreshToken);
        using HttpResponseMessage revoked = await client.SendAsync(revoke, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        using HttpRequestMessage afterRevocation = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get, "/api/v1/auth/me", tokens.AccessToken);
        afterRevocation.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage rejected = await client.SendAsync(afterRevocation, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        Assert.False(rejected.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CurrentAccount_WithInvalidBearer_DoesNotFallBackToValidBrowserCookie()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);
        using HttpRequestMessage me = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get, "/api/v1/auth/me", "invalid-bearer");
        me.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage response = await client.SendAsync(me, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeAuthorizationCodeFlow_WithExactPublicClientAndPkce_IssuesRollingTokensThatAuthorizeTheApi()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);

        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string code = await AuthorizeAsync(client, cookie, verifier, "state-1", timeout.Token);

        // The public client presents no secret at all: PKCE is the only proof.
        using HttpRequestMessage exchange =
            NativeOAuthFlow.AuthorizationCodeExchange(code, verifier);
        using HttpResponseMessage exchanged = await client.SendAsync(exchange, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, exchanged.StatusCode);
        TokenResponse tokens = await NativeOAuthFlow.ReadTokenResponseAsync(
            exchanged,
            timeout.Token);
        Assert.Equal("Bearer", tokens.TokenType);
        Assert.InRange(tokens.ExpiresIn, 1, 900);

        // The bearer identity reaches the very same protected API surface the
        // browser cookie reaches, without an antiforgery token.
        using HttpRequestMessage listing = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get,
            "/api/v1/libraries",
            tokens.AccessToken);
        using HttpResponseMessage listed = await client.SendAsync(listing, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);

        using HttpRequestMessage creation = NativeOAuthFlow.BearerRequest(
            HttpMethod.Post,
            "/api/v1/libraries",
            tokens.AccessToken);
        creation.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString());
        creation.Content = JsonContent.Create(new { name = "Native Shelf", description = (string?)null });
        using HttpResponseMessage created = await client.SendAsync(creation, timeout.Token);
        Assert.True(
            created.StatusCode == HttpStatusCode.Created,
            $"Bearer write failed with {created.StatusCode}: " +
                await created.Content.ReadAsStringAsync(timeout.Token));

        // Rolling refresh: the refresh token is replaced on every use.
        using HttpRequestMessage refresh =
            NativeOAuthFlow.RefreshTokenExchange(tokens.RefreshToken);
        using HttpResponseMessage refreshed = await client.SendAsync(refresh, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        TokenResponse rotated = await NativeOAuthFlow.ReadTokenResponseAsync(
            refreshed,
            timeout.Token);
        Assert.NotEqual(tokens.RefreshToken, rotated.RefreshToken);
        Assert.NotEqual(tokens.AccessToken, rotated.AccessToken);

        using HttpRequestMessage afterRotation = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get,
            "/api/v1/libraries",
            rotated.AccessToken);
        using HttpResponseMessage afterRotationResponse =
            await client.SendAsync(afterRotation, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, afterRotationResponse.StatusCode);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeAuthorizationRequest_OutsideTheClientAllowlist_IsRejected()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);
        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string challenge = NativeOAuthFlow.CreateCodeChallenge(verifier);

        // PKCE is mandatory and only S256 is accepted.
        await AssertAuthorizationRejectedAsync(
            client,
            cookie,
            NativeOAuthFlow.AuthorizationRequest(
                challenge,
                "state-missing-pkce",
                codeChallengeMethod: null),
            because: "a plain code challenge method must be refused",
            timeout.Token);
        await AssertAuthorizationRejectedAsync(
            client,
            cookie,
            NativeOAuthFlow.AuthorizationRequest(
                challenge,
                "state-plain-pkce",
                codeChallengeMethod: "plain"),
            because: "the plain PKCE transform must be refused",
            timeout.Token);
        await AssertAuthorizationRejectedAsync(
            client,
            cookie,
            $"{NativeOAuthFlow.AuthorizationEndpoint}?client_id={NativeOAuthFlow.ClientId}" +
                $"&redirect_uri={Uri.EscapeDataString(NativeOAuthFlow.RedirectUri)}" +
                "&response_type=code&scope=legivum.api&state=state-no-pkce",
            because: "an authorization request without PKCE must be refused",
            timeout.Token);

        // Redirect URIs are matched exactly.
        foreach (string redirectUri in new[]
        {
            "io.github.legivum.mobile:/oauth2redirect/",
            "io.github.legivum.mobile:/oauth2redirect2",
            "io.github.legivum.mobile://oauth2redirect",
            "https://attacker.example/oauth2redirect",
            "IO.GITHUB.LEGIVUM.MOBILE:/oauth2redirect",
        })
        {
            await AssertAuthorizationRejectedAsync(
                client,
                cookie,
                NativeOAuthFlow.AuthorizationRequest(
                    challenge,
                    "state-redirect",
                    redirectUri: redirectUri),
                because: $"the redirect URI {redirectUri} is not an exact allowlist match",
                timeout.Token);
        }

        // Only the authorization code response type is permitted.
        foreach (string responseType in new[] { "token", "id_token", "code token", "code id_token" })
        {
            await AssertAuthorizationRejectedAsync(
                client,
                cookie,
                NativeOAuthFlow.AuthorizationRequest(
                    challenge,
                    "state-response-type",
                    responseType: responseType),
                because: $"the response type {responseType} is not permitted",
                timeout.Token);
        }

        // Only the narrow API scope is permitted; identity scopes stay closed.
        foreach (string scope in new[] { "openid", "profile", "email", "legivum.api openid", "legivum.admin" })
        {
            await AssertAuthorizationRejectedAsync(
                client,
                cookie,
                NativeOAuthFlow.AuthorizationRequest(
                    challenge,
                    "state-scope",
                    scope: scope),
                because: $"the scope {scope} is not permitted",
                timeout.Token);
        }

        // Unknown clients are refused outright.
        await AssertAuthorizationRejectedAsync(
            client,
            cookie,
            NativeOAuthFlow.AuthorizationRequest(
                challenge,
                "state-client",
                clientId: "legivum-attacker"),
            because: "an unregistered client must be refused",
            timeout.Token);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeAuthorizationCode_IsSingleUseAndBoundToItsVerifier()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);

        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string code = await AuthorizeAsync(client, cookie, verifier, "state-verifier", timeout.Token);

        using HttpRequestMessage wrongVerifier = NativeOAuthFlow.AuthorizationCodeExchange(
            code,
            NativeOAuthFlow.CreateCodeVerifier());
        using HttpResponseMessage wrongVerifierResponse =
            await client.SendAsync(wrongVerifier, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, wrongVerifierResponse.StatusCode);
        Assert.Equal(
            "invalid_grant",
            await NativeOAuthFlow.ReadTokenErrorAsync(wrongVerifierResponse, timeout.Token));

        using HttpRequestMessage wrongRedirect = NativeOAuthFlow.AuthorizationCodeExchange(
            code,
            verifier,
            redirectUri: "io.github.legivum.mobile:/oauth2redirect-other");
        using HttpResponseMessage wrongRedirectResponse =
            await client.SendAsync(wrongRedirect, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, wrongRedirectResponse.StatusCode);

        using HttpRequestMessage missingVerifier = NativeOAuthFlow.TokenRequest(
        [
            new("grant_type", "authorization_code"),
            new("client_id", NativeOAuthFlow.ClientId),
            new("redirect_uri", NativeOAuthFlow.RedirectUri),
            new("code", code),
        ]);
        using HttpResponseMessage missingVerifierResponse =
            await client.SendAsync(missingVerifier, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, missingVerifierResponse.StatusCode);

        // The correct verifier still works after the failed attempts, and then
        // the code is spent forever.
        using HttpRequestMessage firstUse =
            NativeOAuthFlow.AuthorizationCodeExchange(code, verifier);
        using HttpResponseMessage firstUseResponse = await client.SendAsync(firstUse, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, firstUseResponse.StatusCode);

        using HttpRequestMessage secondUse =
            NativeOAuthFlow.AuthorizationCodeExchange(code, verifier);
        using HttpResponseMessage secondUseResponse = await client.SendAsync(secondUse, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, secondUseResponse.StatusCode);
        Assert.Equal(
            "invalid_grant",
            await NativeOAuthFlow.ReadTokenErrorAsync(secondUseResponse, timeout.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeAuthorizationCode_WhenExchangedConcurrently_SucceedsExactlyOnce()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);

        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string code = await AuthorizeAsync(client, cookie, verifier, "state-race", timeout.Token);

        using var gate = new Barrier(4);
        HttpResponseMessage[] responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(async _ =>
            {
                using HttpRequestMessage request =
                    NativeOAuthFlow.AuthorizationCodeExchange(code, verifier);
                await Task.Yield();
                gate.SignalAndWait(timeout.Token);
                return await client.SendAsync(request, timeout.Token);
            }));

        try
        {
            Assert.Equal(
                1,
                responses.Count(response => response.StatusCode == HttpStatusCode.OK));
            Assert.All(
                responses.Where(response => response.StatusCode != HttpStatusCode.OK),
                response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        }
        finally
        {
            foreach (HttpResponseMessage response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeRefreshToken_WhenReplayed_RevokesTheWholeGrantFamily()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);

        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string code = await AuthorizeAsync(client, cookie, verifier, "state-reuse", timeout.Token);
        TokenResponse initial = await ExchangeAsync(client, code, verifier, timeout.Token);
        Guid nativeSessionId = await FindLatestNativeSessionIdAsync(
            factory.ConnectionString,
            timeout.Token);

        using HttpRequestMessage rotate = NativeOAuthFlow.RefreshTokenExchange(initial.RefreshToken);
        using HttpResponseMessage rotateResponse = await client.SendAsync(rotate, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, rotateResponse.StatusCode);
        TokenResponse rotated = await NativeOAuthFlow.ReadTokenResponseAsync(
            rotateResponse,
            timeout.Token);

        // Replaying the already-rotated refresh token is a compromise signal.
        using HttpRequestMessage replay = NativeOAuthFlow.RefreshTokenExchange(initial.RefreshToken);
        using HttpResponseMessage replayResponse = await client.SendAsync(replay, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, replayResponse.StatusCode);
        Assert.Equal(
            "invalid_grant",
            await NativeOAuthFlow.ReadTokenErrorAsync(replayResponse, timeout.Token));

        Assert.True(await IsNativeSessionRevokedAsync(
            factory.ConnectionString,
            nativeSessionId,
            timeout.Token));
        Assert.Equal(
            1,
            await CountAuditEventsAsync(
                factory.ConnectionString,
                nativeSessionId,
                "OAuthTokenReuseDetected",
                "RefreshTokenReuseDetected",
                timeout.Token));

        // The whole family dies: the legitimate rotated refresh token is dead,
        // and so is every access token issued under the same authorization.
        using HttpRequestMessage afterReuse = NativeOAuthFlow.RefreshTokenExchange(rotated.RefreshToken);
        using HttpResponseMessage afterReuseResponse = await client.SendAsync(afterReuse, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, afterReuseResponse.StatusCode);

        using HttpRequestMessage bearer = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get,
            "/api/v1/libraries",
            rotated.AccessToken);
        using HttpResponseMessage bearerResponse = await client.SendAsync(bearer, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, bearerResponse.StatusCode);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeTokens_WhenAccountIsDisabled_AreRejectedImmediately()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);
        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string code = await AuthorizeAsync(
            client,
            cookie,
            verifier,
            "state-disabled",
            timeout.Token);
        TokenResponse tokens = await ExchangeAsync(client, code, verifier, timeout.Token);

        await SetFirstAdministratorStatusAsync(
            factory.ConnectionString,
            "Disabled",
            timeout.Token);
        try
        {
            using HttpRequestMessage bearer = NativeOAuthFlow.BearerRequest(
                HttpMethod.Get,
                "/api/v1/libraries",
                tokens.AccessToken);
            using HttpResponseMessage bearerResponse = await client.SendAsync(bearer, timeout.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, bearerResponse.StatusCode);

            using HttpRequestMessage refresh =
                NativeOAuthFlow.RefreshTokenExchange(tokens.RefreshToken);
            using HttpResponseMessage refreshResponse = await client.SendAsync(refresh, timeout.Token);
            Assert.Equal(HttpStatusCode.BadRequest, refreshResponse.StatusCode);
            Assert.Equal(
                "invalid_grant",
                await NativeOAuthFlow.ReadTokenErrorAsync(refreshResponse, timeout.Token));
        }
        finally
        {
            await SetFirstAdministratorStatusAsync(
                factory.ConnectionString,
                "Active",
                CancellationToken.None);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeRevocation_UnknownAndAccessTokens_FollowRfc7009AndEndTheDeviceSession()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();

        using (HttpRequestMessage unknown = NativeOAuthFlow.Revocation("not-a-real-token"))
        using (HttpResponseMessage unknownResponse = await client.SendAsync(unknown, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, unknownResponse.StatusCode);
        }

        string cookie = await SharedSessionAsync(client, timeout.Token);
        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string code = await AuthorizeAsync(
            client,
            cookie,
            verifier,
            "state-revoke-access",
            timeout.Token);
        TokenResponse tokens = await ExchangeAsync(client, code, verifier, timeout.Token);
        Guid nativeSessionId = await FindLatestNativeSessionIdAsync(
            factory.ConnectionString,
            timeout.Token);

        using HttpRequestMessage revoke = NativeOAuthFlow.Revocation(
            tokens.AccessToken,
            "access_token");
        using HttpResponseMessage revoked = await client.SendAsync(revoke, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.True(await IsNativeSessionRevokedAsync(
            factory.ConnectionString,
            nativeSessionId,
            timeout.Token));
        Assert.Equal(
            1,
            await CountAuditEventsAsync(
                factory.ConnectionString,
                nativeSessionId,
                "OAuthTokenRevoked",
                "ClientRequested",
                timeout.Token));

        using HttpRequestMessage bearer = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get,
            "/api/v1/libraries",
            tokens.AccessToken);
        using HttpResponseMessage bearerResponse = await client.SendAsync(bearer, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, bearerResponse.StatusCode);

        using HttpRequestMessage refresh =
            NativeOAuthFlow.RefreshTokenExchange(tokens.RefreshToken);
        using HttpResponseMessage refreshResponse = await client.SendAsync(refresh, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, refreshResponse.StatusCode);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeTokens_WhenRevokedOrExpired_AreRejected()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);

        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string code = await AuthorizeAsync(client, cookie, verifier, "state-revoke", timeout.Token);
        TokenResponse tokens = await ExchangeAsync(client, code, verifier, timeout.Token);

        using HttpRequestMessage revoke = NativeOAuthFlow.Revocation(tokens.RefreshToken);
        using HttpResponseMessage revoked = await client.SendAsync(revoke, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);

        using HttpRequestMessage afterRevocation =
            NativeOAuthFlow.RefreshTokenExchange(tokens.RefreshToken);
        using HttpResponseMessage afterRevocationResponse =
            await client.SendAsync(afterRevocation, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, afterRevocationResponse.StatusCode);

        using HttpRequestMessage revokedBearer = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get,
            "/api/v1/libraries",
            tokens.AccessToken);
        using HttpResponseMessage revokedBearerResponse =
            await client.SendAsync(revokedBearer, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedBearerResponse.StatusCode);

        // A second grant, expired directly in storage, must also be refused.
        string secondVerifier = NativeOAuthFlow.CreateCodeVerifier();
        string secondCode = await AuthorizeAsync(
            client,
            cookie,
            secondVerifier,
            "state-expire",
            timeout.Token);
        TokenResponse expiring = await ExchangeAsync(
            client,
            secondCode,
            secondVerifier,
            timeout.Token);
        await ExpireIssuedTokensAsync(factory.ConnectionString, timeout.Token);

        using HttpRequestMessage expiredBearer = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get,
            "/api/v1/libraries",
            expiring.AccessToken);
        using HttpResponseMessage expiredBearerResponse =
            await client.SendAsync(expiredBearer, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredBearerResponse.StatusCode);

        using HttpRequestMessage expiredRefresh =
            NativeOAuthFlow.RefreshTokenExchange(expiring.RefreshToken);
        using HttpResponseMessage expiredRefreshResponse =
            await client.SendAsync(expiredRefresh, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, expiredRefreshResponse.StatusCode);

        // A syntactically valid but forged bearer token is refused too.
        using HttpRequestMessage forged = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get,
            "/api/v1/libraries",
            "not-a-real-token");
        using HttpResponseMessage forgedResponse = await client.SendAsync(forged, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, forgedResponse.StatusCode);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeTokenGrants_OutsideTheAllowlist_AreRejected()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        await SharedSessionAsync(client, timeout.Token);

        using HttpRequestMessage password = NativeOAuthFlow.TokenRequest(
        [
            new("grant_type", "password"),
            new("client_id", NativeOAuthFlow.ClientId),
            new("username", "FirstAdmin"),
            new("password", Password),
            new("scope", NativeOAuthFlow.Scope),
        ]);
        using HttpResponseMessage passwordResponse = await client.SendAsync(password, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, passwordResponse.StatusCode);
        string passwordBody = await passwordResponse.Content.ReadAsStringAsync(timeout.Token);
        Assert.DoesNotContain(Password, passwordBody, StringComparison.Ordinal);

        using HttpRequestMessage clientCredentials = NativeOAuthFlow.TokenRequest(
        [
            new("grant_type", "client_credentials"),
            new("client_id", NativeOAuthFlow.ClientId),
            new("scope", NativeOAuthFlow.Scope),
        ]);
        using HttpResponseMessage clientCredentialsResponse =
            await client.SendAsync(clientCredentials, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, clientCredentialsResponse.StatusCode);

        using HttpRequestMessage deviceCode = NativeOAuthFlow.TokenRequest(
        [
            new("grant_type", "urn:ietf:params:oauth:grant-type:device_code"),
            new("client_id", NativeOAuthFlow.ClientId),
            new("device_code", "anything"),
        ]);
        using HttpResponseMessage deviceCodeResponse =
            await client.SendAsync(deviceCode, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, deviceCodeResponse.StatusCode);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeTokenEndpoint_RateLimitsTheTransportPeerAndIgnoresSpoofedForwardingHeaders()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using WebApplicationFactory<Program> isolatedFactory =
            factory.WithWebHostBuilder(static _ => { });
        using HttpClient client = isolatedFactory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                HandleCookies = false,
                AllowAutoRedirect = false,
            });

        for (var attempt = 0; attempt < NativeTokenRateLimitPolicy.PermitLimit; attempt++)
        {
            using HttpRequestMessage request =
                NativeOAuthFlow.RefreshTokenExchange($"invalid-{attempt}");
            request.Headers.TryAddWithoutValidation(
                "X-Forwarded-For",
                $"198.51.100.{attempt + 1}");
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using HttpRequestMessage limited =
            NativeOAuthFlow.RefreshTokenExchange("invalid-limited");
        limited.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.250");
        using HttpResponseMessage limitedResponse = await client.SendAsync(limited, timeout.Token);
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedResponse.StatusCode);
        Assert.True(limitedResponse.Headers.CacheControl?.NoStore);
        Assert.Equal(TimeSpan.FromSeconds(60), limitedResponse.Headers.RetryAfter?.Delta);
    }

    // Behind a tunnel or a reverse proxy a stranger and the reader's own phone
    // come from the same address.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeTokenEndpoint_FloodOfInventedCredentials_LeavesRoomForRealOnes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using WebApplicationFactory<Program> isolatedFactory =
            factory.WithWebHostBuilder(static _ => { });
        using HttpClient client = isolatedFactory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                HandleCookies = false,
                AllowAutoRedirect = false,
            });
        string cookie = await SignInAsync(client, timeout.Token);
        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        string code = await AuthorizeAsync(client, cookie, verifier, "state-flood", timeout.Token);

        string invented = NativeOAuthFlow.Base64UrlEncode(RandomNumberGenerator.GetBytes(300));
        HttpStatusCode last = HttpStatusCode.OK;
        for (var attempt = 0; attempt <= NativeTokenRateLimitPolicy.PermitLimit; attempt++)
        {
            using HttpRequestMessage request = attempt % 2 == 0
                ? NativeOAuthFlow.RefreshTokenExchange(invented + attempt)
                : NativeOAuthFlow.AuthorizationCodeExchange(invented + attempt, verifier);
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            last = response.StatusCode;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, last);

        TokenResponse tokens = await ExchangeAsync(client, code, verifier, timeout.Token);
        using HttpRequestMessage refresh = NativeOAuthFlow.RefreshTokenExchange(tokens.RefreshToken);
        using HttpResponseMessage refreshed = await client.SendAsync(refresh, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);

        // A real token that is used up has a limit too, and is refused before it.
        for (var attempt = 1; attempt <= NativeTokenRateLimitPolicy.PermitLimit; attempt++)
        {
            using HttpRequestMessage replay = NativeOAuthFlow.RefreshTokenExchange(tokens.RefreshToken);
            using HttpResponseMessage response = await client.SendAsync(replay, timeout.Token);
            Assert.Equal(
                attempt < NativeTokenRateLimitPolicy.PermitLimit
                    ? HttpStatusCode.BadRequest
                    : HttpStatusCode.TooManyRequests,
                response.StatusCode);
        }

        // Another spelling of it is no other token: the shared room is used up.
        foreach (string spelling in new[] { " ", "=", "\t " })
        {
            using HttpRequestMessage respelled =
                NativeOAuthFlow.RefreshTokenExchange(tokens.RefreshToken + spelling);
            using HttpResponseMessage response = await client.SendAsync(respelled, timeout.Token);
            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeApiCors_AllowsOnlyTheExactCapacitorOriginWithoutCredentials()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();

        using HttpResponseMessage allowed = await PreflightAsync(
            client,
            "/api/v1/libraries",
            CapacitorOrigin,
            timeout.Token);
        Assert.Equal(
            CapacitorOrigin,
            Assert.Single(allowed.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.False(allowed.Headers.Contains("Access-Control-Allow-Credentials"));
        Assert.Contains(
            "Authorization",
            string.Join(',', allowed.Headers.GetValues("Access-Control-Allow-Headers")),
            StringComparison.OrdinalIgnoreCase);

        foreach (string origin in new[]
        {
            "http://localhost",
            "https://localhost:8100",
            "https://localhost.attacker.example",
            "https://attacker.example",
            "null",
            "*",
        })
        {
            using HttpResponseMessage rejected = await PreflightAsync(
                client,
                "/api/v1/libraries",
                origin,
                timeout.Token);
            Assert.False(
                rejected.Headers.Contains("Access-Control-Allow-Origin"),
                $"The origin {origin} must not be granted cross-origin access.");
        }

        // The OAuth protocol endpoints are driven by the native AppAuth client,
        // never by browser script, so they carry no cross-origin grant at all.
        using HttpResponseMessage tokenPreflight = await PreflightAsync(
            client,
            NativeOAuthFlow.TokenEndpoint,
            CapacitorOrigin,
            timeout.Token);
        Assert.False(tokenPreflight.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task BrowserCookieAuthentication_IsUnchangedByTheNativeAuthorizationServer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SignInAsync(client, timeout.Token);
        string csrf = await ReadCsrfTokenAsync(client, cookie, timeout.Token);

        using HttpRequestMessage me = new(HttpMethod.Get, "/api/v1/auth/me");
        me.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage meResponse = await client.SendAsync(me, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);

        // Cookie-authenticated writes still require the antiforgery token.
        using HttpRequestMessage withoutCsrf = new(HttpMethod.Post, "/api/v1/libraries");
        withoutCsrf.Headers.TryAddWithoutValidation("Cookie", cookie);
        withoutCsrf.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString());
        withoutCsrf.Content = JsonContent.Create(new { name = "No CSRF", description = (string?)null });
        using HttpResponseMessage withoutCsrfResponse =
            await client.SendAsync(withoutCsrf, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, withoutCsrfResponse.StatusCode);

        using HttpRequestMessage withCsrf = new(HttpMethod.Post, "/api/v1/libraries");
        withCsrf.Headers.TryAddWithoutValidation("Cookie", cookie);
        withCsrf.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        withCsrf.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString());
        withCsrf.Content = JsonContent.Create(new { name = "With CSRF", description = (string?)null });
        using HttpResponseMessage withCsrfResponse = await client.SendAsync(withCsrf, timeout.Token);
        Assert.Equal(HttpStatusCode.Created, withCsrfResponse.StatusCode);

        // Logout still works and still ends the browser session.
        using HttpRequestMessage logout = new(HttpMethod.Post, "/api/v1/auth/logout");
        logout.Headers.TryAddWithoutValidation("Cookie", cookie);
        logout.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        using HttpResponseMessage logoutResponse = await client.SendAsync(logout, timeout.Token);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);

        using HttpRequestMessage afterLogout = new(HttpMethod.Get, "/api/v1/auth/me");
        afterLogout.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage afterLogoutResponse =
            await client.SendAsync(afterLogout, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogoutResponse.StatusCode);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeAuthorizationServer_NeverEchoesSecretMaterial()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = CreateClient();
        string cookie = await SharedSessionAsync(client, timeout.Token);

        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        factory.CapturedLogs.Clear();
        string code = await AuthorizeAsync(client, cookie, verifier, "state-secret", timeout.Token);
        TokenResponse tokens = await ExchangeAsync(client, code, verifier, timeout.Token);

        using HttpRequestMessage wrongVerifier =
            NativeOAuthFlow.AuthorizationCodeExchange(code, NativeOAuthFlow.CreateCodeVerifier());
        using HttpResponseMessage wrongVerifierResponse =
            await client.SendAsync(wrongVerifier, timeout.Token);
        string errorBody = await wrongVerifierResponse.Content.ReadAsStringAsync(timeout.Token);

        string[] secrets =
        [
            verifier,
            code,
            tokens.AccessToken,
            tokens.RefreshToken,
            Password,
        ];
        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(secret, errorBody, StringComparison.Ordinal);
        }

        string logs = string.Join('\n', factory.CapturedLogs.Snapshot());
        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(secret, logs, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("code_verifier", logs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("code_challenge", logs, StringComparison.OrdinalIgnoreCase);

        // Audit records describe the event without carrying the credential.
        await AssertAuditEventsCarryNoSecretAsync(factory.ConnectionString, secrets, timeout.Token);
    }

    private HttpClient CreateClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
            AllowAutoRedirect = false,
        });

    private static async Task<string> AuthorizeAsync(
        HttpClient client,
        string cookie,
        string codeVerifier,
        string state,
        CancellationToken cancellationToken)
    {
        string uri = NativeOAuthFlow.AuthorizationRequest(
            NativeOAuthFlow.CreateCodeChallenge(codeVerifier),
            state);
        using HttpRequestMessage request = new(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        return NativeOAuthFlow.ReadAuthorizationCode(response, state);
    }

    private static async Task<TokenResponse> ExchangeAsync(
        HttpClient client,
        string code,
        string codeVerifier,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request =
            NativeOAuthFlow.AuthorizationCodeExchange(code, codeVerifier);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await NativeOAuthFlow.ReadTokenResponseAsync(response, cancellationToken);
    }

    private static async Task AssertAuthorizationRejectedAsync(
        HttpClient client,
        string cookie,
        string uri,
        string because,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Found)
        {
            string? location = response.Headers.Location?.OriginalString;
            Assert.True(
                location is not null &&
                    !location.Contains("code=", StringComparison.Ordinal),
                $"An authorization code was issued although {because}.");
        }

        string error = await NativeOAuthFlow.ReadAuthorizationErrorAsync(
            response,
            cancellationToken);
        Assert.True(
            error is "invalid_request" or "invalid_client" or "unauthorized_client" or
                "invalid_scope" or "unsupported_response_type" or "access_denied",
            $"Expected an OAuth error because {because}, received '{error}'.");
    }

    private static Task<HttpResponseMessage> PreflightAsync(
        HttpClient client,
        string path,
        string origin,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.TryAddWithoutValidation("Origin", origin);
        request.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        request.Headers.TryAddWithoutValidation(
            "Access-Control-Request-Headers",
            "authorization,content-type");
        return client.SendAsync(request, cancellationToken);
    }

    private async Task<string> SharedSessionAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        await SharedSessionGate.WaitAsync(cancellationToken);
        try
        {
            sharedSessionCookie ??= await SignInAsync(client, cancellationToken);
            return sharedSessionCookie;
        }
        finally
        {
            SharedSessionGate.Release();
        }
    }

    // The fixture is shared by every test in this class, so first administrator
    // setup runs at most once; later tests sign in with the same account.
    private async Task<string> SignInAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage status = await client.GetAsync(
            "/api/v1/setup/status",
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        using JsonDocument statusBody = Assert.IsType<JsonDocument>(
            await status.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));

        if (statusBody.RootElement.GetProperty("setupRequired").GetBoolean())
        {
            string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
            using HttpResponseMessage completed = await client.PostAsJsonAsync(
                "/api/v1/setup/complete",
                new { credential, username = "FirstAdmin", password = Password },
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
            return ReadCookieHeader(completed);
        }

        using HttpResponseMessage login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { username = "FirstAdmin", password = Password },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return ReadCookieHeader(login);
    }

    private static string ReadCookieHeader(HttpResponseMessage response) =>
        string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]));

    private static async Task<string> ReadCsrfTokenAsync(
        HttpClient client,
        string cookie,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument body = Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));
        return Assert.IsType<string>(body.RootElement.GetProperty("csrfToken").GetString());
    }

    private static async Task ExpireIssuedTokensAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE identity.oauth_tokens
            SET expiration_date = NOW() - INTERVAL '1 hour'
            WHERE status = 'valid';
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        Assert.True(await command.ExecuteNonQueryAsync(cancellationToken) > 0);
    }

    private static async Task<Guid> FindLatestNativeSessionIdAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id
            FROM identity.web_sessions
            WHERE token_version = 100
            ORDER BY created_at DESC, id DESC
            LIMIT 1;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return Assert.IsType<Guid>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<bool> IsNativeSessionRevokedAsync(
        string connectionString,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT revoked_at IS NOT NULL
            FROM identity.web_sessions
            WHERE id = @session_id;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("session_id", sessionId);
        return Assert.IsType<bool>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<int> CountAuditEventsAsync(
        string connectionString,
        Guid sessionId,
        string eventName,
        string reason,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT COUNT(*)::int
            FROM identity.security_audit_events
            WHERE session_id = @session_id
              AND event = @event
              AND reason = @reason;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("session_id", sessionId);
        command.Parameters.AddWithValue("event", eventName);
        command.Parameters.AddWithValue("reason", reason);
        return Assert.IsType<int>(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task SetFirstAdministratorStatusAsync(
        string connectionString,
        string status,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE identity.accounts
            SET status = @status,
                updated_at = NOW()
            WHERE normalized_username = 'FIRSTADMIN';
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("status", status);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task AssertAuditEventsCarryNoSecretAsync(
        string connectionString,
        IEnumerable<string> secrets,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT event, outcome, reason, COALESCE(authorization_summary, '')
            FROM identity.security_audit_events;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(string.Join(
                '|',
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3)));
        }

        Assert.NotEmpty(rows);
        string serialized = string.Join('\n', rows);
        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(secret, serialized, StringComparison.Ordinal);
        }
    }
}
