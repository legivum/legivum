using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class CopyManagementIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    private static readonly string[] PlatoAuthor = ["Plato"];

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CopyManagement_IsScopedConcurrentAndLifecycleAware()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (string cookie, string csrf) = await CompleteSetupAsync(client, factory, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, "Managed", timeout.Token);
        Guid otherLibraryId = await CreateLibraryAsync(client, cookie, csrf, "Other", timeout.Token);
        Guid copyId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);

        JsonElement root = await CreateLocationAsync(
            client,
            libraryId,
            cookie,
            csrf,
            new { name = "Home", type = "Building", sortOrder = 0 },
            HttpStatusCode.Created,
            timeout.Token);
        Guid rootId = root.GetProperty("id").GetGuid();
        Assert.Equal(0, root.GetProperty("depth").GetInt32());
        JsonElement shelf = await CreateLocationAsync(
            client,
            libraryId,
            cookie,
            csrf,
            new
            {
                name = "Shelf 3",
                type = "Shelf",
                description = "Ancient philosophy",
                parentLocationId = rootId,
                sortOrder = 30,
            },
            HttpStatusCode.Created,
            timeout.Token);
        Guid shelfId = shelf.GetProperty("id").GetGuid();
        Assert.Equal(1, shelf.GetProperty("depth").GetInt32());

        using HttpResponseMessage crossLibraryParent = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/libraries/{otherLibraryId:D}/locations",
            new { name = "Leak", parentLocationId = rootId },
            cookie,
            csrf,
            timeout.Token);
        await AssertProblemAsync(
            crossLibraryParent,
            HttpStatusCode.NotFound,
            "legivum.libraries.location_parent_not_found",
            timeout.Token);

        using HttpResponseMessage locations = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/locations",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, locations.StatusCode);
        using JsonDocument locationsBody = await ReadJsonAsync(locations, timeout.Token);
        Assert.Equal(2, locationsBody.RootElement.GetProperty("items").GetArrayLength());

        using HttpResponseMessage update = await SendMutationAsync(
            client,
            HttpMethod.Put,
            $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}",
            new
            {
                expectedRevision = 1,
                locationId = shelfId,
                binding = "HardcoverWithJacket",
                condition = "Very good",
                acquiredOn = "2026-08-01",
                acquisitionSource = "Used bookshop",
                note = "Signed by the translator.",
                hideFromPublic = true,
            },
            cookie,
            csrf,
            timeout.Token,
            includeIdempotencyKey: false);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using JsonDocument updated = await ReadJsonAsync(update, timeout.Token);
        Assert.Equal(2, updated.RootElement.GetProperty("revision").GetInt64());
        Assert.True(updated.RootElement.GetProperty("hideFromPublic").GetBoolean());
        Assert.Equal("HardcoverWithJacket", updated.RootElement.GetProperty("binding").GetString());
        Assert.Equal(shelfId, updated.RootElement.GetProperty("location").GetProperty("id").GetGuid());
        // The edition's details come with the copy, so the book page needs no
        // second request.
        JsonElement edition = updated.RootElement.GetProperty("edition");
        Assert.Equal("Penguin Classics", edition.GetProperty("publisher").GetString());
        Assert.Equal(2007, edition.GetProperty("publicationYear").GetInt32());
        Assert.Equal(416, edition.GetProperty("pageCount").GetInt32());
        Assert.Equal(["Plato"], edition.GetProperty("authors").EnumerateArray().Select(value => value.GetString()));

        using HttpResponseMessage stale = await SendMutationAsync(
            client,
            HttpMethod.Put,
            $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}",
            new { expectedRevision = 1, condition = "Poor" },
            cookie,
            csrf,
            timeout.Token,
            includeIdempotencyKey: false);
        await AssertProblemAsync(
            stale,
            HttpStatusCode.Conflict,
            "legivum.libraries.copy_revision_conflict",
            timeout.Token);

        using HttpResponseMessage archive = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}/archive",
            new { expectedRevision = 2 },
            cookie,
            csrf,
            timeout.Token,
            includeIdempotencyKey: false);
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        using JsonDocument archived = await ReadJsonAsync(archive, timeout.Token);
        Assert.Equal("Archived", archived.RootElement.GetProperty("state").GetString());
        Assert.Equal(3, archived.RootElement.GetProperty("revision").GetInt64());

        Assert.Empty(await ListBookIdsAsync(client, libraryId, null, cookie, timeout.Token));
        Assert.Equal(
            [copyId],
            await ListBookIdsAsync(client, libraryId, "Archived", cookie, timeout.Token));

        await SetRoleAsync(factory.ConnectionString, libraryId, "Viewer", timeout.Token);
        using HttpResponseMessage viewerDetail = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}",
            cookie,
            timeout.Token);
        Assert.Equal(HttpStatusCode.OK, viewerDetail.StatusCode);
        using JsonDocument viewerDetailBody = await ReadJsonAsync(
            viewerDetail,
            timeout.Token);
        Assert.False(viewerDetailBody.RootElement.GetProperty("canEdit").GetBoolean());
        Assert.True(viewerDetailBody.RootElement.GetProperty("hideFromPublic").GetBoolean());
        using HttpResponseMessage viewerRestore = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}/restore",
            new { expectedRevision = 3 },
            cookie,
            csrf,
            timeout.Token,
            includeIdempotencyKey: false);
        await AssertProblemAsync(
            viewerRestore,
            HttpStatusCode.Forbidden,
            "legivum.libraries.copy_edit_forbidden",
            timeout.Token);

        await SetRoleAsync(factory.ConnectionString, libraryId, "Editor", timeout.Token);
        using HttpResponseMessage restore = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}/restore",
            new { expectedRevision = 3 },
            cookie,
            csrf,
            timeout.Token,
            includeIdempotencyKey: false);
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        using JsonDocument restored = await ReadJsonAsync(restore, timeout.Token);
        Assert.Equal("Active", restored.RootElement.GetProperty("state").GetString());
        Assert.Equal(4, restored.RootElement.GetProperty("revision").GetInt64());

        Assert.Equal(
            1,
            await CountAsync(
                factory.ConnectionString,
                "SELECT count(*) FROM libraries.copy_location_history WHERE copy_id = @copy_id;",
                timeout.Token,
                ("copy_id", copyId)));
    }

    private static async Task<(string Cookie, string Csrf)> CompleteSetupAsync(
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
                username = "CopyManager",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0]));
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return (cookie, body.RootElement.GetProperty("csrfToken").GetString()!);
    }

    private static async Task<Guid> CreateLibraryAsync(
        HttpClient client,
        string cookie,
        string csrf,
        string name,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await SendMutationAsync(
            client,
            HttpMethod.Post,
            "/api/v1/libraries",
            new { name },
            cookie,
            csrf,
            cancellationToken);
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
        using HttpResponseMessage response = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books",
            new
            {
                title = "The Republic",
                authors = PlatoAuthor,
                publisher = "Penguin Classics",
                publicationYear = 2007,
                pageCount = 416,
                format = "Print",
                copyMedium = "Physical",
            },
            cookie,
            csrf,
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> CreateLocationAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        object content,
        HttpStatusCode expectedStatus,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await SendMutationAsync(
            client,
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/locations",
            content,
            cookie,
            csrf,
            cancellationToken);
        Assert.Equal(expectedStatus, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.Clone();
    }

    private static async Task<Guid[]> ListBookIdsAsync(
        HttpClient client,
        Guid libraryId,
        string? state,
        string cookie,
        CancellationToken cancellationToken)
    {
        string suffix = state is null ? string.Empty : $"?state={state}";
        using HttpResponseMessage response = await GetAsync(
            client,
            $"/api/v1/libraries/{libraryId:D}/books{suffix}",
            cookie,
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return [.. body.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid())];
    }

    private static async Task SetRoleAsync(
        string connectionString,
        Guid libraryId,
        string role,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE libraries.library_memberships SET role = @role WHERE library_id = @library_id;",
            connection);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("library_id", libraryId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    private static async Task<int> CountAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string path,
        string cookie,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> SendMutationAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object content,
        string cookie,
        string csrf,
        CancellationToken cancellationToken,
        bool includeIdempotencyKey = true)
    {
        var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(content),
        };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        if (includeIdempotencyKey)
        {
            request.Headers.TryAddWithoutValidation(
                "Idempotency-Key",
                Guid.NewGuid().ToString("D"));
        }
        return client.SendAsync(request, cancellationToken);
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
        (await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken))!;
}
