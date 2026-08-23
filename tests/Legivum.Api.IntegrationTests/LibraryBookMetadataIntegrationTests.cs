using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryBookMetadataIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private static readonly string[] InitialAuthors = ["Initial Author"];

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
