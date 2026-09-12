using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// Test-side OAuth 2.0 client for the native Android public client. It sends raw
// protocol requests on purpose: the server must be proven against the wire
// format described by RFC 6749/7636/7009, not against a shared helper that
// could hide a server defect.
internal static class NativeOAuthFlow
{
    internal const string ClientId = "legivum-android";
    internal const string RedirectUri = "io.github.legivum.mobile:/oauth2redirect";
    internal const string Scope = "legivum.api offline_access";
    internal const string AuthorizationEndpoint = "/connect/authorize";
    internal const string TokenEndpoint = "/connect/token";
    internal const string RevocationEndpoint = "/connect/revoke";

    internal static string CreateCodeVerifier()
    {
        byte[] entropy = RandomNumberGenerator.GetBytes(32);
        return Base64UrlEncode(entropy);
    }

    internal static string CreateCodeChallenge(string codeVerifier) =>
        Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

    internal static string Base64UrlEncode(byte[] value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    internal static string AuthorizationRequest(
        string codeChallenge,
        string state,
        string? clientId = ClientId,
        string? redirectUri = RedirectUri,
        string? scope = Scope,
        string? responseType = "code",
        string? codeChallengeMethod = "S256")
    {
        var query = new List<string>();
        Append(query, "client_id", clientId);
        Append(query, "redirect_uri", redirectUri);
        Append(query, "response_type", responseType);
        Append(query, "scope", scope);
        Append(query, "code_challenge", codeChallenge);
        Append(query, "code_challenge_method", codeChallengeMethod);
        Append(query, "state", state);
        return $"{AuthorizationEndpoint}?{string.Join('&', query)}";

        static void Append(List<string> target, string name, string? value)
        {
            if (value is not null)
            {
                target.Add($"{name}={Uri.EscapeDataString(value)}");
            }
        }
    }

    internal static HttpRequestMessage TokenRequest(
        IEnumerable<KeyValuePair<string, string>> form,
        string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(form),
        };
        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }
        return request;
    }

    internal static HttpRequestMessage AuthorizationCodeExchange(
        string code,
        string codeVerifier,
        string redirectUri = RedirectUri,
        string clientId = ClientId) =>
        TokenRequest(
        [
            new("grant_type", "authorization_code"),
            new("client_id", clientId),
            new("redirect_uri", redirectUri),
            new("code", code),
            new("code_verifier", codeVerifier),
        ]);

    internal static HttpRequestMessage RefreshTokenExchange(
        string refreshToken,
        string clientId = ClientId) =>
        TokenRequest(
        [
            new("grant_type", "refresh_token"),
            new("client_id", clientId),
            new("refresh_token", refreshToken),
        ]);

    internal static HttpRequestMessage Revocation(
        string token,
        string tokenTypeHint = "refresh_token",
        string clientId = ClientId)
    {
        return new HttpRequestMessage(HttpMethod.Post, RevocationEndpoint)
        {
            Content = new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("client_id", clientId),
                new KeyValuePair<string, string>("token", token),
                new KeyValuePair<string, string>("token_type_hint", tokenTypeHint),
            ]),
        };
    }

    internal static HttpRequestMessage BearerRequest(
        HttpMethod method,
        string path,
        string accessToken)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    // The authorization endpoint reports failures either as a direct response
    // (when the client or redirect URI cannot be trusted) or as a redirect that
    // carries the error back to the client. Both shapes must be inspectable.
    internal static async Task<string> ReadAuthorizationErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.Headers.Location is { } location)
        {
            string query = location.IsAbsoluteUri ? location.Query : location.OriginalString;
            int separator = query.IndexOf('?', StringComparison.Ordinal);
            if (separator >= 0)
            {
                query = query[separator..];
            }
            string? error = HttpUtility.ParseQueryString(query)["error"];
            Assert.NotNull(error);
            return error;
        }

        // A rejected authorization request that cannot be redirected is
        // answered directly, as JSON or as a form-encoded body depending on
        // what the client asked for.
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (body.StartsWith('{'))
        {
            using JsonDocument document = JsonDocument.Parse(body);
            return Assert.IsType<string>(
                document.RootElement.GetProperty("error").GetString());
        }

        // Without an Accept header the server renders the error as plain text,
        // one "name:value" pair per line.
        string? plainError = body
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith("error:", StringComparison.Ordinal))
            .Select(line => line["error:".Length..].Trim())
            .FirstOrDefault();
        Assert.True(plainError is not null, $"The response carries no OAuth error: {body}");
        return plainError;
    }

    internal static string ReadAuthorizationCode(HttpResponseMessage response, string expectedState)
    {
        Uri location = Assert.IsType<Uri>(response.Headers.Location);
        string original = location.OriginalString;
        Assert.StartsWith(RedirectUri, original, StringComparison.Ordinal);
        int separator = original.IndexOf('?', StringComparison.Ordinal);
        Assert.True(separator > 0, "The authorization response carries no query string.");
        System.Collections.Specialized.NameValueCollection parameters =
            HttpUtility.ParseQueryString(original[separator..]);
        Assert.Equal(expectedState, parameters["state"]);
        return Assert.IsType<string>(parameters["code"]);
    }

    internal static async Task<TokenResponse> ReadTokenResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        using JsonDocument document = JsonDocument.Parse(body);
        Assert.True(
            document.RootElement.TryGetProperty("access_token", out _),
            $"The token endpoint returned no access token. Response: {body}");
        return new TokenResponse(
            Assert.IsType<string>(document.RootElement.GetProperty("access_token").GetString()),
            Assert.IsType<string>(document.RootElement.GetProperty("refresh_token").GetString()),
            Assert.IsType<string>(document.RootElement.GetProperty("token_type").GetString()),
            document.RootElement.GetProperty("expires_in").GetInt64());
    }

    internal static async Task<string> ReadTokenErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        using JsonDocument document = JsonDocument.Parse(body);
        return Assert.IsType<string>(
            document.RootElement.GetProperty("error").GetString());
    }
}

internal sealed record TokenResponse(
    string AccessToken,
    string RefreshToken,
    string TokenType,
    long ExpiresIn);
