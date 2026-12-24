using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

using static Legivum.Api.IntegrationTests.LocationTestSupport;

namespace Legivum.Api.IntegrationTests;

public sealed class LibraryBookLocationIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task AddBook_AssignsAnAtomicSameLibraryLocationOrRejectsSafely()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (string cookie, string csrf) = await CompleteSetupAsync(
            client,
            factory,
            "LocationOwner",
            timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, "Home", timeout.Token);
        Guid otherLibraryId = await CreateLibraryAsync(client, cookie, csrf, "Away", timeout.Token);
        Guid locationId = await CreateLocationAsync(
            client, libraryId, cookie, csrf, "Shelf 3", timeout.Token);
        Guid foreignLocationId = await CreateLocationAsync(
            client, otherLibraryId, cookie, csrf, "Foreign shelf", timeout.Token);

        // Physical add with a same-library location assigns it in one call.
        using HttpResponseMessage created = await SendAddAsync(
            client, libraryId, cookie, csrf, Guid.NewGuid(),
            PhysicalBody(title: "Placed book", locationId: locationId), timeout.Token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using JsonDocument createdBody = await ReadJsonAsync(created, timeout.Token);
        Guid copyId = createdBody.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(
            locationId,
            await ReadCopyLocationAsync(factory.ConnectionString, copyId, timeout.Token));

        // The created copy detail reports the assigned location to the client.
        using HttpResponseMessage detail = await GetAsync(
            client, $"/api/v1/libraries/{libraryId:D}/copies/{copyId:D}", cookie, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        using JsonDocument detailBody = await ReadJsonAsync(detail, timeout.Token);
        Assert.Equal(
            locationId,
            detailBody.RootElement.GetProperty("location").GetProperty("id").GetGuid());
        AssertCopyDetails(detailBody.RootElement);

        // No-location add succeeds and leaves the copy unplaced.
        using HttpResponseMessage noLocation = await SendAddAsync(
            client, libraryId, cookie, csrf, Guid.NewGuid(),
            PhysicalBody(title: "Unplaced book", locationId: null), timeout.Token);
        Assert.Equal(HttpStatusCode.Created, noLocation.StatusCode);
        using JsonDocument noLocationBody = await ReadJsonAsync(noLocation, timeout.Token);
        Assert.Null(await ReadCopyLocationAsync(
            factory.ConnectionString,
            noLocationBody.RootElement.GetProperty("id").GetGuid(),
            timeout.Token));

        long copiesBeforeRejections = await ReadCopyCountAsync(
            factory.ConnectionString, libraryId, timeout.Token);

        // Digital medium plus a location is rejected without a silent fallback.
        using HttpResponseMessage digital = await SendAddAsync(
            client, libraryId, cookie, csrf, Guid.NewGuid(),
            new
            {
                title = "Digital with location",
                format = "EBook",
                copyMedium = "Digital",
                locationId,
            },
            timeout.Token);
        await AssertProblemAsync(
            digital,
            HttpStatusCode.BadRequest,
            "legivum.libraries.location_medium_conflict",
            timeout.Token);

        // A location owned by another library and a missing location answer the
        // same 404 so a caller cannot distinguish them (no IDOR disclosure).
        using HttpResponseMessage crossLibrary = await SendAddAsync(
            client, libraryId, cookie, csrf, Guid.NewGuid(),
            PhysicalBody(title: "Cross library", locationId: foreignLocationId), timeout.Token);
        await AssertProblemAsync(
            crossLibrary,
            HttpStatusCode.NotFound,
            "legivum.libraries.location_not_found",
            timeout.Token);

        using HttpResponseMessage missing = await SendAddAsync(
            client, libraryId, cookie, csrf, Guid.NewGuid(),
            PhysicalBody(title: "Missing location", locationId: Guid.NewGuid()), timeout.Token);
        await AssertProblemAsync(
            missing,
            HttpStatusCode.NotFound,
            "legivum.libraries.location_not_found",
            timeout.Token);

        // Every rejection is atomic: no partial copy is created.
        Assert.Equal(
            copiesBeforeRejections,
            await ReadCopyCountAsync(factory.ConnectionString, libraryId, timeout.Token));

        // Same idempotency key + same location replays; a changed location conflicts.
        Guid replayKey = Guid.NewGuid();
        using HttpResponseMessage first = await SendAddAsync(
            client, libraryId, cookie, csrf, replayKey,
            PhysicalBody(title: "Replayable", locationId: locationId), timeout.Token);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using JsonDocument firstBody = await ReadJsonAsync(first, timeout.Token);
        Guid replayedCopyId = firstBody.RootElement.GetProperty("id").GetGuid();

        using HttpResponseMessage replay = await SendAddAsync(
            client, libraryId, cookie, csrf, replayKey,
            PhysicalBody(title: "Replayable", locationId: locationId), timeout.Token);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using JsonDocument replayBody = await ReadJsonAsync(replay, timeout.Token);
        Assert.Equal(replayedCopyId, replayBody.RootElement.GetProperty("id").GetGuid());

        using HttpResponseMessage changedLocation = await SendAddAsync(
            client, libraryId, cookie, csrf, replayKey,
            PhysicalBody(title: "Replayable", locationId: null), timeout.Token);
        await AssertProblemAsync(
            changedLocation,
            HttpStatusCode.Conflict,
            "legivum.libraries.idempotency_conflict",
            timeout.Token);

        // A read-only actor cannot add even with a valid location.
        await SetRoleAsync(factory.ConnectionString, libraryId, "Viewer", timeout.Token);
        using HttpResponseMessage viewer = await SendAddAsync(
            client, libraryId, cookie, csrf, Guid.NewGuid(),
            PhysicalBody(title: "Viewer placed", locationId: locationId), timeout.Token);
        await AssertProblemAsync(
            viewer,
            HttpStatusCode.Forbidden,
            "legivum.libraries.book_add_forbidden",
            timeout.Token);
    }
}

