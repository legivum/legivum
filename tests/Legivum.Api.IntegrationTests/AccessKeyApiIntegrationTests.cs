using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// What an access key can do at the ordinary API: only what an endpoint says
// itself, and only with the permissions it names.
public sealed partial class AccessKeyApiIntegrationTests(AssistantTestInstance instance)
    : IClassFixture<AssistantTestInstance>
{
    private const string Root = "/api/v1/programs";
    private static readonly string[] Bookmark = ["reading:read", "sessions:write", "lists:read"];
    private static readonly string[] BookmarkWithPage = [.. Bookmark, "reading:write"];
    private static readonly string[] Books = ["books:read"];
    private static readonly string[] Lists = ["lists:read"];

    // Opening another endpoint means adding it here on purpose. Look first at
    // every field of its answer, and at what somebody with a stolen key gains.
    private static readonly string[] Opened =
    [
        "GET /api/v1/libraries: books:read",
        "GET /api/v1/programs/books/{bookId:guid}: books:read",
        "GET /api/v1/programs/books: books:read",
        "GET /api/v1/programs/readings: reading:read",
        "GET /api/v1/programs/session: reading:read",
        "GET /api/v1/programs/to-read: lists:read",
        "POST /api/v1/programs/books/{bookId:guid}/progress: reading:write reading:read",
        "POST /api/v1/programs/session/start: sessions:write reading:read",
        "POST /api/v1/programs/session/stop: sessions:write reading:read",
        "POST /api/v1/programs/sessions: sessions:write reading:read",
    ];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task EveryEndpoint_RefusesTheStrongestKey_UnlessItIsOpened()
    {
        RouteEndpoint[] endpoints = ReadEndpoints();
        Assert.True(endpoints.Length > 80, $"Only {endpoints.Length} endpoints were found.");
        Assert.Equal(
            Opened.Order(StringComparer.Ordinal),
            endpoints
                .Where(endpoint => OpeningOf(endpoint) is not null)
                .Select(endpoint =>
                    $"{MethodOf(endpoint)} {endpoint.RoutePattern.RawText}: " +
                    string.Join(' ', OpeningOf(endpoint)!.Permissions))
                .Order(StringComparer.Ordinal));
        Assert.All(
            endpoints.Where(endpoint => OpeningOf(endpoint) is not null),
            endpoint =>
            {
                Assert.StartsWith("/api/v1/", endpoint.RoutePattern.RawText, StringComparison.Ordinal);
                Assert.Subset(AccessPermissions.All.ToHashSet(), OpeningOf(endpoint)!.Permissions.ToHashSet());
            });

        using HttpClient client = instance.CreateClient();
        foreach (RouteEndpoint[] some in endpoints
            .Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/api", StringComparison.Ordinal))
            .Chunk(50))
        {
            // One key has room for 120 requests a minute.
            TestKey key = await instance.MintKeyAsync(instance.Owner, AccessPermissions.All);
            foreach (RouteEndpoint endpoint in some)
            {
                string path = PathOf(endpoint);
                using HttpRequestMessage request = WithKey(key, new HttpMethod(MethodOf(endpoint)), path, new { });
                using HttpResponseMessage response = await client.SendAsync(request, Cancellation);
                string body = await response.Content.ReadAsStringAsync(Cancellation);
                if (OpeningOf(endpoint) is null)
                {
                    Assert.True(
                        response.StatusCode == HttpStatusCode.Forbidden &&
                        body.Contains("legivum.programs.closed_to_keys", StringComparison.Ordinal),
                        $"{MethodOf(endpoint)} {path} answered {response.StatusCode}: {body}");
                }
                else
                {
                    Assert.False(
                        response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized,
                        $"{MethodOf(endpoint)} {path} answered {response.StatusCode}: {body}");
                }
            }
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OpenedEndpoint_NeedsEachPermissionItNames()
    {
        using HttpClient client = instance.CreateClient();
        foreach (RouteEndpoint endpoint in ReadEndpoints().Where(endpoint => OpeningOf(endpoint) is not null))
        {
            foreach (string missing in OpeningOf(endpoint)!.Permissions)
            {
                TestKey key = await instance.MintKeyAsync(
                    instance.Owner,
                    [.. AccessPermissions.All.Where(name => name != missing)]);
                using JsonDocument refused = await AssistantTestInstance.SendAsync(
                    client,
                    WithKey(key, new HttpMethod(MethodOf(endpoint)), PathOf(endpoint), new { }),
                    HttpStatusCode.Forbidden,
                    Cancellation);
                Assert.Equal("legivum.programs.permission_missing", CodeOf(refused));
                Assert.Contains(missing, refused.RootElement.GetProperty("title").GetString()!, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Key_IsNeverMixedWithAnotherIdentity_AndStopsWhenItEnds()
    {
        using HttpClient client = instance.CreateClient();
        TestKey key = await instance.MintKeyAsync(instance.Guest, AccessPermissions.All);
        foreach (string path in new[] { "/api/v1/libraries", Root + "/books", "/api/v1/auth/me" })
        {
            HttpRequestMessage both = WithKey(key, HttpMethod.Get, path);
            both.Headers.TryAddWithoutValidation("Cookie", instance.Owner.Cookie);
            await AssertProblemAsync(client, both, HttpStatusCode.BadRequest, "legivum.programs.two_identities");
        }

        HttpRequestMessage twoHeaders = new(HttpMethod.Get, "/api/v1/libraries");
        twoHeaders.Headers.TryAddWithoutValidation("Authorization", ["Bearer something", $"Bearer {key.Token}"]);
        await AssertProblemAsync(client, twoHeaders, HttpStatusCode.Unauthorized, "legivum.programs.key_invalid");
        using (HttpRequestMessage inAddress = new(HttpMethod.Get, $"{Root}/books?access_token={key.Token}"))
        {
            await AssertProblemAsync(client, inAddress, HttpStatusCode.Unauthorized, "legivum.programs.key_required");
        }

        // The app's own session has the rest of the API and is not changed by this.
        await AssertProblemAsync(
            client,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Get, Root + "/books"),
            HttpStatusCode.Unauthorized,
            "legivum.programs.key_required");
        using (await AssistantTestInstance.SendAsync(
            client,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Get, "/api/v1/libraries"),
            HttpStatusCode.OK,
            Cancellation))
        {
        }

        TestKey expired = await instance.MintKeyAsync(
            instance.Owner, Books, age: TimeSpan.FromDays(8), lifetime: TimeSpan.FromDays(7));
        await AssertProblemAsync(
            client,
            WithKey(expired, HttpMethod.Get, "/api/v1/libraries"),
            HttpStatusCode.Unauthorized,
            "legivum.programs.key_invalid");
        await instance.ExecuteSqlAsync(
            "UPDATE identity.access_keys SET revoked_at = now() WHERE id = @id", ("id", key.Id));
        await AssertProblemAsync(
            client,
            WithKey(key, HttpMethod.Get, "/api/v1/libraries"),
            HttpStatusCode.Unauthorized,
            "legivum.programs.key_invalid");
        await AssertProblemAsync(
            client,
            WithKey(key, HttpMethod.Delete, $"/api/v1/account/access-keys/{key.Id:D}"),
            HttpStatusCode.Unauthorized,
            "legivum.programs.key_invalid");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Books_FollowTheMembershipsAndShowNoNoteOrPlace()
    {
        using HttpClient client = instance.CreateClient();
        // Also a key that may see notes and places gets none here.
        TestKey owner = await instance.MintKeyAsync(instance.Owner, AccessPermissions.All);
        TestKey guest = await instance.MintKeyAsync(instance.Guest, Books);

        using JsonDocument libraries = await GetAsync(client, owner, "/api/v1/libraries");
        Assert.Equal(2, libraries.RootElement.GetProperty("items").GetArrayLength());
        AssertFields(
            libraries.RootElement.GetProperty("items")[0],
            "activeBookCount", "createdAt", "description", "id", "isVisibleOnProfile", "joinedAt", "name", "role");

        using JsonDocument all = await GetAsync(client, owner, Root + "/books?sort=title&limit=50");
        Assert.Equal(2, all.RootElement.GetProperty("totalCount").GetInt32());
        AssertFields(
            all.RootElement.GetProperty("items")[0],
            "authors", "bookId", "format", "isbn", "libraryId", "subtitle", "title", "translators");
        using JsonDocument one = await GetAsync(client, owner, $"{Root}/books/{instance.PrivateBook.CopyId:D}");
        AssertFields(
            one.RootElement,
            "authors", "bookId", "durationSeconds", "format", "isArchived", "isbn", "language", "libraryId",
            "pageCount", "publicationYear", "publisher", "subtitle", "title", "translators");
        Assert.Equal(436, one.RootElement.GetProperty("pageCount").GetInt32());

        using JsonDocument shared = await GetAsync(client, guest, Root + "/books");
        Assert.Equal(
            instance.SharedBook.CopyId,
            Assert.Single(shared.RootElement.GetProperty("items").EnumerateArray()).GetProperty("bookId").GetGuid());
        await AssertProblemAsync(
            client,
            WithKey(guest, HttpMethod.Get, $"{Root}/books/{instance.PrivateBook.CopyId:D}"),
            HttpStatusCode.NotFound,
            "legivum.programs.book_not_found");
        foreach (string wrong in new[] { "limit=0", "limit=51", "sort=secret", "cursor=x", "query=a" })
        {
            await AssertProblemAsync(
                client,
                WithKey(guest, HttpMethod.Get, $"{Root}/books?{wrong}"),
                HttpStatusCode.BadRequest,
                "legivum.programs.invalid");
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Bookmark_ListsTimesAndNotesThePage_WithoutSeeingNotes()
    {
        using HttpClient client = instance.CreateClient();
        TestKey bookmark = await instance.MintKeyAsync(instance.Owner, BookmarkWithPage);
        // Refused changes use up the room of a key as well, so they have their own.
        TestKey refused = await instance.MintKeyAsync(instance.Owner, Bookmark);
        Guid bookId = instance.PrivateBook.CopyId;
        await AssertProblemAsync(
            client,
            WithKey(refused, HttpMethod.Post, Root + "/session/start", new { bookId }),
            HttpStatusCode.Conflict,
            "legivum.programs.not_reading");
        await AsOwnerAsync(client, "/api/v1/readings", new
        {
            targetKind = "LibraryCatalogEntry",
            targetId = instance.PrivateBook.CatalogEntryId,
            copyId = bookId,
        });
        await AsOwnerAsync(client, "/api/v1/to-read/entries", new { title = "Tutunamayanlar", note = "Ask Leyla" });

        using JsonDocument toRead = await GetAsync(client, bookmark, Root + "/to-read");
        JsonElement entry = Assert.Single(toRead.RootElement.GetProperty("items").EnumerateArray());
        AssertFields(entry, "author", "bookId", "readingNow", "title");
        Assert.False(entry.GetProperty("readingNow").GetBoolean());
        TestKey listOnly = await instance.MintKeyAsync(instance.Owner, Lists);
        using JsonDocument withoutReadings = await GetAsync(client, listOnly, Root + "/to-read");
        Assert.Equal(
            JsonValueKind.Null,
            withoutReadings.RootElement.GetProperty("items")[0].GetProperty("readingNow").ValueKind);

        using JsonDocument noted = await PostAsync(client, bookmark, $"{Root}/books/{bookId:D}/progress", new { page = 84 });
        Assert.True(noted.RootElement.GetProperty("changed").GetBoolean());
        using JsonDocument again = await PostAsync(client, bookmark, $"{Root}/books/{bookId:D}/progress", new { page = 84 });
        Assert.False(again.RootElement.GetProperty("changed").GetBoolean());
        await AssertProblemAsync(
            client,
            WithKey(bookmark, HttpMethod.Post, $"{Root}/books/{bookId:D}/progress", new { page = 0 }),
            HttpStatusCode.BadRequest,
            "legivum.programs.invalid");
        using JsonDocument readings = await GetAsync(client, bookmark, Root + "/readings");
        JsonElement reading = Assert.Single(readings.RootElement.GetProperty("items").EnumerateArray());
        AssertFields(reading, "authors", "bookId", "progress", "startedOn", "status", "title");
        Assert.Equal(84m, reading.GetProperty("progress").GetProperty("value").GetDecimal());

        // The owner started the timer in the app, with a note.
        using JsonDocument running = await AsOwnerAsync(client, "/api/v1/reading-sessions", new
        {
            readingId = (Guid?)null,
            timeZoneId = "UTC",
            utcOffsetMinutes = 0,
            note = "On the ferry",
        });
        using JsonDocument adopted = await PostAsync(client, bookmark, Root + "/session/start", new { bookId });
        Assert.False(adopted.RootElement.GetProperty("changed").GetBoolean());
        JsonElement session = adopted.RootElement.GetProperty("session");
        AssertFields(session, "bookId", "bookTitle", "durationSeconds", "endedAt", "sessionId", "startedAt");
        Guid sessionId = session.GetProperty("sessionId").GetGuid();
        Assert.Equal(running.RootElement.GetProperty("id").GetGuid(), sessionId);

        // A late request names another session and leaves this one alone.
        await AssertProblemAsync(
            client,
            WithKey(bookmark, HttpMethod.Post, Root + "/session/stop", new { sessionId = Guid.NewGuid() }),
            HttpStatusCode.Conflict,
            "legivum.programs.no_session");
        await AssertProblemAsync(
            client,
            WithKey(bookmark, HttpMethod.Post, Root + "/session/stop", new
            {
                sessionId,
                endedAt = DateTimeOffset.UtcNow.AddHours(1),
            }),
            HttpStatusCode.BadRequest,
            "legivum.programs.invalid");
        DateTimeOffset endedAt = session.GetProperty("startedAt").GetDateTimeOffset();
        using JsonDocument stopped = await PostAsync(client, bookmark, Root + "/session/stop", new { sessionId, endedAt });
        Assert.True(stopped.RootElement.GetProperty("changed").GetBoolean());
        Assert.Equal(0, stopped.RootElement.GetProperty("session").GetProperty("durationSeconds").GetInt64());
        using JsonDocument repeated = await PostAsync(client, bookmark, Root + "/session/stop", new { sessionId });
        Assert.False(repeated.RootElement.GetProperty("changed").GetBoolean());
        Assert.Equal(
            "On the ferry",
            await instance.ScalarAsync<string>("SELECT note FROM reading.sessions WHERE id = @id", ("id", sessionId)));
        using JsonDocument idle = await GetAsync(client, bookmark, Root + "/session");
        Assert.Equal(JsonValueKind.Null, idle.RootElement.GetProperty("session").ValueKind);

        // Begun while the device was offline, and sent twice.
        var begun = new { bookId, sessionId = Guid.NewGuid(), startedAt = DateTimeOffset.UtcNow.AddMinutes(-20) };
        using JsonDocument late = await PostAsync(client, bookmark, Root + "/session/start", begun);
        Assert.True(late.RootElement.GetProperty("changed").GetBoolean());
        Assert.Equal(begun.sessionId, late.RootElement.GetProperty("session").GetProperty("sessionId").GetGuid());
        using JsonDocument ended = await PostAsync(client, bookmark, Root + "/session/stop", new
        {
            begun.sessionId,
            endedAt = begun.startedAt.AddMinutes(15),
        });
        Assert.Equal(900, ended.RootElement.GetProperty("session").GetProperty("durationSeconds").GetInt64());
        using JsonDocument lateAgain = await PostAsync(client, bookmark, Root + "/session/start", begun);
        Assert.False(lateAgain.RootElement.GetProperty("changed").GetBoolean());
        foreach (double hours in new[] { -25, 1 })
        {
            await AssertProblemAsync(
                client,
                WithKey(refused, HttpMethod.Post, Root + "/session/start", new
                {
                    sessionId = Guid.NewGuid(),
                    startedAt = DateTimeOffset.UtcNow.AddHours(hours),
                }),
                HttpStatusCode.BadRequest,
                "legivum.programs.invalid");
        }

        // Timed while the device was offline, and handed in twice.
        var offline = new
        {
            sessionId = Guid.NewGuid(),
            bookId,
            startedAt = DateTimeOffset.UtcNow.AddHours(-2),
            endedAt = DateTimeOffset.UtcNow.AddHours(-1),
        };
        using JsonDocument handedIn = await PostAsync(client, bookmark, Root + "/sessions", offline);
        Assert.True(handedIn.RootElement.GetProperty("changed").GetBoolean());
        Assert.Equal(3600, handedIn.RootElement.GetProperty("session").GetProperty("durationSeconds").GetInt64());
        Assert.Equal(bookId, handedIn.RootElement.GetProperty("session").GetProperty("bookId").GetGuid());
        using JsonDocument twice = await PostAsync(client, bookmark, Root + "/sessions", offline);
        Assert.False(twice.RootElement.GetProperty("changed").GetBoolean());
        await AssertProblemAsync(
            client,
            WithKey(refused, HttpMethod.Post, Root + "/sessions", offline with
            {
                sessionId = Guid.NewGuid(),
                startedAt = DateTimeOffset.UtcNow.AddHours(-26),
            }),
            HttpStatusCode.BadRequest,
            "legivum.programs.invalid");

        // One entry for each change that happened, none for the others.
        Assert.Equal(
            "ProgressRecorded,SessionStopped,SessionStarted,SessionStopped,SessionRecorded",
            await instance.ScalarAsync<string>(
                """
                SELECT string_agg(reason, ',' ORDER BY occurred_at, id) FROM identity.security_audit_events
                WHERE resource_id = @id AND event = 'AssistantDataChanged' AND resource_type = 'AccessKey'
                """,
                ("id", bookmark.Id)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ClosedEndpoint_StaysClosed_HoweverTheRequestIsWritten()
    {
        using HttpClient client = instance.CreateClient();
        TestKey key = await instance.MintKeyAsync(instance.Owner, AccessPermissions.All);
        foreach (string path in new[]
        {
            "/API/v1/readings", "/api/V1/readings/", "/api/v1/%72eadings", "/api/v1/./readings", "/api/v1/nothing", "/api",
        })
        {
            await AssertProblemAsync(
                client, WithKey(key, HttpMethod.Get, path), HttpStatusCode.Forbidden, "legivum.programs.closed_to_keys");
        }
        // Another method at an open address.
        await AssertProblemAsync(
            client,
            WithKey(key, HttpMethod.Post, "/api/v1/libraries", new { name = "Mine" }),
            HttpStatusCode.Forbidden,
            "legivum.programs.closed_to_keys");

        foreach (string scheme in new[] { "bearer", "BEARER" })
        {
            HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/readings");
            request.Headers.TryAddWithoutValidation("Authorization", $"{scheme}   {key.Token}");
            await AssertProblemAsync(client, request, HttpStatusCode.Forbidden, "legivum.programs.closed_to_keys");
        }
        foreach (string value in new[] { $"Basic {key.Token}", key.Token, $"Bearer {key.Token.ToUpperInvariant()}", $"Bearer x {key.Token}" })
        {
            HttpRequestMessage request = new(HttpMethod.Get, Root + "/books");
            request.Headers.TryAddWithoutValidation("Authorization", value);
            await AssertProblemAsync(client, request, HttpStatusCode.Unauthorized, "legivum.programs.key_required");
            using HttpRequestMessage ordinary = new(HttpMethod.Get, "/api/v1/readings");
            ordinary.Headers.TryAddWithoutValidation("Authorization", value);
            using HttpResponseMessage response = await client.SendAsync(ordinary, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ViewersKey_ReachesNothingOfOtherLibrariesOrAccounts()
    {
        using HttpClient client = instance.CreateClient();
        TestKey owner = await instance.MintKeyAsync(instance.Owner, AccessPermissions.All);
        TestKey guest = await instance.MintKeyAsync(instance.Guest, AccessPermissions.All);
        using JsonDocument libraries = await GetAsync(client, guest, "/api/v1/libraries");
        JsonElement only = Assert.Single(libraries.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("Viewer", only.GetProperty("role").GetString());
        using JsonDocument elsewhere = await GetAsync(
            client, guest, $"{Root}/books?libraryId={instance.PrivateLibraryId:D}");
        Assert.Empty(elsewhere.RootElement.GetProperty("items").EnumerateArray());

        Guid privateBook = instance.PrivateBook.CopyId;
        foreach ((string path, object body) in new (string, object)[]
        {
            (Root + "/session/start", new { bookId = privateBook }),
            ($"{Root}/books/{privateBook:D}/progress", new { page = 5 }),
            (Root + "/sessions", new
            {
                sessionId = Guid.NewGuid(),
                bookId = privateBook,
                startedAt = DateTimeOffset.UtcNow.AddHours(-2),
                endedAt = DateTimeOffset.UtcNow.AddHours(-1),
            }),
        })
        {
            await AssertProblemAsync(
                client,
                WithKey(guest, HttpMethod.Post, path, body),
                HttpStatusCode.NotFound,
                "legivum.programs.book_not_found");
        }

        // A session of the owner, named by somebody else.
        var session = new
        {
            sessionId = Guid.NewGuid(),
            startedAt = DateTimeOffset.UtcNow.AddHours(-2),
            endedAt = DateTimeOffset.UtcNow.AddHours(-1),
        };
        using (await PostAsync(client, owner, Root + "/sessions", session))
        {
        }
        foreach ((string path, string code) in new[]
        {
            (Root + "/session/stop", "legivum.programs.no_session"),
            (Root + "/session/start", "legivum.programs.changed_meanwhile"),
            (Root + "/sessions", "legivum.programs.changed_meanwhile"),
        })
        {
            await AssertProblemAsync(
                client,
                WithKey(guest, HttpMethod.Post, path, session),
                HttpStatusCode.Conflict,
                code);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OneKey_IsLimited_InRequestsAndInChanges()
    {
        using HttpClient client = instance.CreateClient();
        TestKey busy = await instance.MintKeyAsync(instance.Guest, Bookmark);
        var codes = new List<HttpStatusCode>();
        for (int call = 0; call < 11; call++)
        {
            using HttpResponseMessage response = await client.SendAsync(
                WithKey(busy, HttpMethod.Post, Root + "/session/start", new { }), Cancellation);
            codes.Add(response.StatusCode);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                Assert.InRange(response.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
            }
        }
        Assert.Equal(10, codes.Count(code => code == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.TooManyRequests, codes[^1]);

        // The room is shared with the assistant endpoint. A window may turn over
        // on the way, so there is room for two.
        codes.Clear();
        for (int call = 0; call < 250; call++)
        {
            if (call % 2 == 0)
            {
                codes.Add(await instance.ListToolsStatusAsync(busy.Token));
                continue;
            }
            using HttpResponseMessage response = await client.SendAsync(
                WithKey(busy, HttpMethod.Get, Root + "/session"), Cancellation);
            codes.Add(response.StatusCode);
        }
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
    }

    private RouteEndpoint[] ReadEndpoints() =>
    [
        .. instance.Factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Distinct(),
    ];

    private static AccessKeyOpening? OpeningOf(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<AccessKeyOpening>();

    private static string MethodOf(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods[0] ?? "GET";

    private static string PathOf(RouteEndpoint endpoint) =>
        Parameter().Replace(endpoint.RoutePattern.RawText!, match =>
            match.Value.Contains(":int", StringComparison.Ordinal) ? "2026"
            : match.Value.Contains(":guid", StringComparison.Ordinal) ? Guid.NewGuid().ToString("D")
            : "x");

    private static HttpRequestMessage WithKey(
        TestKey key,
        HttpMethod method,
        string path,
        object? content = null)
    {
        var request = new HttpRequestMessage(method, path)
        {
            Content = content is null || method == HttpMethod.Get ? null : JsonContent.Create(content),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Token);
        return request;
    }

    private static Task<JsonDocument> GetAsync(HttpClient client, TestKey key, string path) =>
        AssistantTestInstance.SendAsync(client, WithKey(key, HttpMethod.Get, path), HttpStatusCode.OK, Cancellation);

    private static Task<JsonDocument> PostAsync(HttpClient client, TestKey key, string path, object content) =>
        AssistantTestInstance.SendAsync(
            client, WithKey(key, HttpMethod.Post, path, content), HttpStatusCode.OK, Cancellation);

    private Task<JsonDocument> AsOwnerAsync(HttpClient client, string path, object content) =>
        AssistantTestInstance.SendAsync(
            client,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Post, path, content),
            HttpStatusCode.Created,
            Cancellation);

    private static async Task AssertProblemAsync(
        HttpClient client,
        HttpRequestMessage request,
        HttpStatusCode status,
        string code)
    {
        using JsonDocument problem = await AssistantTestInstance.SendAsync(client, request, status, Cancellation);
        Assert.Equal(code, CodeOf(problem));
    }

    private static string? CodeOf(JsonDocument problem) =>
        problem.RootElement.GetProperty("code").GetString();

    private static void AssertFields(JsonElement element, params string[] names) =>
        Assert.Equal(names, element.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parameter();
}
