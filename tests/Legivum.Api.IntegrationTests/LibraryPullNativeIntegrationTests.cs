using System.Net;
using System.Text.Json;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class LibraryPullIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task NativeBearer_UsesRealPkceAndRejectsWrongScopeAndRevocationEvenWithCookie()
    {
        using HttpClient client = Client();
        (Guid account, string cookie) = await SetupAsync(client);
        await SeedLibraryAsync(account);
        TokenResponse native = await IssueNativeTokenAsync(client, cookie, NativeOAuthFlow.Scope);
        using (HttpRequestMessage request = NativeOAuthFlow.BearerRequest(HttpMethod.Get, "/api/v1/sync/libraries", native.AccessToken))
        using (HttpResponseMessage response = await client.SendAsync(request, CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            using JsonDocument body = await ReadJsonAsync(response);
            Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
        }
        TokenResponse wrongScope = await IssueNativeTokenAsync(client, cookie, "offline_access");
        foreach (string token in new[] { wrongScope.AccessToken, "invalid-bearer" })
        {
            using HttpRequestMessage request = NativeOAuthFlow.BearerRequest(HttpMethod.Get, "/api/v1/sync/libraries", token);
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
            using HttpResponseMessage response = await client.SendAsync(request, CancellationToken);
            await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "legivum.identity.unauthorized");
        }
        using (HttpRequestMessage request = NativeOAuthFlow.Revocation(native.RefreshToken))
        using (HttpResponseMessage response = await client.SendAsync(request, CancellationToken))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using HttpRequestMessage revoked = NativeOAuthFlow.BearerRequest(HttpMethod.Get, "/api/v1/sync/libraries", native.AccessToken);
        revoked.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage rejected = await client.SendAsync(revoked, CancellationToken);
        await AssertProblemAsync(rejected, HttpStatusCode.Unauthorized, "legivum.identity.unauthorized");
    }

    private async Task<TokenResponse> IssueNativeTokenAsync(HttpClient client, string cookie, string scope)
    {
        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        const string state = "pull-pkce";
        using var authorize = new HttpRequestMessage(HttpMethod.Get, NativeOAuthFlow.AuthorizationRequest(
            NativeOAuthFlow.CreateCodeChallenge(verifier), state, scope: scope));
        authorize.Headers.TryAddWithoutValidation("Cookie", cookie);
        using HttpResponseMessage authorized = await client.SendAsync(authorize, CancellationToken);
        Assert.Equal(HttpStatusCode.Found, authorized.StatusCode);
        string code = NativeOAuthFlow.ReadAuthorizationCode(authorized, state);
        using HttpRequestMessage exchange = NativeOAuthFlow.AuthorizationCodeExchange(code, verifier);
        using HttpResponseMessage exchanged = await client.SendAsync(exchange, CancellationToken);
        Assert.Equal(HttpStatusCode.OK, exchanged.StatusCode);
        return await NativeOAuthFlow.ReadTokenResponseAsync(exchanged, CancellationToken);
    }
}
