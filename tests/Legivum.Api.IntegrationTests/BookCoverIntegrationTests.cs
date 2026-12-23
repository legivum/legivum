using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using SkiaSharp;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class BookCoverIntegrationTests : IAsyncLifetime
{
    private readonly IdentityAccessWebApplicationFactory factory = new();
    private static readonly string[] CoverAuthors = ["Cover Author"];

    public ValueTask InitializeAsync() => factory.InitializeAsync();

    public ValueTask DisposeAsync() => factory.DisposeAsync();

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PrivateCover_EnforcesAuthorizationRevisionReplayAndRemoval()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid entryId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        string path = $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}/cover";
        byte[] redPng = CreatePng(SKColors.Red);

        using (HttpResponseMessage anonymous = await GetAsync(client, path, null, timeout.Token))
        {
            await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized,
                "legivum.media.cover_unauthorized", timeout.Token);
        }
        using (HttpResponseMessage missing = await GetAsync(client, path, cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
            AssertPrivateHeaders(missing);
            using JsonDocument body = await ReadJsonAsync(missing, timeout.Token);
            Assert.Equal(0, body.RootElement.GetProperty("revision").GetInt64());
            Assert.False(body.RootElement.GetProperty("present").GetBoolean());
            Assert.True(body.RootElement.GetProperty("canEdit").GetBoolean());
        }
        using (HttpResponseMessage noContent = await GetAsync(client, path + "/content", cookie, timeout.Token))
        {
            await AssertProblemAsync(noContent, HttpStatusCode.NotFound,
                "legivum.media.cover_not_found", timeout.Token);
        }

        using (HttpResponseMessage missingCsrf = await PutAsync(client, path, cookie, null,
                   Guid.NewGuid(), 0, redPng, "image/png", timeout.Token))
        {
            await AssertProblemAsync(missingCsrf, HttpStatusCode.BadRequest,
                "legivum.media.cover_csrf_invalid", timeout.Token);
        }
        using (HttpResponseMessage wrongType = await PutAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 0, redPng, "image/svg+xml", timeout.Token))
        {
            await AssertProblemAsync(wrongType, HttpStatusCode.UnsupportedMediaType,
                "legivum.http.status_415", timeout.Token);
        }
        using (HttpResponseMessage invalid = await PutAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 0, "<svg/>"u8.ToArray(), "image/png", timeout.Token))
        {
            await AssertProblemAsync(invalid, HttpStatusCode.UnprocessableEntity,
                "legivum.media.cover_image_invalid", timeout.Token);
        }

        Guid uploadId = Guid.NewGuid();
        using (HttpResponseMessage uploaded = await PutAsync(client, path, cookie, csrf,
                   uploadId, 0, redPng, "image/png", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
            AssertPrivateHeaders(uploaded);
            using JsonDocument body = await ReadJsonAsync(uploaded, timeout.Token);
            Assert.Equal(1, body.RootElement.GetProperty("revision").GetInt64());
            Assert.True(body.RootElement.GetProperty("present").GetBoolean());
        }
        using (HttpResponseMessage content = await GetAsync(client, path + "/content", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, content.StatusCode);
            AssertPrivateHeaders(content);
            Assert.Equal("image/jpeg", content.Content.Headers.ContentType?.MediaType);
            byte[] bytes = await content.Content.ReadAsByteArrayAsync(timeout.Token);
            Assert.True(bytes.Length > 2);
            Assert.Equal(0xff, bytes[0]);
            Assert.Equal(0xd8, bytes[1]);
        }
        using (HttpResponseMessage replay = await PutAsync(client, path, cookie, csrf,
                   uploadId, 0, redPng, "image/png", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            using JsonDocument body = await ReadJsonAsync(replay, timeout.Token);
            Assert.Equal(1, body.RootElement.GetProperty("revision").GetInt64());
        }
        using (HttpResponseMessage changedReplay = await PutAsync(client, path, cookie, csrf,
                   uploadId, 0, CreatePng(SKColors.Blue), "image/png", timeout.Token))
        {
            await AssertProblemAsync(changedReplay, HttpStatusCode.Conflict,
                "legivum.media.cover_revision_conflict", timeout.Token);
        }
        using (HttpResponseMessage stale = await PutAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 0, redPng, "image/png", timeout.Token))
        {
            await AssertProblemAsync(stale, HttpStatusCode.Conflict,
                "legivum.media.cover_revision_conflict", timeout.Token);
        }

        await SetRoleAsync(libraryId, accountId, "Viewer", timeout.Token);
        using (HttpResponseMessage viewer = await GetAsync(client, path, cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, viewer.StatusCode);
            using JsonDocument body = await ReadJsonAsync(viewer, timeout.Token);
            Assert.False(body.RootElement.GetProperty("canEdit").GetBoolean());
            Assert.True(body.RootElement.GetProperty("present").GetBoolean());
        }
        using (HttpResponseMessage denied = await DeleteAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 1, timeout.Token))
        {
            await AssertProblemAsync(denied, HttpStatusCode.Forbidden,
                "legivum.media.cover_edit_forbidden", timeout.Token);
        }
        await SetRoleAsync(libraryId, accountId, "Owner", timeout.Token);
        Guid removeId = Guid.NewGuid();
        using (HttpResponseMessage removed = await DeleteAsync(client, path, cookie, csrf,
                   removeId, 1, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
            using JsonDocument body = await ReadJsonAsync(removed, timeout.Token);
            Assert.Equal(2, body.RootElement.GetProperty("revision").GetInt64());
            Assert.False(body.RootElement.GetProperty("present").GetBoolean());
        }
        using (HttpResponseMessage replayRemove = await DeleteAsync(client, path, cookie, csrf,
                   removeId, 1, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, replayRemove.StatusCode);
            using JsonDocument body = await ReadJsonAsync(replayRemove, timeout.Token);
            Assert.Equal(2, body.RootElement.GetProperty("revision").GetInt64());
        }
        using (HttpResponseMessage tombstone = await GetAsync(client, path, cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, tombstone.StatusCode);
            using JsonDocument body = await ReadJsonAsync(tombstone, timeout.Token);
            Assert.Equal(2, body.RootElement.GetProperty("revision").GetInt64());
            Assert.False(body.RootElement.GetProperty("present").GetBoolean());
        }
        // A generated design shares the cover revision and replay rules.
        Guid designId = Guid.NewGuid();
        using (HttpResponseMessage designed = await PutDesignAsync(client, path, cookie, csrf,
                   designId, 2, "band:3", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, designed.StatusCode);
            AssertPrivateHeaders(designed);
            using JsonDocument body = await ReadJsonAsync(designed, timeout.Token);
            Assert.Equal(3, body.RootElement.GetProperty("revision").GetInt64());
            Assert.False(body.RootElement.GetProperty("present").GetBoolean());
            Assert.Equal("band:3", body.RootElement.GetProperty("design").GetString());
        }
        using (HttpResponseMessage replayDesign = await PutDesignAsync(client, path, cookie, csrf,
                   designId, 2, "band:3", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, replayDesign.StatusCode);
            using JsonDocument body = await ReadJsonAsync(replayDesign, timeout.Token);
            Assert.Equal(3, body.RootElement.GetProperty("revision").GetInt64());
        }
        using (HttpResponseMessage changedDesignReplay = await PutDesignAsync(client, path, cookie, csrf,
                   designId, 2, "band:4", timeout.Token))
        {
            await AssertProblemAsync(changedDesignReplay, HttpStatusCode.Conflict,
                "legivum.media.cover_revision_conflict", timeout.Token);
        }
        foreach (string invalidDesign in new[] { "band:16", "neon:1", "band:03", "band", ":1", "BAND:1" })
        {
            using HttpResponseMessage rejected = await PutDesignAsync(client, path, cookie, csrf,
                Guid.NewGuid(), 3, invalidDesign, timeout.Token);
            await AssertProblemAsync(rejected, HttpStatusCode.BadRequest,
                "legivum.media.cover_design_invalid", timeout.Token);
        }
        using (HttpResponseMessage staleDesign = await PutDesignAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 2, "rules:1", timeout.Token))
        {
            await AssertProblemAsync(staleDesign, HttpStatusCode.Conflict,
                "legivum.media.cover_revision_conflict", timeout.Token);
        }
        using (HttpResponseMessage designMetadata = await GetAsync(client, path, cookie, timeout.Token))
        {
            using JsonDocument body = await ReadJsonAsync(designMetadata, timeout.Token);
            Assert.Equal("band:3", body.RootElement.GetProperty("design").GetString());
        }
        Guid copyId;
        using (HttpResponseMessage books = await GetAsync(client,
                   $"/api/v1/libraries/{libraryId:D}/books", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, books.StatusCode);
            using JsonDocument body = await ReadJsonAsync(books, timeout.Token);
            JsonElement book = body.RootElement.GetProperty("items")[0];
            Assert.Equal("band:3", book.GetProperty("coverDesign").GetString());
            copyId = book.GetProperty("id").GetGuid();
        }
        using (HttpResponseMessage copy = await GetAsync(client,
                   $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, copy.StatusCode);
            using JsonDocument body = await ReadJsonAsync(copy, timeout.Token);
            Assert.Equal("band:3", body.RootElement.GetProperty("coverDesign").GetString());
        }
        using (HttpResponseMessage search = await GetAsync(client, "/api/v1/search/books", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, search.StatusCode);
            using JsonDocument body = await ReadJsonAsync(search, timeout.Token);
            Assert.Equal("band:3",
                body.RootElement.GetProperty("items")[0].GetProperty("coverDesign").GetString());
        }
        await SetRoleAsync(libraryId, accountId, "Viewer", timeout.Token);
        using (HttpResponseMessage viewerDesign = await PutDesignAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 3, "rules:1", timeout.Token))
        {
            await AssertProblemAsync(viewerDesign, HttpStatusCode.Forbidden,
                "legivum.media.cover_edit_forbidden", timeout.Token);
        }
        await SetRoleAsync(libraryId, accountId, "Owner", timeout.Token);
        using (HttpResponseMessage reset = await PutDesignAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 3, null, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
            using JsonDocument body = await ReadJsonAsync(reset, timeout.Token);
            Assert.Equal(4, body.RootElement.GetProperty("revision").GetInt64());
            Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("design").ValueKind);
        }

        // A replayed upload answers with the design it was saved under.
        using (HttpResponseMessage redesigned = await PutDesignAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 4, "rules:2", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, redesigned.StatusCode);
        }
        Guid photoId = Guid.NewGuid();
        using (HttpResponseMessage photo = await PutAsync(client, path, cookie, csrf,
                   photoId, 5, redPng, "image/png", timeout.Token))
        {
            using JsonDocument body = await ReadJsonAsync(photo, timeout.Token);
            Assert.Equal(6, body.RootElement.GetProperty("revision").GetInt64());
            Assert.Equal("rules:2", body.RootElement.GetProperty("design").GetString());
        }
        using (HttpResponseMessage photoReplay = await PutAsync(client, path, cookie, csrf,
                   photoId, 5, redPng, "image/png", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, photoReplay.StatusCode);
            using JsonDocument body = await ReadJsonAsync(photoReplay, timeout.Token);
            Assert.Equal(6, body.RootElement.GetProperty("revision").GetInt64());
            Assert.Equal("rules:2", body.RootElement.GetProperty("design").GetString());
        }
        using (HttpResponseMessage strangerDesign = await PutDesignAsync(client,
                   $"/api/v1/libraries/{Guid.NewGuid():D}/catalog-entries/{entryId:D}/cover",
                   cookie, csrf, Guid.NewGuid(), 0, "band:1", timeout.Token))
        {
            await AssertProblemAsync(strangerDesign, HttpStatusCode.NotFound,
                "legivum.media.cover_not_found", timeout.Token);
        }

        using (HttpResponseMessage hidden = await GetAsync(client,
                   $"/api/v1/libraries/{Guid.NewGuid():D}/catalog-entries/{entryId:D}/cover",
                   cookie, timeout.Token))
        {
            await AssertProblemAsync(hidden, HttpStatusCode.NotFound,
                "legivum.media.cover_not_found", timeout.Token);
        }
    }

    private async Task<(Guid AccountId, string Cookie, string Csrf)> CompleteSetupAsync(
        HttpClient client, CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/setup/complete",
            new { credential, username = "CoverOwner", password = "correct horse battery staple 2026" },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (body.RootElement.GetProperty("accountId").GetGuid(), cookie,
            Assert.IsType<string>(body.RootElement.GetProperty("csrfToken").GetString()));
    }

    private static async Task<Guid> CreateLibraryAsync(HttpClient client, string cookie, string csrf,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/libraries")
        {
            Content = JsonContent.Create(new { name = "Private covers" }),
        };
        AddHeaders(request, cookie, csrf, Guid.NewGuid());
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> AddBookAsync(HttpClient client, Guid libraryId, string cookie, string csrf,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/libraries/{libraryId:D}/books")
        {
            Content = JsonContent.Create(new
            {
                title = "Private cover title",
                authors = CoverAuthors,
                format = "Print",
                copyMedium = "Physical",
            }),
        };
        AddHeaders(request, cookie, csrf, Guid.NewGuid());
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("catalogEntryId").GetGuid();
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string? cookie,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie is not null) request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string path, string cookie,
        string? csrf, Guid operationId, long revision, byte[] bytes, string mediaType,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"{path}?expectedRevision={revision}")
        {
            Content = new ByteArrayContent(bytes),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        AddHeaders(request, cookie, csrf, operationId);
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> PutDesignAsync(HttpClient client, string path, string cookie,
        string csrf, Guid operationId, long revision, string? design, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"{path}/design?expectedRevision={revision}")
        {
            Content = JsonContent.Create(new { design }),
        };
        AddHeaders(request, cookie, csrf, operationId);
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, string path, string cookie,
        string csrf, Guid operationId, long revision, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, $"{path}?expectedRevision={revision}");
        AddHeaders(request, cookie, csrf, operationId);
        return client.SendAsync(request, cancellationToken);
    }

    private static void AddHeaders(HttpRequestMessage request, string cookie, string? csrf, Guid operationId)
    {
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", operationId.ToString("D"));
        if (csrf is not null) request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
    }

    private async Task SetRoleAsync(Guid libraryId, Guid accountId, string role,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE libraries.library_memberships
            SET role = @role
            WHERE library_id = @library_id AND account_id = @account_id;
            """;
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("role", role);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static byte[] CreatePng(SKColor color, int width = 16, int height = 16)
    {
        using var image = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(image)) canvas.Clear(color);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static void AssertPrivateHeaders(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Cross-Origin-Resource-Policy")));
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status,
        string code, CancellationToken cancellationToken)
    {
        Assert.Equal(status, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        Assert.IsType<JsonDocument>(await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));
}
