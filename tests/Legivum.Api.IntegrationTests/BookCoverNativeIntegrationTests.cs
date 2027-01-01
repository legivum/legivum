using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using SkiaSharp;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class BookCoverIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeCover_UsesRealPkceBearerAndRejectsMissingScopeOrRevokedGrant()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
            AllowAutoRedirect = false,
        });
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid entryId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        string path = $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}/cover";
        TokenResponse native = await IssueCoverTokenAsync(client, cookie, NativeOAuthFlow.Scope, timeout.Token);
        using (HttpRequestMessage request = NativeOAuthFlow.BearerRequest(HttpMethod.Put,
                   path + "?expectedRevision=0", native.AccessToken))
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
            request.Content = new ByteArrayContent(CreatePng(SKColors.Red));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertPrivateHeaders(response);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }
        using (HttpRequestMessage request = NativeOAuthFlow.BearerRequest(HttpMethod.Get,
                   path + "/content", native.AccessToken))
        {
            request.Headers.TryAddWithoutValidation("Origin", "https://localhost");
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertPrivateHeaders(response);
            Assert.Equal("https://localhost", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            // The app reads the server's time, to mend what a fast clock wrote down.
            Assert.Equal("Date,Location", Assert.Single(response.Headers.GetValues("Access-Control-Expose-Headers")));
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
            byte[] bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            Assert.True(bytes.Length > 2);
            Assert.Equal(0xff, bytes[0]);
            Assert.Equal(0xd8, bytes[1]);
        }
        await SetRoleAsync(libraryId, accountId, "Viewer", timeout.Token);
        using (HttpRequestMessage request = NativeOAuthFlow.BearerRequest(HttpMethod.Get, path, native.AccessToken))
        using (HttpResponseMessage response = await client.SendAsync(request, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument body = await ReadJsonAsync(response, timeout.Token);
            Assert.True(body.RootElement.GetProperty("present").GetBoolean());
            Assert.False(body.RootElement.GetProperty("canEdit").GetBoolean());
        }
        using (HttpRequestMessage request = NativeOAuthFlow.BearerRequest(HttpMethod.Delete,
                   path + "?expectedRevision=1", native.AccessToken))
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            await AssertProblemAsync(response, HttpStatusCode.Forbidden, "legivum.media.cover_edit_forbidden", timeout.Token);
        }
        TokenResponse noApiScope = await IssueCoverTokenAsync(client, cookie, "offline_access", timeout.Token);
        foreach (string token in new[] { noApiScope.AccessToken, "invalid-bearer" })
        {
            using HttpRequestMessage request = NativeOAuthFlow.BearerRequest(HttpMethod.Get, path + "/content", token);
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "legivum.media.cover_unauthorized", timeout.Token);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }
        using (HttpRequestMessage revoke = NativeOAuthFlow.Revocation(native.RefreshToken))
        using (HttpResponseMessage response = await client.SendAsync(revoke, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using HttpRequestMessage revoked = NativeOAuthFlow.BearerRequest(HttpMethod.Get, path + "/content", native.AccessToken);
        revoked.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage rejected = await client.SendAsync(revoked, timeout.Token);
        await AssertProblemAsync(rejected, HttpStatusCode.Unauthorized, "legivum.media.cover_unauthorized", timeout.Token);
    }

    private static async Task<TokenResponse> IssueCoverTokenAsync(HttpClient client, string cookie,
        string scope, CancellationToken cancellationToken)
    {
        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        const string state = "cover-pkce";
        using var authorize = new HttpRequestMessage(HttpMethod.Get, NativeOAuthFlow.AuthorizationRequest(
            NativeOAuthFlow.CreateCodeChallenge(verifier), state, scope: scope));
        authorize.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage authorized = await client.SendAsync(authorize, cancellationToken);
        Assert.Equal(HttpStatusCode.Found, authorized.StatusCode);
        string code = NativeOAuthFlow.ReadAuthorizationCode(authorized, state);
        using HttpRequestMessage exchange = NativeOAuthFlow.AuthorizationCodeExchange(code, verifier);
        using HttpResponseMessage exchanged = await client.SendAsync(exchange, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, exchanged.StatusCode);
        return await NativeOAuthFlow.ReadTokenResponseAsync(exchanged, cancellationToken);
    }
}
