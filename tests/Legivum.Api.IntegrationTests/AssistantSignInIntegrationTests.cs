using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Legivum.BuildingBlocks.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// Signing in from an assistant on the web, from discovery to disconnection,
// and every place on that way where somebody could take a wrong turn.
public sealed class AssistantSignInIntegrationTests(AssistantTestInstance instance)
    : IClassFixture<AssistantTestInstance>
{
    private const string Origin = "https://library.example";
    private const string Resource = Origin + "/mcp";
    private const string WebClient = "https://claude.example/client.json";
    private const string WebReturn = "https://claude.example/callback";
    private const string DeviceClient = "https://code.example/client.json";
    private const string AllScopes = "books:read reading:read locations:read notes:read";
    private static readonly string[] BooksAndReading = ["books:read", "reading:read"];
    private static readonly string[] BooksOnly = ["books:read"];
    private static readonly string[] BooksAndNotes = ["books:read", "notes:read"];

    private static int lastAddress;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OfficialClient_DiscoversSignsInAndReads_UntilItIsDisconnected()
    {
        PublishClients();
        using HttpClient browser = instance.CreateClient();
        int signIns = 0;
        await using McpClient client = await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(Resource),
                    TransportMode = HttpTransportMode.StreamableHttp,
                    OAuth = new ClientOAuthOptions
                    {
                        RedirectUri = new Uri("http://localhost:53682/callback"),
                        ClientMetadataDocumentUri = new Uri(DeviceClient),
                        AuthorizationCallbackHandler = async (context, cancellationToken) =>
                        {
                            if (++signIns > 1)
                            {
                                throw new InvalidOperationException("The reader is not there.");
                            }
                            // Everything the reader's browser does.
                            string sealedRequest = await StartAsync(
                                browser, context.AuthorizationUri.PathAndQuery, instance.Owner);
                            using JsonDocument review = await ReviewAsync(browser, instance.Owner, sealedRequest);
                            Assert.Equal("Claude Code", review.RootElement.GetProperty("clientName").GetString());
                            Assert.Equal("code.example", review.RootElement.GetProperty("clientHost").GetString());
                            Assert.Equal("localhost", review.RootElement.GetProperty("returnHost").GetString());
                            Assert.True(review.RootElement.GetProperty("returnsToThisDevice").GetBoolean());
                            Uri answer = await AllowAsync(browser, instance.Owner, sealedRequest, BooksAndReading);
                            var query = QueryHelpers.ParseQuery(answer.Query);
                            Assert.Equal(Origin, query["iss"].ToString());
                            return new AuthorizationResult
                            {
                                Code = query["code"].ToString(),
                                Iss = query["iss"].ToString(),
                                State = query.TryGetValue("state", out var state) ? state.ToString() : null,
                            };
                        },
                    },
                },
                instance.Factory.CreateClient(new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri(Origin),
                    HandleCookies = false,
                    AllowAutoRedirect = false,
                }),
                loggerFactory: null,
                ownsHttpClient: true),
            cancellationToken: Cancellation);

        Assert.Equal(5, (await client.ListToolsAsync(cancellationToken: Cancellation)).Count);
        CallToolResult found = await client.CallToolAsync(
            "search_books",
            new Dictionary<string, object?> { ["query"] = "ince memed" },
            cancellationToken: Cancellation);
        JsonElement book = found.StructuredContent!.Value.GetProperty("books")[0];
        Assert.Equal("İnce Memed", book.GetProperty("title").GetString());
        // Asked for by the client, not allowed by the reader.
        Assert.Equal(JsonValueKind.Null, book.GetProperty("location").ValueKind);

        JsonElement connection = (await ListAsync(browser, instance.Owner))
            .First(item => item.GetProperty("clientHost").GetString() == "code.example");
        Assert.Equal("Active", connection.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, connection.GetProperty("lastUsedAt").ValueKind);
        string path = $"/api/v1/account/assistant-connections/{connection.GetProperty("id").GetGuid():D}";
        using (await AssistantTestInstance.SendAsync(
            browser,
            AssistantTestInstance.Mutation(instance.Guest, HttpMethod.Delete, path),
            HttpStatusCode.NotFound,
            Cancellation))
        {
        }
        using (await AssistantTestInstance.SendAsync(
            browser,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Delete, path),
            HttpStatusCode.NoContent,
            Cancellation))
        {
        }
        // Its token is dead at once, so the client asks to sign in again.
        await Assert.ThrowsAnyAsync<Exception>(async () => await client.CallToolAsync(
            "search_books",
            cancellationToken: Cancellation));
        Assert.Equal(2, signIns);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Discovery_AnnouncesOnlyWhatAssistantsMayUse()
    {
        using HttpClient client = instance.CreateClient();
        foreach (string path in new[]
        {
            "/.well-known/oauth-protected-resource",
            "/.well-known/oauth-protected-resource/mcp",
        })
        {
            using JsonDocument resource = await GetJsonAsync(client, path);
            Assert.Equal(Resource, resource.RootElement.GetProperty("resource").GetString());
            Assert.Equal(Origin, resource.RootElement.GetProperty("authorization_servers")[0].GetString());
            Assert.DoesNotContain("offline_access", resource.RootElement.GetRawText(), StringComparison.Ordinal);
        }
        using JsonDocument server = await GetJsonAsync(client, "/.well-known/oauth-authorization-server");
        JsonElement root = server.RootElement;
        Assert.Equal(Origin, root.GetProperty("issuer").GetString());
        Assert.Equal($"{Origin}/connect/authorize", root.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("[\"S256\"]", root.GetProperty("code_challenge_methods_supported").GetRawText());
        Assert.Equal("[\"none\"]", root.GetProperty("token_endpoint_auth_methods_supported").GetRawText());
        Assert.True(root.GetProperty("client_id_metadata_document_supported").GetBoolean());
        Assert.True(root.GetProperty("authorization_response_iss_parameter_supported").GetBoolean());
        Assert.False(root.TryGetProperty("registration_endpoint", out _));
        Assert.DoesNotContain("openid", root.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("legivum.api", root.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AuthorizationRequest_IsRefusedBeforeConsent_WhenAnythingIsWrong()
    {
        PublishClients();
        using HttpClient client = instance.CreateClient();
        string challenge = NativeOAuthFlow.CreateCodeChallenge(NativeOAuthFlow.CreateCodeVerifier());

        // A visitor who is not signed in makes the server fetch nothing.
        const string Unvisited = "https://unvisited.example/client.json";
        using HttpResponseMessage anonymous = await GetAsync(
            client, Authorize(challenge, clientId: Unvisited), account: null);
        Assert.StartsWith("/login?returnUrl=", anonymous.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.DoesNotContain(Unvisited, instance.Factory.ClientDocuments.Fetched);

        foreach (string unusable in new[]
        {
            "https://nothing.example/client.json",
            "https://127.0.0.1/client.json",
            "https://localhost/client.json",
            "https://liar.example/client.json",
        })
        {
            using HttpResponseMessage refused = await GetAsync(
                client, Authorize(challenge, clientId: unusable), instance.Owner);
            Assert.Equal("/assistants/connect?problem=client", refused.Headers.Location?.OriginalString);
        }
        Assert.DoesNotContain(
            instance.Factory.ClientDocuments.Fetched,
            address => address.Contains("127.0.0.1", StringComparison.Ordinal) ||
                address.Contains("localhost", StringComparison.Ordinal));

        // Known to the reader's browser as an error page, never sent to a
        // return address nobody registered.
        foreach (string returnAddress in new[]
        {
            "https://evil.example/callback",
            "https://claude.example/callback/",
            "https://claude.example/callback?x=1",
            "https://claude.example:444/callback",
            "http://claude.example/callback",
            "http://localhost/callback",
        })
        {
            using HttpResponseMessage refused = await GetAsync(
                client, Authorize(challenge, redirectUri: returnAddress), instance.Owner);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Null(refused.Headers.Location);
        }

        foreach ((string request, string error) in new[]
        {
            (Authorize(challenge, method: "plain"), "invalid_request"),
            (Authorize(challenge, method: null), "invalid_request"),
            (Authorize(challenge, resource: null), "invalid_target"),
            (Authorize(challenge, resource: Origin), "invalid_target"),
            (Authorize(challenge, resource: "https://other.example/mcp"), "invalid_target"),
            (Authorize(challenge, scope: "books:read legivum.api"), "invalid_request"),
            (Authorize(challenge, scope: "books:read openid"), "invalid_scope"),
            (Authorize(challenge, scope: "books:delete"), "invalid_scope"),
            (Authorize(challenge, extra: "&prompt=none"), "consent_required"),
        })
        {
            using HttpResponseMessage refused = await GetAsync(client, request, instance.Owner);
            if (refused.Headers.Location is not { } location)
            {
                // OpenIddict shows what it refuses itself and redirects nowhere.
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                Assert.Contains(
                    $"error:{error}",
                    await refused.Content.ReadAsStringAsync(Cancellation),
                    StringComparison.Ordinal);
                continue;
            }
            Assert.StartsWith(WebReturn + "?", location.OriginalString, StringComparison.Ordinal);
            var query = QueryHelpers.ParseQuery(location.Query);
            Assert.Equal(error, query["error"].ToString());
            Assert.Equal(Origin, query["iss"].ToString());
            Assert.False(query.ContainsKey("code"));
        }
        using (HttpResponseMessage withoutPkce = await GetAsync(
            client, Authorize(challenge: null, method: null), instance.Owner))
        {
            Assert.Equal(HttpStatusCode.BadRequest, withoutPkce.StatusCode);
        }

        // The Android client gains nothing from the new scopes and resource.
        foreach (string extra in new[] { "&resource=" + Uri.EscapeDataString(Resource), string.Empty })
        {
            string scope = extra.Length == 0 ? "legivum.api books:read" : "legivum.api";
            using HttpResponseMessage refused = await GetAsync(
                client,
                NativeOAuthFlow.AuthorizationRequest(challenge, "native", scope: scope) + extra,
                instance.Owner);
            Assert.DoesNotContain(
                "code=", refused.Headers.Location?.OriginalString ?? string.Empty, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Consent_BelongsToOneReaderOneRequestAndOneUse()
    {
        PublishClients();
        using HttpClient client = instance.CreateClient();
        string challenge = NativeOAuthFlow.CreateCodeChallenge(NativeOAuthFlow.CreateCodeVerifier());
        string sealedRequest = await StartAsync(
            client, Authorize(challenge, scope: "books:read reading:read"), instance.Owner);
        using JsonDocument review = await ReviewAsync(client, instance.Owner, sealedRequest);
        Assert.Equal("claude.example", review.RootElement.GetProperty("returnHost").GetString());
        Assert.False(review.RootElement.GetProperty("returnsToThisDevice").GetBoolean());
        Assert.Equal(
            BooksAndReading,
            review.RootElement.GetProperty("requestedPermissions").EnumerateArray().Select(item => item.GetString()!));
        Assert.Equal(
            ["books", "readings"],
            review.RootElement.GetProperty("areas").EnumerateArray().Select(area => area.GetProperty("name").GetString()!));

        // Another reader, a changed seal, no antiforgery token, a wrong
        // password and a permission nobody asked for.
        await AssertAnswerAsync(client, instance.Guest, sealedRequest, HttpStatusCode.Gone);
        // Changed in the middle: the end may already be what a test would write
        // there, and its last character holds bits that nobody reads.
        int middle = sealedRequest.Length / 2;
        string changed = sealedRequest[..middle]
            + (sealedRequest[middle] == 'A' ? 'B' : 'A')
            + sealedRequest[(middle + 1)..];
        await AssertAnswerAsync(client, instance.Owner, changed, HttpStatusCode.Gone);
        await AssertAnswerAsync(
            client, instance.Owner with { Csrf = "x" }, sealedRequest, HttpStatusCode.BadRequest);
        await AssertAnswerAsync(
            client, instance.Owner, sealedRequest, HttpStatusCode.BadRequest, password: "not the password");
        await AssertAnswerAsync(
            client, instance.Owner, sealedRequest, HttpStatusCode.BadRequest, permissions: BooksAndNotes);

        // Refusing sends the client an answer, not an access.
        using JsonDocument refused = await AnswerAsync(client, instance.Owner, sealedRequest, allow: false);
        using HttpResponseMessage denied = await GetAsync(
            client, refused.RootElement.GetProperty("continueAt").GetString()!, instance.Owner);
        var denial = QueryHelpers.ParseQuery(denied.Headers.Location!.Query);
        Assert.Equal("access_denied", denial["error"].ToString());
        Assert.Equal("the-state", denial["state"].ToString());
        Assert.Equal(Origin, denial["iss"].ToString());

        using JsonDocument allowed = await AnswerAsync(client, instance.Owner, sealedRequest, allow: true);
        string continueAt = allowed.RootElement.GetProperty("continueAt").GetString()!;
        Assert.StartsWith("/connect/authorize?", continueAt, StringComparison.Ordinal);

        // The answer fits neither another reader nor another request.
        using HttpResponseMessage otherReader = await GetAsync(client, continueAt, instance.Guest);
        AssertAsksAgain(otherReader);
        using HttpResponseMessage otherRequest = await GetAsync(
            client, continueAt.Replace("the-state", "a-state", StringComparison.Ordinal), instance.Owner);
        AssertAsksAgain(otherRequest);

        using HttpResponseMessage first = await GetAsync(client, continueAt, instance.Owner);
        Assert.Contains("code=", first.Headers.Location!.Query, StringComparison.Ordinal);
        using HttpResponseMessage second = await GetAsync(client, continueAt, instance.Owner);
        AssertAsksAgain(second);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Tokens_AreBoundToTheirClientResourceAndConnection()
    {
        PublishClients();
        using HttpClient client = instance.CreateClient();
        instance.Factory.CapturedLogs.Clear();
        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        // Another client that this instance knows as well.
        await StartAsync(
            client,
            Authorize(
                NativeOAuthFlow.CreateCodeChallenge(verifier),
                clientId: DeviceClient,
                redirectUri: "http://localhost:5000/callback"),
            instance.Owner);
        string code = await SignInAsync(client, verifier, BooksOnly);
        Assert.Equal(
            "invalid_grant",
            await ExchangeErrorAsync(client, code, verifier, clientId: DeviceClient));

        verifier = NativeOAuthFlow.CreateCodeVerifier();
        code = await SignInAsync(client, verifier, BooksOnly);
        Assert.Equal(
            "invalid_target",
            await ExchangeErrorAsync(client, code, verifier, resource: "https://other.example/mcp"));
        verifier = NativeOAuthFlow.CreateCodeVerifier();
        code = await SignInAsync(client, verifier, BooksOnly);
        Assert.Equal(
            "invalid_grant",
            await ExchangeErrorAsync(client, code, NativeOAuthFlow.CreateCodeVerifier()));

        // A code works once. Presenting it again ends what it started.
        verifier = NativeOAuthFlow.CreateCodeVerifier();
        code = await SignInAsync(client, verifier, BooksOnly);
        TokenResponse once = await ExchangeAsync(client, code, verifier);
        Assert.Equal("invalid_grant", await ExchangeErrorAsync(client, code, verifier));
        Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(once.AccessToken));

        verifier = NativeOAuthFlow.CreateCodeVerifier();
        code = await SignInAsync(client, verifier, BooksOnly);
        TokenResponse tokens = await ExchangeAsync(client, code, verifier);
        Assert.InRange(tokens.ExpiresIn, 1, 900);
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(tokens.AccessToken));
        // Neither the refresh token nor the code opens anything by itself.
        Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(tokens.RefreshToken));
        foreach (string path in new[]
        {
            "/api/v1/auth/me",
            "/api/v1/libraries",
            "/api/v1/account/access-keys",
            "/api/v1/account/assistant-connections",
        })
        {
            using HttpRequestMessage onApi = NativeOAuthFlow.BearerRequest(HttpMethod.Get, path, tokens.AccessToken);
            onApi.Headers.TryAddWithoutValidation("Cookie", instance.Owner.Cookie);
            using HttpResponseMessage refused = await client.SendAsync(onApi, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        // Each refresh replaces the token. The old one is a sign of theft and
        // ends the connection with everything issued under it.
        TokenResponse renewed = await RefreshAsync(client, tokens.RefreshToken);
        Assert.NotEqual(tokens.RefreshToken, renewed.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(renewed.AccessToken));
        using (HttpResponseMessage replay = await SendRefreshAsync(client, tokens.RefreshToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(renewed.AccessToken));
        using (HttpResponseMessage afterReplay = await SendRefreshAsync(client, renewed.RefreshToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, afterReplay.StatusCode);
        }
        Assert.Equal(1L, await instance.ScalarAsync<long>(
            """
            SELECT count(*) FROM identity.security_audit_events
            WHERE event = 'AssistantConnectionEnded' AND reason = 'RefreshTokenReuseDetected'
            """));
        Assert.DoesNotContain(
            instance.Factory.CapturedLogs.Snapshot(),
            entry => entry.Contains(tokens.AccessToken, StringComparison.Ordinal) ||
                entry.Contains(tokens.RefreshToken, StringComparison.Ordinal) ||
                entry.Contains(code, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Connection_EndsWithItsDateTheAccountAndTheClientsOwnRevocation()
    {
        PublishClients();
        using HttpClient client = instance.CreateClient();
        string verifier = NativeOAuthFlow.CreateCodeVerifier();
        TokenResponse tokens = await ExchangeAsync(
            client, await SignInAsync(client, verifier, BooksOnly), verifier);
        Guid id = (await ListAsync(client, instance.Owner))
            .First(item => item.GetProperty("status").GetString() == "Active" &&
                item.GetProperty("clientHost").GetString() == "claude.example" &&
                item.GetProperty("lastUsedAt").ValueKind == JsonValueKind.Null)
            .GetProperty("id").GetGuid();

        await AssertEndsWhileAsync(
            tokens,
            "UPDATE identity.assistant_connections SET created_at = created_at - interval '91 days', activated_at = activated_at - interval '91 days', expires_at = expires_at - interval '91 days', last_used_at = NULL WHERE id = @id",
            "UPDATE identity.assistant_connections SET expires_at = expires_at + interval '91 days' WHERE id = @id",
            id);
        await AssertEndsWhileAsync(
            tokens,
            "UPDATE identity.accounts SET status = 'Disabled' WHERE id = (SELECT account_id FROM identity.assistant_connections WHERE id = @id)",
            "UPDATE identity.accounts SET status = 'Active' WHERE id = (SELECT account_id FROM identity.assistant_connections WHERE id = @id)",
            id);
        await AssertEndsWhileAsync(
            tokens,
            "UPDATE identity.assistant_connections SET security_stamp = gen_random_uuid() WHERE id = @id",
            "UPDATE identity.assistant_connections c SET security_stamp = a.security_stamp FROM identity.accounts a WHERE c.id = @id AND a.id = c.account_id",
            id);

        using var revocation = new HttpRequestMessage(HttpMethod.Post, "/connect/revoke")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = WebClient,
                ["token"] = tokens.RefreshToken,
            }),
        };
        using HttpResponseMessage revoked = await client.SendAsync(revocation, Cancellation);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(tokens.AccessToken));
        Assert.Equal(
            "Revoked",
            (await ListAsync(client, instance.Owner)).Single(item => item.GetProperty("id").GetGuid() == id)
                .GetProperty("status").GetString());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PlainHttpInstance_OffersKeysButNoSignIn()
    {
        PublishClients();
        await using WebApplicationFactory<Program> local = instance.Factory.WithWebHostBuilder(builder =>
            builder.UseSetting(CanonicalOriginPolicy.ConfigurationKey, "http://127.0.0.1:8080"));
        using HttpClient client = local.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://127.0.0.1:8080"),
            HandleCookies = false,
            AllowAutoRedirect = false,
        });
        foreach (string path in new[]
        {
            "/.well-known/oauth-authorization-server",
            "/.well-known/oauth-protected-resource",
            "/.well-known/oauth-protected-resource/mcp",
        })
        {
            using HttpResponseMessage missing = await client.GetAsync(new Uri(path, UriKind.Relative), Cancellation);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
        string challenge = NativeOAuthFlow.CreateCodeChallenge(NativeOAuthFlow.CreateCodeVerifier());
        using HttpResponseMessage refused = await GetAsync(client, Authorize(challenge), instance.Owner);
        Assert.Equal("/assistants/connect?problem=https", refused.Headers.Location?.OriginalString);

        TestKey key = await instance.MintKeyAsync(instance.Owner, BooksOnly);
        using HttpRequestMessage withKey = AssistantTestInstance.ListToolsRequest(key.Token);
        using HttpResponseMessage answered = await client.SendAsync(withKey, Cancellation);
        Assert.Equal(HttpStatusCode.OK, answered.StatusCode);
        using HttpRequestMessage without = AssistantTestInstance.ListToolsRequest(token: null);
        using HttpResponseMessage challenged = await client.SendAsync(without, Cancellation);
        Assert.Equal("Bearer", challenged.Headers.WwwAuthenticate.ToString());
    }

    private void PublishClients()
    {
        instance.Factory.ClientDocuments.Publish(
            WebClient,
            $$"""{"client_id":"{{WebClient}}","client_name":"Claude","redirect_uris":["{{WebReturn}}"],"grant_types":["authorization_code","refresh_token"],"token_endpoint_auth_method":"none"}""");
        instance.Factory.ClientDocuments.Publish(
            DeviceClient,
            $$"""{"client_id":"{{DeviceClient}}","client_name":"Claude Code","redirect_uris":["http://localhost/callback","http://127.0.0.1/callback"],"application_type":"native","token_endpoint_auth_method":"none"}""");
        // Claims to be somebody else.
        instance.Factory.ClientDocuments.Publish(
            "https://liar.example/client.json",
            $$"""{"client_id":"{{WebClient}}","redirect_uris":["{{WebReturn}}"]}""");
    }

    private static string Authorize(
        string? challenge,
        string clientId = WebClient,
        string redirectUri = WebReturn,
        string? scope = AllScopes,
        string? resource = Resource,
        string? method = "S256",
        string extra = "") =>
        QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["scope"] = scope,
            ["resource"] = resource,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = method,
            ["state"] = "the-state",
        }.Where(item => item.Value is not null)) + extra;

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path, TestAccount? account)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (account is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", account.Cookie);
        }
        return client.SendAsync(request, Cancellation);
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<JsonDocument>(new Uri(path, UriKind.Relative), Cancellation))!;

    private static void AssertAsksAgain(HttpResponseMessage response) =>
        Assert.StartsWith(
            "/assistants/connect#request=",
            response.Headers.Location!.OriginalString,
            StringComparison.Ordinal);

    private static async Task<string> StartAsync(HttpClient client, string path, TestAccount account)
    {
        using HttpResponseMessage response = await GetAsync(client, path, account);
        AssertAsksAgain(response);
        return Uri.UnescapeDataString(response.Headers.Location!.OriginalString.Split("#request=")[1]);
    }

    private static Task<JsonDocument> ReviewAsync(HttpClient client, TestAccount account, string request) =>
        AssistantTestInstance.SendAsync(
            client,
            AssistantTestInstance.Mutation(
                account, HttpMethod.Post, "/api/v1/account/assistant-requests/review", new { request }),
            HttpStatusCode.OK,
            Cancellation);

    private static HttpRequestMessage Answer(
        TestAccount account,
        string request,
        bool allow,
        string[] permissions,
        string password)
    {
        HttpRequestMessage message = AssistantTestInstance.Mutation(
            account,
            HttpMethod.Post,
            "/api/v1/account/assistant-requests/answer",
            new { request, allow, permissions, expiresInDays = 90, password });
        message.Headers.TryAddWithoutValidation(
            IdentityAccessWebApplicationFactory.TestAddressHeader,
            $"198.51.100.{Interlocked.Increment(ref lastAddress)}");
        return message;
    }

    private static Task<JsonDocument> AnswerAsync(
        HttpClient client,
        TestAccount account,
        string request,
        bool allow,
        string[]? permissions = null) =>
        AssistantTestInstance.SendAsync(
            client,
            Answer(account, request, allow, permissions ?? BooksOnly, AssistantTestInstance.OwnerPassword),
            HttpStatusCode.OK,
            Cancellation);

    private static async Task AssertAnswerAsync(
        HttpClient client,
        TestAccount account,
        string request,
        HttpStatusCode expected,
        string[]? permissions = null,
        string password = AssistantTestInstance.OwnerPassword)
    {
        using JsonDocument _ = await AssistantTestInstance.SendAsync(
            client,
            Answer(account, request, allow: true, permissions ?? BooksOnly, password),
            expected,
            Cancellation);
    }

    private static async Task<Uri> AllowAsync(
        HttpClient client,
        TestAccount account,
        string sealedRequest,
        string[] permissions)
    {
        using JsonDocument allowed = await AnswerAsync(client, account, sealedRequest, allow: true, permissions);
        using HttpResponseMessage finished = await GetAsync(
            client, allowed.RootElement.GetProperty("continueAt").GetString()!, account);
        return finished.Headers.Location!;
    }

    private async Task<string> SignInAsync(HttpClient client, string verifier, string[] permissions)
    {
        string sealedRequest = await StartAsync(
            client, Authorize(NativeOAuthFlow.CreateCodeChallenge(verifier)), instance.Owner);
        Uri finished = await AllowAsync(client, instance.Owner, sealedRequest, permissions);
        return QueryHelpers.ParseQuery(finished.Query)["code"].ToString();
    }

    private static HttpRequestMessage Exchange(string code, string verifier, string clientId, string resource) =>
        new(HttpMethod.Post, "/connect/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = clientId,
                ["code"] = code,
                ["code_verifier"] = verifier,
                ["redirect_uri"] = WebReturn,
                ["resource"] = resource,
            }),
        };

    private static async Task<TokenResponse> ExchangeAsync(HttpClient client, string code, string verifier)
    {
        using HttpRequestMessage request = Exchange(code, verifier, WebClient, Resource);
        using HttpResponseMessage response = await client.SendAsync(request, Cancellation);
        return await NativeOAuthFlow.ReadTokenResponseAsync(response, Cancellation);
    }

    private static async Task<string> ExchangeErrorAsync(
        HttpClient client,
        string code,
        string verifier,
        string clientId = WebClient,
        string resource = Resource)
    {
        using HttpRequestMessage request = Exchange(code, verifier, clientId, resource);
        using HttpResponseMessage response = await client.SendAsync(request, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return await NativeOAuthFlow.ReadTokenErrorAsync(response, Cancellation);
    }

    private static Task<HttpResponseMessage> SendRefreshAsync(HttpClient client, string refreshToken) =>
        client.SendAsync(
            new HttpRequestMessage(HttpMethod.Post, "/connect/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = WebClient,
                    ["refresh_token"] = refreshToken,
                    ["resource"] = Resource,
                }),
            },
            Cancellation);

    private static async Task<TokenResponse> RefreshAsync(HttpClient client, string refreshToken)
    {
        using HttpResponseMessage response = await SendRefreshAsync(client, refreshToken);
        return await NativeOAuthFlow.ReadTokenResponseAsync(response, Cancellation);
    }

    private static async Task<IReadOnlyList<JsonElement>> ListAsync(HttpClient client, TestAccount account)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/account/assistant-connections");
        request.Headers.TryAddWithoutValidation("Cookie", account.Cookie);
        using JsonDocument body = await AssistantTestInstance.SendAsync(
            client, request, HttpStatusCode.OK, Cancellation);
        return [.. body.RootElement.GetProperty("items").EnumerateArray().Select(item => item.Clone())];
    }

    private async Task AssertEndsWhileAsync(
        TokenResponse tokens,
        string breakSql,
        string repairSql,
        Guid id)
    {
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(tokens.AccessToken));
        await instance.ExecuteSqlAsync(breakSql, ("id", id));
        Assert.Equal(HttpStatusCode.Unauthorized, await instance.ListToolsStatusAsync(tokens.AccessToken));
        await instance.ExecuteSqlAsync(repairSql, ("id", id));
        Assert.Equal(HttpStatusCode.OK, await instance.ListToolsStatusAsync(tokens.AccessToken));
    }
}
