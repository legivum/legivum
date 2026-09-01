using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class ApiContractIntegrationTests(
    LegivumWebApplicationFactory factory)
    : IClassFixture<LegivumWebApplicationFactory>
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ApiRoot_WhenRequested_ReturnsVersionedContract()
    {
        using var timeout = CreateTimeout();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(
            "/api/v1",
            timeout.Token);
        using var document = await ReadJsonAsync(response, timeout.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/json",
            response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(
            "Legivum",
            document.RootElement.GetProperty("name").GetString());
        Assert.Equal(
            "v1",
            document.RootElement.GetProperty("apiVersion").GetString());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OpenApi_WhenRequested_ReturnsTrackedOpenApi31Contract()
    {
        using var timeout = CreateTimeout();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/openapi/v1.json");
        request.Headers.Host = "attacker.example";
        using var response = await client.SendAsync(request, timeout.Token);
        using var document = await ReadJsonAsync(response, timeout.Token);
        using var trackedDocument = await ReadTrackedOpenApiAsync(
            timeout.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith(
            "3.1.",
            document.RootElement.GetProperty("openapi").GetString(),
            StringComparison.Ordinal);
        Assert.True(
            document.RootElement
                .GetProperty("paths")
                .TryGetProperty("/api/v1", out _));
        Assert.True(
            JsonElement.DeepEquals(
                trackedDocument.RootElement,
                document.RootElement),
            "Runtime OpenAPI must equal the tracked contract.");
        var server = Assert.Single(
            document.RootElement.GetProperty("servers").EnumerateArray());
        Assert.Equal("/", server.GetProperty("url").GetString());

        var statusSchema = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("ApiProblemDetails")
            .GetProperty("properties")
            .GetProperty("status");
        var statusTypes = statusSchema
            .GetProperty("type")
            .EnumerateArray()
            .Select(element => element.GetString())
            .ToArray();
        Assert.Equal(2, statusTypes.Length);
        Assert.Contains("integer", statusTypes);
        Assert.Contains("null", statusTypes);
        Assert.DoesNotContain("string", statusTypes);
        Assert.False(statusSchema.TryGetProperty("pattern", out _));

        JsonElement components = document.RootElement.GetProperty("components");
        JsonElement cookieScheme = components
            .GetProperty("securitySchemes")
            .GetProperty("cookieAuth");
        Assert.Equal("apiKey", cookieScheme.GetProperty("type").GetString());
        Assert.Equal("cookie", cookieScheme.GetProperty("in").GetString());
        Assert.Equal("legivum_session", cookieScheme.GetProperty("name").GetString());

        JsonElement syncProgress = document.RootElement
            .GetProperty("paths")
            .GetProperty("/api/v1/sync/operations/{operationId}/reading-progress")
            .GetProperty("put");
        AssertCookieSecurity(syncProgress);
        JsonElement syncCsrf = Assert.Single(
            syncProgress.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token");
        Assert.True(IsRequired(syncCsrf));
        Assert.Equal("header", syncCsrf.GetProperty("in").GetString());

        JsonElement libraryPull = document.RootElement
            .GetProperty("paths")
            .GetProperty("/api/v1/sync/libraries")
            .GetProperty("get");
        AssertCookieSecurity(libraryPull);
        JsonElement[] pullParameters = libraryPull
            .GetProperty("parameters")
            .EnumerateArray()
            .ToArray();
        Assert.DoesNotContain(
            pullParameters,
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token");
        Assert.Contains(
            pullParameters,
            parameter => parameter.GetProperty("name").GetString() == "limit" &&
                parameter.GetProperty("schema").GetProperty("minimum").GetInt32() == 1 &&
                parameter.GetProperty("schema").GetProperty("maximum").GetInt32() == 500);
        Assert.Contains(
            pullParameters,
            parameter => parameter.GetProperty("name").GetString() == "cursor" &&
                parameter.GetProperty("schema").GetProperty("minLength").GetInt32() == 1 &&
                parameter.GetProperty("schema").GetProperty("maxLength").GetInt32() == 2048);
        JsonElement pullResponses = libraryPull.GetProperty("responses");
        Assert.True(pullResponses.TryGetProperty("200", out _));
        Assert.True(pullResponses.TryGetProperty("400", out _));
        Assert.True(pullResponses.TryGetProperty("401", out _));
        Assert.True(pullResponses.TryGetProperty("410", out _));

        JsonElement paths = document.RootElement.GetProperty("paths");
        AssertCookieSecurity(paths.GetProperty("/api/v1/auth/me").GetProperty("get"));
        JsonElement logout = paths.GetProperty("/api/v1/auth/logout").GetProperty("post");
        AssertCookieSecurity(logout);
        JsonElement csrfHeader = Assert.Single(
            logout.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token");
        Assert.True(csrfHeader.GetProperty("required").GetBoolean());
        Assert.Equal("header", csrfHeader.GetProperty("in").GetString());

        JsonElement createLibrary = paths
            .GetProperty("/api/v1/libraries")
            .GetProperty("post");
        AssertCookieSecurity(createLibrary);
        JsonElement[] createHeaders = createLibrary
            .GetProperty("parameters")
            .EnumerateArray()
            .ToArray();
        Assert.Equal(2, createHeaders.Length);
        JsonElement createCsrf = Assert.Single(
            createHeaders,
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token");
        Assert.True(createCsrf.GetProperty("required").GetBoolean());
        JsonElement idempotencyKey = Assert.Single(
            createHeaders,
            parameter => parameter.GetProperty("name").GetString() == "Idempotency-Key");
        Assert.True(idempotencyKey.GetProperty("required").GetBoolean());
        Assert.Equal(
            "uuid",
            idempotencyKey.GetProperty("schema").GetProperty("format").GetString());

        JsonElement schemas = components.GetProperty("schemas");
        JsonElement syncProgressRequest = schemas.GetProperty(
            "ApplyReadingProgressOperationRequest");
        JsonElement syncUnit = syncProgressRequest
            .GetProperty("properties")
            .GetProperty("unit");
        Assert.Equal(1, syncUnit.GetProperty("minLength").GetInt32());
        Assert.Equal(16, syncUnit.GetProperty("maxLength").GetInt32());
        AssertStringEnum(
            syncProgressRequest,
            "unit",
            "Page",
            "Percent",
            "Location",
            "Seconds");
        AssertStringEnum(schemas.GetProperty("PullLibrariesResponse"), "phase", "Baseline", "Changes");
        AssertStringEnum(
            schemas.GetProperty("PulledLibraryChangeResponse"),
            "kind",
            "Upserted",
            "Removed");
        AssertStringEnum(
            schemas.GetProperty("PulledLibraryResponse"),
            "role",
            "Owner",
            "Admin",
            "Editor",
            "Viewer");
        AssertStringBounds(schemas, "CompleteSetupRequest", "credential", 46, 46);
        AssertStringBounds(schemas, "CompleteSetupRequest", "username", 3, 64);
        AssertStringBounds(schemas, "CompleteSetupRequest", "password", 12, 128);
        AssertStringBounds(schemas, "LoginRequest", "username", 3, 64);
        AssertStringBounds(schemas, "LoginRequest", "password", 1, 128);
        JsonElement createRequest = schemas.GetProperty("CreateLibraryRequest");
        string[] requiredCreateProperties = createRequest
            .GetProperty("required")
            .EnumerateArray()
            .Select(element => Assert.IsType<string>(element.GetString()))
            .ToArray();
        Assert.Equal(["name"], requiredCreateProperties);
        AssertStringBounds(schemas, "CreateLibraryRequest", "name", 1, 120);
        Assert.Equal(
            2_000,
            createRequest
                .GetProperty("properties")
                .GetProperty("description")
                .GetProperty("maxLength")
                .GetInt32());

        JsonElement listLibraries = paths
            .GetProperty("/api/v1/libraries")
            .GetProperty("get");
        AssertCookieSecurity(listLibraries);
        JsonElement[] listParameters = listLibraries
            .GetProperty("parameters")
            .EnumerateArray()
            .ToArray();
        Assert.Equal(2, listParameters.Length);
        Assert.Contains(
            listParameters,
            parameter => parameter.GetProperty("name").GetString() == "limit" &&
                !IsRequired(parameter) &&
                parameter.GetProperty("schema").GetProperty("minimum").GetInt32() == 1 &&
                parameter.GetProperty("schema").GetProperty("maximum").GetInt32() == 50);
        Assert.Contains(
            listParameters,
            parameter => parameter.GetProperty("name").GetString() == "cursor" &&
                !IsRequired(parameter) &&
                parameter.GetProperty("schema").GetProperty("minLength").GetInt32() == 44 &&
                parameter.GetProperty("schema").GetProperty("maxLength").GetInt32() == 44);

        JsonElement invitationPath = paths.GetProperty(
            "/api/v1/libraries/{libraryId}/invitations");
        JsonElement createInvitation = invitationPath.GetProperty("post");
        AssertCookieSecurity(createInvitation);
        JsonElement[] invitationHeaders = createInvitation
            .GetProperty("parameters")
            .EnumerateArray()
            .Where(parameter => parameter.GetProperty("in").GetString() == "header")
            .ToArray();
        Assert.Contains(
            invitationHeaders,
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token" &&
                IsRequired(parameter));
        Assert.Contains(
            invitationHeaders,
            parameter => parameter.GetProperty("name").GetString() == "Idempotency-Key" &&
                IsRequired(parameter) &&
                parameter.GetProperty("schema").GetProperty("format").GetString() == "uuid");
        AssertCookieSecurity(invitationPath.GetProperty("get"));
        JsonElement[] invitationListParameters = invitationPath
            .GetProperty("get")
            .GetProperty("parameters")
            .EnumerateArray()
            .Where(parameter => parameter.GetProperty("in").GetString() == "query")
            .ToArray();
        Assert.Contains(
            invitationListParameters,
            parameter => parameter.GetProperty("name").GetString() == "limit" &&
                parameter.GetProperty("schema").GetProperty("minimum").GetInt32() == 1 &&
                parameter.GetProperty("schema").GetProperty("maximum").GetInt32() == 50);
        Assert.Contains(
            invitationListParameters,
            parameter => parameter.GetProperty("name").GetString() == "cursor" &&
                parameter.GetProperty("schema").GetProperty("maxLength").GetInt32() == 512);

        JsonElement memberPath = paths.GetProperty(
            "/api/v1/libraries/{libraryId}/members");
        JsonElement listMembers = memberPath.GetProperty("get");
        AssertCookieSecurity(listMembers);
        JsonElement[] memberListParameters = listMembers
            .GetProperty("parameters")
            .EnumerateArray()
            .Where(parameter => parameter.GetProperty("in").GetString() == "query")
            .ToArray();
        Assert.Contains(
            memberListParameters,
            parameter => parameter.GetProperty("name").GetString() == "limit" &&
                parameter.GetProperty("schema").GetProperty("minimum").GetInt32() == 1 &&
                parameter.GetProperty("schema").GetProperty("maximum").GetInt32() == 50);
        Assert.Contains(
            memberListParameters,
            parameter => parameter.GetProperty("name").GetString() == "cursor" &&
                parameter.GetProperty("schema").GetProperty("maxLength").GetInt32() == 512);

        JsonElement memberMutationPath = paths.GetProperty(
            "/api/v1/libraries/{libraryId}/members/{accountId}");
        JsonElement changeMemberRole = memberMutationPath.GetProperty("patch");
        JsonElement removeMember = memberMutationPath.GetProperty("delete");
        AssertCookieSecurity(changeMemberRole);
        AssertCookieSecurity(removeMember);
        Assert.Contains(
            changeMemberRole.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token" &&
                IsRequired(parameter));
        Assert.Contains(
            removeMember.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token" &&
                IsRequired(parameter));

        JsonElement revokeInvitation = paths
            .GetProperty(
                "/api/v1/libraries/{libraryId}/invitations/{invitationId}/revoke")
            .GetProperty("post");
        AssertCookieSecurity(revokeInvitation);
        Assert.Contains(
            revokeInvitation.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token" &&
                IsRequired(parameter));

        JsonElement createInvitationRequest = schemas.GetProperty(
            "CreateLibraryInvitationRequest");
        AssertStringEnum(
            createInvitationRequest,
            "role",
            "Admin",
            "Editor",
            "Viewer");
        AssertStringBounds(
            schemas,
            "CreateLibraryInvitationResponse",
            "credential",
            46,
            46);
        Assert.Equal(
            1,
            schemas.GetProperty("RevokeLibraryInvitationRequest")
                .GetProperty("properties")
                .GetProperty("expectedRevision")
                .GetProperty("minimum")
                .GetInt32());
        JsonElement acceptInvitation = paths
            .GetProperty("/api/v1/invitations/accept")
            .GetProperty("post");
        AssertCookieSecurity(acceptInvitation);
        Assert.Contains(
            acceptInvitation.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token" &&
                IsRequired(parameter));
        AssertStringBounds(
            schemas,
            "AcceptLibraryInvitationRequest",
            "credential",
            46,
            46);
        AssertStringEnum(
            schemas.GetProperty("AcceptLibraryInvitationResponse"),
            "role",
            "Admin",
            "Editor",
            "Viewer");
        JsonElement inspectInvitation = paths
            .GetProperty("/api/v1/invitations/inspect")
            .GetProperty("post");
        Assert.False(inspectInvitation.TryGetProperty("security", out _));
        AssertStringBounds(
            schemas,
            "InspectLibraryInvitationRequest",
            "credential",
            46,
            46);
        AssertStringEnum(
            schemas.GetProperty("InspectLibraryInvitationResponse"),
            "role",
            "Admin",
            "Editor",
            "Viewer");
        JsonElement acceptNew = paths
            .GetProperty("/api/v1/invitations/accept-new")
            .GetProperty("post");
        Assert.False(acceptNew.TryGetProperty("security", out _));
        AssertStringBounds(schemas, "AcceptNewLibraryInvitationRequest", "credential", 46, 46);
        AssertStringBounds(schemas, "AcceptNewLibraryInvitationRequest", "username", 3, 64);
        AssertStringBounds(schemas, "AcceptNewLibraryInvitationRequest", "password", 12, 128);
        AssertStringEnum(
            schemas.GetProperty("AcceptNewLibraryInvitationResponse"),
            "role",
            "Admin",
            "Editor",
            "Viewer");

        JsonElement bookPath = paths.GetProperty(
            "/api/v1/libraries/{libraryId}/books");
        JsonElement addBook = bookPath.GetProperty("post");
        AssertCookieSecurity(addBook);
        JsonElement[] addBookHeaders = addBook
            .GetProperty("parameters")
            .EnumerateArray()
            .Where(parameter => parameter.GetProperty("in").GetString() == "header")
            .ToArray();
        Assert.Equal(2, addBookHeaders.Length);
        Assert.Contains(
            addBookHeaders,
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token" &&
                IsRequired(parameter));
        Assert.Contains(
            addBookHeaders,
            parameter => parameter.GetProperty("name").GetString() == "Idempotency-Key" &&
                IsRequired(parameter) &&
                parameter.GetProperty("schema").GetProperty("format").GetString() == "uuid");

        JsonElement listBooks = bookPath.GetProperty("get");
        AssertCookieSecurity(listBooks);
        JsonElement[] listBookParameters = listBooks
            .GetProperty("parameters")
            .EnumerateArray()
            .Where(parameter => parameter.GetProperty("in").GetString() == "query")
            .ToArray();
        Assert.Equal(3, listBookParameters.Length);
        Assert.Contains(
            listBookParameters,
            parameter => parameter.GetProperty("name").GetString() == "limit" &&
                parameter.GetProperty("schema").GetProperty("minimum").GetInt32() == 1 &&
                parameter.GetProperty("schema").GetProperty("maximum").GetInt32() == 50);
        Assert.Contains(
            listBookParameters,
            parameter => parameter.GetProperty("name").GetString() == "cursor" &&
                parameter.GetProperty("schema").GetProperty("minLength").GetInt32() == 44 &&
                parameter.GetProperty("schema").GetProperty("maxLength").GetInt32() == 44);
        Assert.Contains(
            listBookParameters,
            parameter => parameter.GetProperty("name").GetString() == "state" &&
                !IsRequired(parameter) &&
                parameter.GetProperty("schema").GetProperty("enum")
                    .EnumerateArray()
                    .Select(value => value.GetString())
                    .SequenceEqual(["Active", "Archived"]));

        JsonElement addBookRequest = schemas.GetProperty("AddBookRequest");
        string[] requiredBookProperties = addBookRequest
            .GetProperty("required")
            .EnumerateArray()
            .Select(element => Assert.IsType<string>(element.GetString()))
            .ToArray();
        Assert.Equal(["title", "format", "copyMedium"], requiredBookProperties);
        AssertStringBounds(schemas, "AddBookRequest", "title", 1, 500);
        Assert.Equal(
            16,
            addBookRequest.GetProperty("properties").GetProperty("authors")
                .GetProperty("maxItems").GetInt32());
        Assert.Equal(
            16,
            addBookRequest.GetProperty("properties").GetProperty("translators")
                .GetProperty("maxItems").GetInt32());
        AssertContributorItemBounds(addBookRequest, "authors");
        AssertContributorItemBounds(addBookRequest, "translators");
        AssertNumericBounds(addBookRequest, "publicationYear", 1, 9_999);
        AssertNumericBounds(addBookRequest, "editionNumber", 1, 1_000_000);
        AssertNumericBounds(addBookRequest, "pageCount", 1, 10_000_000);
        AssertNumericBounds(addBookRequest, "durationSeconds", 1, 10_000_000);
        AssertStringEnum(
            addBookRequest,
            "format",
            "Print",
            "EBook",
            "Audiobook");
        AssertStringEnum(
            addBookRequest,
            "copyMedium",
            "Physical",
            "Digital");

        JsonElement metadataPath = paths.GetProperty(
            "/api/v1/libraries/{libraryId}/catalog-entries/{catalogEntryId}");
        AssertCookieSecurity(metadataPath.GetProperty("get"));
        JsonElement updateMetadata = metadataPath.GetProperty("put");
        AssertCookieSecurity(updateMetadata);
        JsonElement updateCsrf = Assert.Single(
            updateMetadata.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token");
        Assert.True(IsRequired(updateCsrf));
        JsonElement updateBookRequest = schemas.GetProperty("UpdateBookMetadataRequest");
        string[] requiredUpdateProperties = updateBookRequest
            .GetProperty("required")
            .EnumerateArray()
            .Select(element => Assert.IsType<string>(element.GetString()))
            .ToArray();
        Assert.Equal(["expectedRevision", "title"], requiredUpdateProperties);
        AssertStringBounds(schemas, "UpdateBookMetadataRequest", "title", 1, 500);
        Assert.Equal(
            16,
            updateBookRequest.GetProperty("properties").GetProperty("authors")
                .GetProperty("maxItems").GetInt32());
        AssertNumericBounds(updateBookRequest, "publicationYear", 1, 9_999);
        AssertNumericBounds(updateBookRequest, "pageCount", 1, 10_000_000);
        AssertStringEnum(
            schemas.GetProperty("BookMetadataResponse"),
            "format",
            "Print",
            "EBook",
            "Audiobook");
    }

    private static void AssertCookieSecurity(JsonElement operation)
    {
        JsonElement requirement = Assert.Single(operation.GetProperty("security").EnumerateArray());
        Assert.True(requirement.TryGetProperty("cookieAuth", out JsonElement scopes));
        Assert.Empty(scopes.EnumerateArray());
    }

    private static bool IsRequired(JsonElement parameter) =>
        parameter.TryGetProperty("required", out JsonElement required) &&
        required.GetBoolean();

    private static void AssertStringBounds(
        JsonElement schemas,
        string schemaName,
        string propertyName,
        int minimum,
        int maximum)
    {
        JsonElement property = schemas
            .GetProperty(schemaName)
            .GetProperty("properties")
            .GetProperty(propertyName);
        Assert.Equal(minimum, property.GetProperty("minLength").GetInt32());
        Assert.Equal(maximum, property.GetProperty("maxLength").GetInt32());
    }

    private static void AssertNumericBounds(
        JsonElement schema,
        string propertyName,
        int minimum,
        int maximum)
    {
        JsonElement property = schema
            .GetProperty("properties")
            .GetProperty(propertyName);
        Assert.Equal(minimum, property.GetProperty("minimum").GetInt32());
        Assert.Equal(maximum, property.GetProperty("maximum").GetInt32());
    }

    private static void AssertStringEnum(
        JsonElement schema,
        string propertyName,
        params string[] expected)
    {
        string[] actual = schema
            .GetProperty("properties")
            .GetProperty(propertyName)
            .GetProperty("enum")
            .EnumerateArray()
            .Select(element => Assert.IsType<string>(element.GetString()))
            .ToArray();
        Assert.Equal(expected, actual);
    }

    private static void AssertContributorItemBounds(
        JsonElement schema,
        string propertyName)
    {
        JsonElement items = schema
            .GetProperty("properties")
            .GetProperty(propertyName)
            .GetProperty("items");
        Assert.Equal(1, items.GetProperty("minLength").GetInt32());
        Assert.Equal(300, items.GetProperty("maxLength").GetInt32());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task UnknownRoute_WhenRequested_ReturnsProblemDetails()
    {
        using var timeout = CreateTimeout();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(
            "/not-a-product-route",
            timeout.Token);
        using var document = await ReadJsonAsync(response, timeout.Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(
            404,
            document.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(
            "legivum.http.not_found",
            document.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            "/not-a-product-route",
            document.RootElement.GetProperty("instance").GetString());
        Assert.False(
            string.IsNullOrWhiteSpace(
                document.RootElement.GetProperty("traceId").GetString()));
    }

    private static CancellationTokenSource CreateTimeout() =>
        new(TimeSpan.FromSeconds(10));

    private static async Task<JsonDocument> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var document = await response.Content.ReadFromJsonAsync<JsonDocument>(
            cancellationToken);
        return Assert.IsType<JsonDocument>(document);
    }

    private static async Task<JsonDocument> ReadTrackedOpenApiAsync(
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "contracts",
            "openapi",
            "v1.json");
        await using var stream = File.OpenRead(path);
        return await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
    }
}
