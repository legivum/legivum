using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using SkiaSharp;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryBookMetadataIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private static readonly string[] InitialAuthors = ["Initial Author"];

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PrivateCover_PreservesLibraryBoundaryRoleAndRevision()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var ownFactory = new IdentityAccessWebApplicationFactory();
        await ownFactory.InitializeAsync();
        using HttpClient client = ownFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(client, ownFactory, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, "Cover owner", timeout.Token);
        Guid otherLibraryId = await CreateLibraryAsync(client, cookie, csrf, "Other cover", timeout.Token);
        Guid entryId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        byte[] input;
        using (var bitmap = new SKBitmap(50, 80))
        {
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Red);
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 90);
            input = encoded.ToArray();
        }
        string path = $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}/cover";
        using (HttpResponseMessage initial = await GetCoverAsync(client, path, cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
            using JsonDocument body = await ReadJsonAsync(initial, timeout.Token);
            Assert.Equal(0, body.RootElement.GetProperty("revision").GetInt64());
            Assert.False(body.RootElement.GetProperty("present").GetBoolean());
        }
        Guid operationId = Guid.NewGuid();
        using (HttpResponseMessage upload = await PutCoverAsync(client, path, cookie, csrf, 0, operationId, input, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
            using JsonDocument body = await ReadJsonAsync(upload, timeout.Token);
            Assert.Equal(1, body.RootElement.GetProperty("revision").GetInt64());
        }
        using (HttpResponseMessage replay = await PutCoverAsync(client, path, cookie, csrf, 0, operationId, input, timeout.Token))
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using (HttpResponseMessage stale = await PutCoverAsync(client, path, cookie, csrf, 0, Guid.NewGuid(), input, timeout.Token))
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, "legivum.media.cover_revision_conflict", timeout.Token);
        using (HttpResponseMessage content = await GetCoverAsync(client, path + "/content", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, content.StatusCode);
            Assert.True(content.Headers.CacheControl?.NoStore);
            Assert.Equal("image/jpeg", content.Content.Headers.ContentType?.MediaType);
            byte[] jpeg = await content.Content.ReadAsByteArrayAsync(timeout.Token);
            Assert.Equal(0xff, jpeg[0]);
        }
        string wrongLibraryPath = $"/api/v1/libraries/{otherLibraryId:D}/catalog-entries/{entryId:D}/cover";
        using (HttpResponseMessage wrongLibrary = await GetCoverAsync(client, wrongLibraryPath, cookie, timeout.Token))
            await AssertProblemAsync(wrongLibrary, HttpStatusCode.NotFound, "legivum.media.cover_not_found", timeout.Token);
        await SetRoleAsync(ownFactory.ConnectionString, libraryId, accountId, "Viewer", timeout.Token);
        using (HttpResponseMessage viewerRead = await GetCoverAsync(client, path + "/content", cookie, timeout.Token))
            Assert.Equal(HttpStatusCode.OK, viewerRead.StatusCode);
        using (HttpResponseMessage viewerWrite = await PutCoverAsync(client, path, cookie, csrf, 1, Guid.NewGuid(), input, timeout.Token))
            await AssertProblemAsync(viewerWrite, HttpStatusCode.Forbidden, "legivum.media.cover_edit_forbidden", timeout.Token);
        await SetRoleAsync(ownFactory.ConnectionString, libraryId, accountId, "Owner", timeout.Token);
        using (HttpResponseMessage csrfRejected = await PutCoverAsync(client, path, cookie, null, 1, Guid.NewGuid(), input, timeout.Token))
            await AssertProblemAsync(csrfRejected, HttpStatusCode.BadRequest, "legivum.media.cover_csrf_invalid", timeout.Token);
        using (var request = new HttpRequestMessage(HttpMethod.Delete, path + "?expectedRevision=1"))
        {
            AddMutationHeaders(request, cookie, csrf, Guid.NewGuid());
            using HttpResponseMessage removed = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        }
        using (HttpResponseMessage afterRemoval = await GetCoverAsync(client, path + "/content", cookie, timeout.Token))
            await AssertProblemAsync(afterRemoval, HttpStatusCode.NotFound, "legivum.media.cover_not_found", timeout.Token);
    }

    private static Task<HttpResponseMessage> GetCoverAsync(HttpClient client, string path, string cookie, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> PutCoverAsync(HttpClient client, string path, string cookie,
        string? csrf, long revision, Guid operationId, byte[] input, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, path + $"?expectedRevision={revision}")
        {
            Content = new ByteArrayContent(input),
        };
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        AddMutationHeaders(request, cookie, csrf, operationId);
        return client.SendAsync(request, cancellationToken);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task LocalMetadata_IsEditableAuthorizedAndConcurrencySafe()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(
            client,
            factory,
            timeout.Token);
        Guid libraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            "Editable",
            timeout.Token);
        Guid targetLibraryId = await CreateLibraryAsync(
            client,
            cookie,
            csrf,
            "Shared target",
            timeout.Token);
        Guid catalogEntryId = await AddBookAsync(
            client,
            libraryId,
            cookie,
            csrf,
            timeout.Token);

        using HttpResponseMessage initial = await GetMetadataAsync(
            client,
            libraryId,
            catalogEntryId,
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        Assert.True(initial.Headers.CacheControl?.NoStore);
        using JsonDocument initialBody = await ReadJsonAsync(initial, timeout.Token);
        Assert.Equal(1, initialBody.RootElement.GetProperty("revision").GetInt64());
        Assert.Equal("Print", initialBody.RootElement.GetProperty("format").GetString());
        Assert.Equal("Initial title", initialBody.RootElement.GetProperty("title").GetString());

        using HttpResponseMessage ownerUpdate = await PutMetadataAsync(
            client,
            libraryId,
            catalogEntryId,
            cookie,
            csrf,
            MetadataBody(1, "  Updated title  "),
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, ownerUpdate.StatusCode);
        using JsonDocument ownerBody = await ReadJsonAsync(ownerUpdate, timeout.Token);
        Assert.Equal(2, ownerBody.RootElement.GetProperty("revision").GetInt64());
        Assert.Equal("Updated title", ownerBody.RootElement.GetProperty("title").GetString());
        Assert.Equal(
            ["New Author", "Second Author"],
            ownerBody.RootElement.GetProperty("authors").EnumerateArray()
                .Select(value => value.GetString()));
        Assert.Equal("Print", ownerBody.RootElement.GetProperty("format").GetString());

        await SetRoleAsync(
            factory.ConnectionString,
            libraryId,
            accountId,
            "Viewer",
            timeout.Token);
        using HttpResponseMessage viewerRead = await GetMetadataAsync(
            client,
            libraryId,
            catalogEntryId,
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, viewerRead.StatusCode);
        using HttpResponseMessage viewerUpdate = await PutMetadataAsync(
            client,
            libraryId,
            catalogEntryId,
            cookie,
            csrf,
            MetadataBody(2, "Viewer rejected"),
            timeout.Token);
        await AssertProblemAsync(
            viewerUpdate,
            HttpStatusCode.Forbidden,
            "legivum.libraries.book_edit_forbidden",
            timeout.Token);

        await SetRoleAsync(
            factory.ConnectionString,
            libraryId,
            accountId,
            "Editor",
            timeout.Token);
        using HttpResponseMessage editorUpdate = await PutMetadataAsync(
            client,
            libraryId,
            catalogEntryId,
            cookie,
            csrf,
            MetadataBody(2, "Editor update"),
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, editorUpdate.StatusCode);
        using JsonDocument editorBody = await ReadJsonAsync(editorUpdate, timeout.Token);
        Assert.Equal(3, editorBody.RootElement.GetProperty("revision").GetInt64());

        using HttpResponseMessage stale = await PutMetadataAsync(
            client,
            libraryId,
            catalogEntryId,
            cookie,
            csrf,
            MetadataBody(2, "Stale update"),
            timeout.Token);
        await AssertProblemAsync(
            stale,
            HttpStatusCode.Conflict,
            "legivum.catalog.metadata_revision_conflict",
            timeout.Token);
        using HttpResponseMessage missingCsrf = await PutMetadataAsync(
            client,
            libraryId,
            catalogEntryId,
            cookie,
            csrf: null,
            MetadataBody(3, "Missing CSRF"),
            timeout.Token);
        await AssertProblemAsync(
            missingCsrf,
            HttpStatusCode.BadRequest,
            "legivum.libraries.csrf_invalid",
            timeout.Token);

        using HttpResponseMessage hidden = await GetMetadataAsync(
            client,
            Guid.CreateVersion7(),
            catalogEntryId,
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            hidden,
            HttpStatusCode.NotFound,
            "legivum.catalog.entry_not_found",
            timeout.Token);

        await SetRoleAsync(
            factory.ConnectionString,
            libraryId,
            accountId,
            "Owner",
            timeout.Token);
        Guid sharedEditionId = await PromoteAsync(
            client,
            libraryId,
            catalogEntryId,
            cookie,
            csrf,
            timeout.Token);
        Guid sharedEntryId = await ReuseAsync(
            client,
            targetLibraryId,
            sharedEditionId,
            cookie,
            csrf,
            timeout.Token);
        using HttpResponseMessage sharedRead = await GetMetadataAsync(
            client,
            targetLibraryId,
            sharedEntryId,
            cookie,
            timeout.Token);
        await AssertProblemAsync(
            sharedRead,
            HttpStatusCode.NotFound,
            "legivum.catalog.entry_not_found",
            timeout.Token);
        using HttpResponseMessage sharedUpdate = await PutMetadataAsync(
            client,
            targetLibraryId,
            sharedEntryId,
            cookie,
            csrf,
            MetadataBody(1, "Shared rejected"),
            timeout.Token);
        await AssertProblemAsync(
            sharedUpdate,
            HttpStatusCode.NotFound,
            "legivum.catalog.entry_not_found",
            timeout.Token);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PublisherNames_GetOneSpellingWithinOneLibraryOnly()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var ownFactory = new IdentityAccessWebApplicationFactory();
        await ownFactory.InitializeAsync();
        using HttpClient client = ownFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(client, ownFactory, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, "Mine", timeout.Token);
        Guid otherLibraryId = await CreateLibraryAsync(client, cookie, csrf, "Other", timeout.Token);
        Guid first = await AddPublishedAsync(libraryId, "Is Bankasi Kültür Yayinlari");
        _ = await AddPublishedAsync(libraryId, "Türkiye İş Bankası");
        _ = await AddPublishedAsync(libraryId, "Türkiye İş Bankası");
        _ = await AddPublishedAsync(libraryId, "Can Yayınları");
        _ = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        _ = await AddPublishedAsync(otherLibraryId, "Türkiye İş Bankası");

        string[] names = ["Is Bankasi Kültür Yayinlari", "Türkiye İş Bankası"];
        const string wanted = "İş Bankası Kültür Yayınları";
        Assert.Equal(
            ["Can Yayınları: 1", "Is Bankasi Kültür Yayinlari: 1", "Türkiye İş Bankası: 2"],
            await ListPublishersAsync(libraryId));

        using (HttpResponseMessage noCsrf = await RenameAsync(libraryId, names, wanted, null))
            await AssertProblemAsync(noCsrf, HttpStatusCode.BadRequest, "legivum.libraries.csrf_invalid", timeout.Token);
        using (HttpResponseMessage empty = await RenameAsync(libraryId, names, "  ", csrf))
            await AssertProblemAsync(empty, HttpStatusCode.BadRequest, "legivum.libraries.publisher_names_invalid", timeout.Token);
        using (HttpResponseMessage lines = await RenameAsync(libraryId, names, "Two\nlines", csrf))
            await AssertProblemAsync(lines, HttpStatusCode.BadRequest, "legivum.libraries.publisher_names_invalid", timeout.Token);
        using (HttpResponseMessage unknown = await RenameAsync(Guid.CreateVersion7(), names, wanted, csrf))
            await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "legivum.libraries.not_found", timeout.Token);
        await SetRoleAsync(ownFactory.ConnectionString, libraryId, accountId, "Viewer", timeout.Token);
        using (HttpResponseMessage viewer = await RenameAsync(libraryId, names, wanted, csrf))
            await AssertProblemAsync(viewer, HttpStatusCode.Forbidden, "legivum.libraries.book_edit_forbidden", timeout.Token);
        await SetRoleAsync(ownFactory.ConnectionString, libraryId, accountId, "Editor", timeout.Token);

        Assert.Equal(3, await RenamedAsync());
        Assert.Equal(0, await RenamedAsync());
        Assert.Equal(
            ["Can Yayınları: 1", $"{wanted}: 3"],
            await ListPublishersAsync(libraryId));
        Assert.Equal(["Türkiye İş Bankası: 1"], await ListPublishersAsync(otherLibraryId));

        // A form opened before the change must not bring the old name back.
        using (HttpResponseMessage stale = await PutMetadataAsync(
            client, libraryId, first, cookie, csrf, MetadataBody(1, "Stale"), timeout.Token))
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, "legivum.catalog.metadata_revision_conflict", timeout.Token);
        using HttpResponseMessage read = await GetMetadataAsync(client, libraryId, first, cookie, timeout.Token);
        using JsonDocument book = await ReadJsonAsync(read, timeout.Token);
        Assert.Equal(wanted, book.RootElement.GetProperty("publisher").GetString());
        Assert.Equal("Published title", book.RootElement.GetProperty("title").GetString());
        Assert.Equal(2, book.RootElement.GetProperty("revision").GetInt64());

        async Task<Guid> AddPublishedAsync(Guid library, string publisher)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/libraries/{library:D}/books")
            {
                Content = JsonContent.Create(new
                {
                    title = "Published title",
                    publisher,
                    authors = InitialAuthors,
                    format = "Print",
                    copyMedium = "Physical",
                }),
            };
            AddMutationHeaders(request, cookie, csrf, Guid.NewGuid());
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using JsonDocument body = await ReadJsonAsync(response, timeout.Token);
            return body.RootElement.GetProperty("catalogEntryId").GetGuid();
        }

        async Task<string[]> ListPublishersAsync(Guid library)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/libraries/{library:D}/publishers");
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument body = await ReadJsonAsync(response, timeout.Token);
            return [.. body.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => $"{item.GetProperty("name").GetString()}: {item.GetProperty("bookCount").GetInt32()}")
                .Order(StringComparer.Ordinal)];
        }

        async Task<HttpResponseMessage> RenameAsync(Guid library, string[] from, string newName, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/libraries/{library:D}/publishers/rename")
            {
                Content = JsonContent.Create(new { names = from, newName }),
            };
            AddMutationHeaders(request, cookie, token, requestId: null);
            return await client.SendAsync(request, timeout.Token);
        }

        async Task<int> RenamedAsync()
        {
            using HttpResponseMessage response = await RenameAsync(libraryId, names, $" {wanted} ", csrf);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument body = await ReadJsonAsync(response, timeout.Token);
            return body.RootElement.GetProperty("changedBooks").GetInt32();
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AuthorNames_GetOneSpellingWithinOneLibraryOnly()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var ownFactory = new IdentityAccessWebApplicationFactory();
        await ownFactory.InitializeAsync();
        using HttpClient client = ownFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (Guid accountId, string cookie, string csrf) = await CompleteSetupAsync(client, ownFactory, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, "Mine", timeout.Token);
        Guid otherLibraryId = await CreateLibraryAsync(client, cookie, csrf, "Other", timeout.Token);
        Guid first = await AddWrittenAsync(libraryId, "Balzac");
        // Two spellings of one person on one book, with somebody else between.
        Guid both = await AddWrittenAsync(libraryId, "Honoré de Balzac", "Cicero", "Balzac");
        _ = await AddWrittenAsync(libraryId, "Cicero");
        _ = await AddWrittenAsync(otherLibraryId, "Balzac");

        string[] names = ["Balzac"];
        const string wanted = "Honoré de Balzac";
        Assert.Equal(["Balzac: 2", "Cicero: 2", "Honoré de Balzac: 1"], await ListAsync(libraryId));

        using (HttpResponseMessage noCsrf = await RenameAsync(libraryId, wanted, null))
            await AssertProblemAsync(noCsrf, HttpStatusCode.BadRequest, "legivum.libraries.csrf_invalid", timeout.Token);
        using (HttpResponseMessage lines = await RenameAsync(libraryId, "Two\nlines", csrf))
            await AssertProblemAsync(lines, HttpStatusCode.BadRequest, "legivum.libraries.author_names_invalid", timeout.Token);
        using (HttpResponseMessage unknown = await RenameAsync(Guid.CreateVersion7(), wanted, csrf))
            await AssertProblemAsync(unknown, HttpStatusCode.NotFound, "legivum.libraries.not_found", timeout.Token);
        await SetRoleAsync(ownFactory.ConnectionString, libraryId, accountId, "Viewer", timeout.Token);
        using (HttpResponseMessage viewer = await RenameAsync(libraryId, wanted, csrf))
            await AssertProblemAsync(viewer, HttpStatusCode.Forbidden, "legivum.libraries.book_edit_forbidden", timeout.Token);
        await SetRoleAsync(ownFactory.ConnectionString, libraryId, accountId, "Editor", timeout.Token);

        Assert.Equal(2, await RenamedAsync());
        Assert.Equal(0, await RenamedAsync());
        Assert.Equal(["Cicero: 2", "Honoré de Balzac: 2"], await ListAsync(libraryId));
        Assert.Equal(["Balzac: 1"], await ListAsync(otherLibraryId));
        Assert.Equal((wanted, 2), await ReadAuthorsAsync(first));
        Assert.Equal(($"{wanted}, Cicero", 2), await ReadAuthorsAsync(both));

        // A form opened before the change must not bring the old name back, and
        // the changed book can still be edited.
        using (HttpResponseMessage stale = await PutMetadataAsync(
            client, libraryId, both, cookie, csrf, MetadataBody(1, "Stale"), timeout.Token))
            await AssertProblemAsync(stale, HttpStatusCode.Conflict, "legivum.catalog.metadata_revision_conflict", timeout.Token);
        using (HttpResponseMessage edited = await PutMetadataAsync(
            client, libraryId, both, cookie, csrf, MetadataBody(2, "Edited"), timeout.Token))
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

        async Task<Guid> AddWrittenAsync(Guid library, params string[] authors)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/libraries/{library:D}/books")
            {
                Content = JsonContent.Create(new
                {
                    title = "Written title",
                    authors,
                    format = "Print",
                    copyMedium = "Physical",
                }),
            };
            AddMutationHeaders(request, cookie, csrf, Guid.NewGuid());
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using JsonDocument body = await ReadJsonAsync(response, timeout.Token);
            return body.RootElement.GetProperty("catalogEntryId").GetGuid();
        }

        async Task<string[]> ListAsync(Guid library)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/libraries/{library:D}/authors");
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
            using HttpResponseMessage response = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument body = await ReadJsonAsync(response, timeout.Token);
            return [.. body.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => $"{item.GetProperty("name").GetString()}: {item.GetProperty("bookCount").GetInt32()}")
                .Order(StringComparer.Ordinal)];
        }

        async Task<(string Authors, long Revision)> ReadAuthorsAsync(Guid entry)
        {
            using HttpResponseMessage read = await GetMetadataAsync(client, libraryId, entry, cookie, timeout.Token);
            using JsonDocument book = await ReadJsonAsync(read, timeout.Token);
            return (
                string.Join(", ", book.RootElement.GetProperty("authors").EnumerateArray().Select(name => name.GetString())),
                book.RootElement.GetProperty("revision").GetInt64());
        }

        async Task<HttpResponseMessage> RenameAsync(Guid library, string newName, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/libraries/{library:D}/authors/rename")
            {
                Content = JsonContent.Create(new { names, newName }),
            };
            AddMutationHeaders(request, cookie, token, requestId: null);
            return await client.SendAsync(request, timeout.Token);
        }

        async Task<int> RenamedAsync()
        {
            using HttpResponseMessage response = await RenameAsync(libraryId, $" {wanted} ", csrf);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument body = await ReadJsonAsync(response, timeout.Token);
            return body.RootElement.GetProperty("changedBooks").GetInt32();
        }
    }

    private static object MetadataBody(long expectedRevision, string title) => new
    {
        expectedRevision,
        title,
        titleLanguage = "tr-Latn-TR",
        originalTitle = "Original",
        originalTitleLanguage = "en",
        subtitle = "Updated subtitle",
        editionLanguage = "tr",
        publisher = "Updated Press",
        publicationPlace = "Updated City",
        publicationYear = 2025,
        editionNumber = 3,
        editionStatement = "Third edition",
        isbn = "9780306406157",
        pageCount = 444,
        durationSeconds = (int?)null,
        authors = new[] { "New Author", "Second Author" },
        translators = new[] { "New Translator" },
    };

    private static async Task<(Guid AccountId, string Cookie, string Csrf)> CompleteSetupAsync(
        HttpClient client,
        IdentityAccessWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username = "MetadataOwner",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join(
            "; ",
            response.Headers.GetValues("Set-Cookie")
                .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (
            body.RootElement.GetProperty("accountId").GetGuid(),
            cookie,
            Assert.IsType<string>(body.RootElement.GetProperty("csrfToken").GetString()));
    }

    private static async Task<Guid> CreateLibraryAsync(
        HttpClient client,
        string cookie,
        string csrf,
        string name,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/libraries")
        {
            Content = JsonContent.Create(new { name }),
        };
        AddMutationHeaders(request, cookie, csrf, Guid.NewGuid());
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> AddBookAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books")
        {
            Content = JsonContent.Create(new
            {
                title = "Initial title",
                authors = InitialAuthors,
                format = "Print",
                copyMedium = "Physical",
            }),
        };
        AddMutationHeaders(request, cookie, csrf, Guid.NewGuid());
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("catalogEntryId").GetGuid();
    }

    private static async Task<Guid> PromoteAsync(
        HttpClient client,
        Guid libraryId,
        Guid catalogEntryId,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/catalog-entries/{catalogEntryId:D}/promote");
        AddMutationHeaders(request, cookie, csrf, requestId: null);
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("sharedEditionId").GetGuid();
    }

    private static async Task<Guid> ReuseAsync(
        HttpClient client,
        Guid libraryId,
        Guid sharedEditionId,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books/from-shared")
        {
            Content = JsonContent.Create(new { sharedEditionId, copyMedium = "Physical" }),
        };
        AddMutationHeaders(request, cookie, csrf, Guid.NewGuid());
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("catalogEntryId").GetGuid();
    }

    private static Task<HttpResponseMessage> GetMetadataAsync(
        HttpClient client,
        Guid libraryId,
        Guid catalogEntryId,
        string cookie,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/libraries/{libraryId:D}/catalog-entries/{catalogEntryId:D}");
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> PutMetadataAsync(
        HttpClient client,
        Guid libraryId,
        Guid catalogEntryId,
        string cookie,
        string? csrf,
        object body,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Put,
            $"/api/v1/libraries/{libraryId:D}/catalog-entries/{catalogEntryId:D}")
        {
            Content = JsonContent.Create(body),
        };
        AddMutationHeaders(request, cookie, csrf, requestId: null);
        return client.SendAsync(request, cancellationToken);
    }

    private static void AddMutationHeaders(
        HttpRequestMessage request,
        string cookie,
        string? csrf,
        Guid? requestId)
    {
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        if (requestId is Guid value)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", value.ToString("D"));
        }
    }

    private static async Task SetRoleAsync(
        string connectionString,
        Guid libraryId,
        Guid accountId,
        string role,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE libraries.library_memberships
            SET role = @role
            WHERE library_id = @library_id AND account_id = @account_id;
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("role", role);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code,
        CancellationToken cancellationToken)
    {
        Assert.Equal(status, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));
}
