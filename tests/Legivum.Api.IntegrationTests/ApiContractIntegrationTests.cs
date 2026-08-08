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

        JsonElement paths = document.RootElement.GetProperty("paths");
        AssertCookieSecurity(paths.GetProperty("/api/v1/auth/me").GetProperty("get"));
        JsonElement logout = paths.GetProperty("/api/v1/auth/logout").GetProperty("post");
        AssertCookieSecurity(logout);
        JsonElement csrfHeader = Assert.Single(
            logout.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-CSRF-Token");
        Assert.True(csrfHeader.GetProperty("required").GetBoolean());
        Assert.Equal("header", csrfHeader.GetProperty("in").GetString());

        JsonElement schemas = components.GetProperty("schemas");
        AssertStringBounds(schemas, "CompleteSetupRequest", "credential", 46, 46);
        AssertStringBounds(schemas, "CompleteSetupRequest", "username", 3, 64);
        AssertStringBounds(schemas, "CompleteSetupRequest", "password", 12, 128);
        AssertStringBounds(schemas, "LoginRequest", "username", 3, 64);
        AssertStringBounds(schemas, "LoginRequest", "password", 1, 128);
    }

    private static void AssertCookieSecurity(JsonElement operation)
    {
        JsonElement requirement = Assert.Single(operation.GetProperty("security").EnumerateArray());
        Assert.True(requirement.TryGetProperty("cookieAuth", out JsonElement scopes));
        Assert.Empty(scopes.EnumerateArray());
    }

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