public sealed class ReuseSharedBookLocationIntegrationTests(
    IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReuseSharedBook_AssignsALocationAndRejectsSafely()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        (string cookie, string csrf) = await CompleteSetupAsync(
            client,
            factory,
            "ReuseLocationOwner",
            timeout.Token);
        Guid sourceLibraryId = await CreateLibraryAsync(
            client, cookie, csrf, "Reuse source", timeout.Token);
        Guid targetLibraryId = await CreateLibraryAsync(
            client, cookie, csrf, "Reuse target", timeout.Token);
        Guid otherLibraryId = await CreateLibraryAsync(
            client, cookie, csrf, "Reuse other", timeout.Token);
        Guid targetLocationId = await CreateLocationAsync(
            client, targetLibraryId, cookie, csrf, "Reuse shelf", timeout.Token);
        Guid foreignLocationId = await CreateLocationAsync(
            client, otherLibraryId, cookie, csrf, "Reuse foreign shelf", timeout.Token);
        Guid sharedEditionId = await PromoteSharedEditionAsync(
            client, sourceLibraryId, cookie, csrf, timeout.Token);

        // A same-library location is assigned atomically on shared reuse.
        using HttpResponseMessage created = await SendReuseAsync(
            client, targetLibraryId, cookie, csrf, Guid.NewGuid(),
            sharedEditionId, "Physical", targetLocationId, timeout.Token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using JsonDocument createdBody = await ReadJsonAsync(created, timeout.Token);
        Guid copyId = createdBody.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(
            targetLocationId,
            await ReadCopyLocationAsync(factory.ConnectionString, copyId, timeout.Token));
        using HttpResponseMessage detail = await GetAsync(
            client, $"/api/v1/libraries/{targetLibraryId:D}/copies/{copyId:D}", cookie, timeout.Token);
        using JsonDocument detailBody = await ReadJsonAsync(detail, timeout.Token);
        AssertCopyDetails(detailBody.RootElement);

        long copiesBeforeRejections = await ReadCopyCountAsync(
            factory.ConnectionString, targetLibraryId, timeout.Token);

        // Digital + location is rejected without a silent fallback.
        using HttpResponseMessage digital = await SendReuseAsync(
            client, targetLibraryId, cookie, csrf, Guid.NewGuid(),
            sharedEditionId, "Digital", targetLocationId, timeout.Token);
        await AssertProblemAsync(
            digital,
            HttpStatusCode.BadRequest,
            "legivum.libraries.location_medium_conflict",
            timeout.Token);

        // Cross-library and missing locations answer the same safe 404.
        using HttpResponseMessage crossLibrary = await SendReuseAsync(
            client, targetLibraryId, cookie, csrf, Guid.NewGuid(),
            sharedEditionId, "Physical", foreignLocationId, timeout.Token);
        await AssertProblemAsync(
            crossLibrary,
            HttpStatusCode.NotFound,
            "legivum.libraries.location_not_found",
            timeout.Token);
        using HttpResponseMessage missing = await SendReuseAsync(
            client, targetLibraryId, cookie, csrf, Guid.NewGuid(),
            sharedEditionId, "Physical", Guid.NewGuid(), timeout.Token);
        await AssertProblemAsync(
            missing,
            HttpStatusCode.NotFound,
            "legivum.libraries.location_not_found",
            timeout.Token);
        Assert.Equal(
            copiesBeforeRejections,
            await ReadCopyCountAsync(factory.ConnectionString, targetLibraryId, timeout.Token));

        // Same key + same location replays; changed location conflicts.
        Guid replayKey = Guid.NewGuid();
        using HttpResponseMessage replayCreate = await SendReuseAsync(
            client, targetLibraryId, cookie, csrf, replayKey,
            sharedEditionId, "Physical", targetLocationId, timeout.Token);
        Assert.Equal(HttpStatusCode.Created, replayCreate.StatusCode);
        using HttpResponseMessage replay = await SendReuseAsync(
            client, targetLibraryId, cookie, csrf, replayKey,
            sharedEditionId, "Physical", targetLocationId, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using HttpResponseMessage conflict = await SendReuseAsync(
            client, targetLibraryId, cookie, csrf, replayKey,
            sharedEditionId, "Physical", null, timeout.Token);
        await AssertProblemAsync(
            conflict,
            HttpStatusCode.Conflict,
            "legivum.libraries.idempotency_conflict",
            timeout.Token);
    }
}

internal static class LocationTestSupport
{
    private static readonly string[] CatalogAuthors = ["Catalog Author"];

    // What a request with a location says about the copy itself.
    internal static void AssertCopyDetails(JsonElement copy)
    {
        Assert.Equal("Paperback", copy.GetProperty("binding").GetString());
        Assert.Equal("Good", copy.GetProperty("condition").GetString());
        Assert.Equal("2026-08-01", copy.GetProperty("acquiredOn").GetString());
        Assert.Equal("Used bookshop", copy.GetProperty("acquisitionSource").GetString());
        Assert.Equal("Signed.", copy.GetProperty("note").GetString());
    }

    internal static object PhysicalBody(string title, Guid? locationId) =>
        locationId is Guid value
            ? new
            {
                title,
                format = "Print",
                copyMedium = "Physical",
                locationId = value,
                binding = "Paperback",
                condition = "Good",
                acquiredOn = "2026-08-01",
                acquisitionSource = "Used bookshop",
                note = "Signed.",
            }
            : new
            {
                title,
                format = "Print",
                copyMedium = "Physical",
            };

    internal static async Task<(string Cookie, string Csrf)> CompleteSetupAsync(
        HttpClient client,
        IdentityAccessWebApplicationFactory factory,
        string username,
        CancellationToken cancellationToken)
    {
        string credential = await factory.IssueSetupCredentialAsync(cancellationToken);
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential,
                username,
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
            cookie,
            Assert.IsType<string>(body.RootElement.GetProperty("csrfToken").GetString()));
    }

    internal static async Task<Guid> CreateLibraryAsync(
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

    internal static async Task<Guid> CreateLocationAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        string name,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/locations")
        {
            Content = JsonContent.Create(new { name }),
        };
        AddMutationHeaders(request, cookie, csrf, Guid.NewGuid());
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        return body.RootElement.GetProperty("id").GetGuid();
    }

    internal static Task<HttpResponseMessage> SendAddAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string? csrf,
        Guid requestId,
        object body,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books")
        {
            Content = JsonContent.Create(body),
        };
        AddMutationHeaders(request, cookie, csrf, requestId);
        return client.SendAsync(request, cancellationToken);
    }

    internal static async Task<Guid> PromoteSharedEditionAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string csrf,
        CancellationToken cancellationToken)
    {
        using var addRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books")
        {
            Content = JsonContent.Create(new
            {
                title = "Reusable placed edition",
                authors = CatalogAuthors,
                isbn = "9780306406157",
                format = "Print",
                copyMedium = "Physical",
            }),
        };
        AddMutationHeaders(addRequest, cookie, csrf, Guid.NewGuid());
        using HttpResponseMessage addResponse = await client.SendAsync(addRequest, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, addResponse.StatusCode);
        using JsonDocument addBody = await ReadJsonAsync(addResponse, cancellationToken);
        Guid catalogEntryId = addBody.RootElement.GetProperty("catalogEntryId").GetGuid();

        using var promoteRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/catalog-entries/{catalogEntryId:D}/promote");
        promoteRequest.Headers.TryAddWithoutValidation("Cookie", cookie);
        promoteRequest.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        using HttpResponseMessage promoteResponse =
            await client.SendAsync(promoteRequest, cancellationToken);
        Assert.Equal(HttpStatusCode.Created, promoteResponse.StatusCode);
        using JsonDocument promoteBody = await ReadJsonAsync(promoteResponse, cancellationToken);
        return promoteBody.RootElement.GetProperty("sharedEditionId").GetGuid();
    }

    internal static Task<HttpResponseMessage> SendReuseAsync(
        HttpClient client,
        Guid libraryId,
        string cookie,
        string? csrf,
        Guid requestId,
        Guid sharedEditionId,
        string copyMedium,
        Guid? locationId,
        CancellationToken cancellationToken)
    {
        object body = locationId is Guid value
            ? new
            {
                sharedEditionId,
                copyMedium,
                locationId = value,
                binding = "Paperback",
                condition = "Good",
                acquiredOn = "2026-08-01",
                acquisitionSource = "Used bookshop",
                note = "Signed.",
            }
            : new { sharedEditionId, copyMedium };
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/libraries/{libraryId:D}/books/from-shared")
        {
            Content = JsonContent.Create(body),
        };
        AddMutationHeaders(request, cookie, csrf, requestId);
        return client.SendAsync(request, cancellationToken);
    }

    internal static Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string path,
        string cookie,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return client.SendAsync(request, cancellationToken);
    }

    internal static void AddMutationHeaders(
        HttpRequestMessage request,
        string cookie,
        string? csrf,
        Guid requestId)
    {
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        if (csrf is not null)
        {
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
        }
        request.Headers.TryAddWithoutValidation("Idempotency-Key", requestId.ToString("D"));
    }

    internal static async Task SetRoleAsync(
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
        command.Parameters.AddWithValue("library_id", libraryId);
        command.Parameters.AddWithValue("role", role);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));
    }

    internal static async Task<Guid?> ReadCopyLocationAsync(
        string connectionString,
        Guid copyId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT location_id FROM libraries.copies WHERE id = @id;",
            connection);
        command.Parameters.AddWithValue("id", copyId);
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        return value is Guid guid ? guid : null;
    }

    internal static async Task<long> ReadCopyCountAsync(
        string connectionString,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM libraries.copies WHERE library_id = @library_id;",
            connection);
        command.Parameters.AddWithValue("library_id", libraryId);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    internal static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code,
        CancellationToken cancellationToken)
    {
        Assert.Equal(status, response.StatusCode);
        using JsonDocument body = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        Assert.False(
            body.RootElement.TryGetProperty("libraryId", out _),
            "Problem details must not leak library identifiers.");
    }

    internal static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken) =>
        Assert.IsType<JsonDocument>(
            await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken));
}
