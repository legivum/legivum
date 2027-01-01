using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.AccessKeys;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// The life of an access key and the door it opens: who may make one, where it
// works, and when it stops working.
public sealed class AccessKeyIntegrationTests(AssistantTestInstance instance)
    : IClassFixture<AssistantTestInstance>
{
    private const string KeysPath = "/api/v1/account/access-keys";
    private static readonly string[] Books = ["books:read"];
    private static readonly string[] ReadingThenBooks = ["reading:read", "books:read"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Key_IsShownOnceStoredAsAHashAuditedAndRevocableAtOnce()
    {
        using HttpClient client = instance.CreateClient();
        instance.Factory.CapturedLogs.Clear();
        using JsonDocument created = await AssistantTestInstance.SendAsync(
            client,
            AssistantTestInstance.Mutation(
                instance.Owner,
                HttpMethod.Post,
                KeysPath,
                new
                {
                    name = "  Claude Code  ",
                    permissions = ReadingThenBooks,
                    expiresInDays = 90,
                    password = AssistantTestInstance.OwnerPassword,
                }),
            HttpStatusCode.Created,
            Cancellation);
        string secret = created.RootElement.GetProperty("secret").GetString()!;
        JsonElement key = created.RootElement.GetProperty("key");
        Guid keyId = key.GetProperty("id").GetGuid();
        Assert.Matches("^legivum_key_[0-9a-f]{16}_[0-9a-f]{64}_[0-9a-f]{16}$", secret);
        Assert.Equal("Claude Code", key.GetProperty("name").GetString());
        Assert.Equal(
            ["books:read", "reading:read"],
            key.GetProperty("permissions").EnumerateArray().Select(item => item.GetString()!));
        Assert.Equal(
            90,
            (key.GetProperty("expiresAt").GetDateTimeOffset() -
                key.GetProperty("createdAt").GetDateTimeOffset()).TotalDays);

        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(secret));

        using JsonDocument listed = await AssistantTestInstance.SendAsync(
            client,
            Get(instance.Owner, KeysPath),
            HttpStatusCode.OK,
            Cancellation);
        string listing = listed.RootElement.GetRawText();
        string secretPart = secret[29..93];
        Assert.DoesNotContain(secretPart, listing, StringComparison.Ordinal);
        Assert.DoesNotContain(secret[..28], listing, StringComparison.Ordinal);
        Assert.Equal("https://library.example/mcp", listed.RootElement.GetProperty("endpoint").GetString());
        Assert.Equal(8, listed.RootElement.GetProperty("areas").GetArrayLength());
        JsonElement own = listed.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == keyId);
        Assert.Equal("Active", own.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, own.GetProperty("lastUsedAt").ValueKind);

        string row = await instance.ScalarAsync<string>(
            "SELECT to_jsonb(k)::text FROM identity.access_keys k WHERE id = @id",
            ("id", keyId));
        Assert.DoesNotContain(secretPart, row, StringComparison.OrdinalIgnoreCase);

        using (await AssistantTestInstance.SendAsync(
            client,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Delete, $"{KeysPath}/{keyId:D}"),
            HttpStatusCode.NoContent,
            Cancellation))
        {
        }
        Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(secret));
        using (await AssistantTestInstance.SendAsync(
            client,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Delete, $"{KeysPath}/{keyId:D}"),
            HttpStatusCode.NoContent,
            Cancellation))
        {
        }

        string audit = await instance.ScalarAsync<string>(
            """
            SELECT string_agg(event, ',' ORDER BY occurred_at, id)
            FROM identity.security_audit_events WHERE resource_id = @id
            """,
            ("id", keyId));
        Assert.Equal("AccessKeyCreated,AccessKeyUsed,AccessKeyRevoked", audit);
        string auditText = await instance.ScalarAsync<string>(
            "SELECT string_agg(to_jsonb(e)::text, ' ') FROM identity.security_audit_events e");
        Assert.DoesNotContain(secretPart, auditText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Claude Code", auditText, StringComparison.Ordinal);
        Assert.DoesNotContain(
            instance.Factory.CapturedLogs.Snapshot(),
            entry => entry.Contains(secretPart, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Creation_NeedsSessionTokenPasswordAndKnownPermissions()
    {
        using HttpClient client = instance.CreateClient();
        object valid = Creation(Books, 90, "reader password is sufficiently long");
        HttpRequestMessage withoutCsrf = AssistantTestInstance.Mutation(
            instance.Guest, HttpMethod.Post, KeysPath, valid);
        withoutCsrf.Headers.Remove("X-CSRF-Token");
        await AssertProblemAsync(client, withoutCsrf, HttpStatusCode.BadRequest, "legivum.identity.csrf_invalid");

        HttpRequestMessage anonymous = AssistantTestInstance.Mutation(
            instance.Guest with { Cookie = "a=b" }, HttpMethod.Post, KeysPath, valid);
        await AssertProblemAsync(client, anonymous, HttpStatusCode.BadRequest, "legivum.identity.csrf_invalid");

        foreach (object invalid in new[]
        {
            Creation([], 90, "x"),
            Creation(["books:write"], 90, "x"),
            Creation(["books:read", "*"], 90, "x"),
            Creation(["notes:read"], 90, "x"),
            Creation(Books, 0, "x"),
            Creation(Books, 3650, "x"),
        })
        {
            await AssertProblemAsync(
                client,
                AssistantTestInstance.Mutation(instance.Guest, HttpMethod.Post, KeysPath, invalid),
                HttpStatusCode.BadRequest,
                "legivum.identity.access_key_invalid");
        }

        // Five wrong passwords, then the limit; the session itself stays valid.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            await AssertProblemAsync(
                client,
                AssistantTestInstance.Mutation(
                    instance.Guest, HttpMethod.Post, KeysPath, Creation(Books, 90, "not the password")),
                HttpStatusCode.BadRequest,
                "legivum.identity.password_confirmation_failed");
        }
        await AssertProblemAsync(
            client,
            AssistantTestInstance.Mutation(instance.Guest, HttpMethod.Post, KeysPath, valid),
            HttpStatusCode.TooManyRequests,
            "legivum.identity.password_confirmation_rate_limited");
        using JsonDocument listed = await AssistantTestInstance.SendAsync(
            client, Get(instance.Guest, KeysPath), HttpStatusCode.OK, Cancellation);
        Assert.DoesNotContain(
            listed.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("name").GetString() == "Refused key");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Keys_OfAnotherAccount_AreInvisibleAndCannotBeRevoked()
    {
        TestKey key = await instance.MintKeyAsync(instance.Owner, Books);
        using HttpClient client = instance.CreateClient();
        await AssertProblemAsync(
            client,
            AssistantTestInstance.Mutation(instance.Guest, HttpMethod.Delete, $"{KeysPath}/{key.Id:D}"),
            HttpStatusCode.NotFound,
            "legivum.identity.access_key_not_found");
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(key.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AssistantEndpoint_RefusesEveryCredentialThatIsNotAWorkingKey()
    {
        TestKey key = await instance.MintKeyAsync(instance.Owner, Books);
        TestKey expired = await instance.MintKeyAsync(
            instance.Owner, Books, age: TimeSpan.FromDays(8), lifetime: TimeSpan.FromDays(7));
        string wrongSeal = key.Token[..^1] + (key.Token[^1] == '0' ? '1' : '0');
        string wrongSecret = key.Token[..92] + (key.Token[92] == '0' ? '1' : '0') + key.Token[93..];
        TestKey other = await instance.MintKeyAsync(instance.Owner, Books);
        string mixed = key.Token[..29] + other.Token[29..];

        string?[] refused =
        [
            null, "", "x", expired.Token, wrongSeal, wrongSecret, mixed, key.Token[..93],
            key.Token.ToUpperInvariant(), key.Token + "0", key.Token[..^2],
        ];
        foreach (string? token in refused)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(token));
        }

        // Only the header counts: not the URL, not a cookie, not a session.
        using HttpClient client = instance.CreateClient();
        using HttpRequestMessage inUrl = AssistantTestInstance.ListToolsRequest(token: null);
        inUrl.RequestUri = new Uri($"/mcp?access_token={key.Token}&token={key.Token}", UriKind.Relative);
        inUrl.Headers.TryAddWithoutValidation("Cookie", $"{instance.Owner.Cookie}; token={key.Token}");
        using HttpResponseMessage response = await client.SendAsync(inUrl, Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            "Bearer resource_metadata=\"https://library.example/.well-known/oauth-protected-resource/mcp\"",
            response.Headers.WwwAuthenticate.ToString());
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Empty(await response.Content.ReadAsStringAsync(Cancellation));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Key_OnTheOrdinaryApi_AndApiToken_OnTheAssistantEndpoint_AreRefused()
    {
        TestKey key = await instance.MintKeyAsync(instance.Owner, AssistantTestInstance.Everything);
        using HttpClient client = instance.CreateClient();
        foreach (string path in new[] { "/api/v1/auth/me", "/api/v1/libraries", "/api/v1/readings", KeysPath })
        {
            using HttpRequestMessage request = NativeOAuthFlow.BearerRequest(HttpMethod.Get, path, key.Token);
            // A valid cookie beside it must not rescue the request.
            request.Headers.TryAddWithoutValidation("Cookie", instance.Owner.Cookie);
            using HttpResponseMessage response = await client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        foreach (string path in new[] { "/api/v1/auth/me", "/api/v1/readings", KeysPath })
        {
            using HttpRequestMessage request = NativeOAuthFlow.BearerRequest(HttpMethod.Get, path, key.Token);
            using HttpResponseMessage response = await client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        using var authorize = new HttpRequestMessage(
            HttpMethod.Get,
            NativeOAuthFlow.AuthorizationRequest(
                codeChallenge: NativeOAuthFlow.CreateCodeChallenge(verifier), state: "assistant"));
        authorize.Headers.TryAddWithoutValidation("Cookie", instance.Owner.Cookie);
        using HttpResponseMessage authorized = await client.SendAsync(authorize, Cancellation);
        using HttpRequestMessage exchange = NativeOAuthFlow.AuthorizationCodeExchange(
            NativeOAuthFlow.ReadAuthorizationCode(authorized, "assistant"), verifier);
        using HttpResponseMessage exchanged = await client.SendAsync(exchange, Cancellation);
        TokenResponse apiToken = await NativeOAuthFlow.ReadTokenResponseAsync(exchanged, Cancellation);
        using HttpRequestMessage onApi = NativeOAuthFlow.BearerRequest(
            HttpMethod.Get, "/api/v1/libraries", apiToken.AccessToken);
        using HttpResponseMessage apiResponse = await client.SendAsync(onApi, Cancellation);
        Assert.Equal(HttpStatusCode.OK, apiResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(apiToken.AccessToken));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AssistantEndpoint_RefusesForeignBrowserOrigins()
    {
        TestKey key = await instance.MintKeyAsync(instance.Owner, Books);
        using HttpClient client = instance.CreateClient();
        foreach ((string origin, HttpStatusCode expected) in new[]
        {
            ("https://evil.example", HttpStatusCode.Forbidden),
            ("null", HttpStatusCode.Forbidden),
            ("https://library.example", HttpStatusCode.OK),
        })
        {
            using HttpRequestMessage request = AssistantTestInstance.ListToolsRequest(key.Token);
            request.Headers.TryAddWithoutValidation("Origin", origin);
            using HttpResponseMessage response = await client.SendAsync(request, Cancellation);
            Assert.Equal(expected, response.StatusCode);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ClosedAccount_AndPasswordReset_EndTheKeysOfThatAccount()
    {
        TestKey key = await instance.MintKeyAsync(instance.Guest, Books);
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(key.Token));

        await instance.ExecuteSqlAsync(
            "UPDATE identity.accounts SET status = 'Disabled' WHERE id = @id", ("id", instance.Guest.Id));
        Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(key.Token));
        await instance.ExecuteSqlAsync(
            "UPDATE identity.accounts SET status = 'Active' WHERE id = @id", ("id", instance.Guest.Id));
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(key.Token));

        await instance.ExecuteSqlAsync(
            "UPDATE identity.accounts SET security_stamp = gen_random_uuid() WHERE id = @id",
            ("id", instance.Guest.Id));
        Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(key.Token));
        // Put the stamp back for the guest's other tests.
        await instance.ExecuteSqlAsync(
            """
            UPDATE identity.accounts a SET security_stamp = k.security_stamp
            FROM identity.access_keys k WHERE k.id = @key AND a.id = k.account_id
            """,
            ("key", key.Id));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ParallelUse_WritesOneAuditEntryForTheDay()
    {
        TestKey key = await instance.MintKeyAsync(instance.Owner, Books);
        await using AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope();
        await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ =>
        {
            await using AsyncServiceScope call = instance.Factory.Services.CreateAsyncScope();
            AssistantActor? actor = await call.ServiceProvider
                .GetRequiredService<IAssistantAuthenticator>()
                .AuthenticateAsync(key.Token, Cancellation);
            Assert.NotNull(actor);
        }));
        Assert.Equal(1L, await instance.ScalarAsync<long>(
            "SELECT count(*) FROM identity.security_audit_events WHERE resource_id = @id",
            ("id", key.Id)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OneKey_IsRateLimited_WithoutStoppingAnother()
    {
        TestKey busy = await instance.MintKeyAsync(instance.Owner, Books);
        TestKey calm = await instance.MintKeyAsync(instance.Owner, Books);
        var statuses = new List<HttpStatusCode>();
        for (int call = 0; call < 125; call++)
        {
            statuses.Add(await instance.ListToolsStatusAsync(busy.Token));
        }
        Assert.Contains(HttpStatusCode.OK, statuses);
        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(calm.Token));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Flood_OfStrangers_CostsNoLookupAndStopsNoRealKey()
    {
        TestKey idle = await instance.MintKeyAsync(instance.Owner, Books);
        TestKey ended = await instance.MintKeyAsync(instance.Owner, Books);
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(ended.Token));
        await instance.ExecuteSqlAsync(
            "UPDATE identity.access_keys SET revoked_at = now() WHERE id = @id", ("id", ended.Id));

        // Everyone comes from one address here, as behind a tunnel.
        instance.Factory.CapturedLogs.Clear();
        for (int call = 0; call < 700; call++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(token: null));
            string invented = AccessKeyToken.Format(
                Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)),
                RandomNumberGenerator.GetBytes(32),
                RandomNumberGenerator.GetBytes(AccessKeyToken.SealBytes));
            Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(invented));
            string inventedToken = NativeOAuthFlow.Base64UrlEncode(RandomNumberGenerator.GetBytes(300));
            Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(inventedToken));
        }
        Assert.DoesNotContain(instance.Factory.CapturedLogs.Snapshot(), IsQuery);

        // A key nobody used until now works, and the check above can fail.
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(idle.Token));
        Assert.Contains(instance.Factory.CapturedLogs.Snapshot(), IsQuery);

        // A key that worked and was revoked is refused, and its former owner can
        // exhaust only the room of that key.
        var statuses = new HashSet<HttpStatusCode>();
        for (int call = 0; call < 125; call++)
        {
            statuses.Add(await instance.ListToolsStatusAsync(ended.Token));
        }
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], statuses.Order());
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(idle.Token));

        static bool IsQuery(string entry) =>
            entry.Contains("Database.Command", StringComparison.Ordinal);
    }

    private static object Creation(string[] permissions, int expiresInDays, string password) =>
        new { name = "Refused key", permissions, expiresInDays, password };

    private static HttpRequestMessage Get(TestAccount account, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Cookie", account.Cookie);
        return request;
    }

    private static async Task AssertProblemAsync(
        HttpClient client,
        HttpRequestMessage request,
        HttpStatusCode status,
        string code)
    {
        using JsonDocument body = await AssistantTestInstance.SendAsync(client, request, status, Cancellation);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
