using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Legivum.Host;
using Legivum.Host.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Foundation.Tests.Hosting;

public sealed class HostApplicationTests
{
    private const string ExceptionCanary = "exception-canary-must-not-leak";

    [Fact]
    public async Task HostApplication_WhenApiRootRequested_ReturnsVersionedContract()
    {
        using var timeout = CreateTimeout();
        await using var app = CreateApplication();
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            using var response = await client.GetAsync("/api/v1", timeout.Token);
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
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    [Fact]
    public async Task HostApplication_WhenOpenApiRequested_ReturnsOpenApi31Contract()
    {
        using var timeout = CreateTimeout();
        await using var app = CreateApplication();
        using var client = await StartAsync(app, timeout.Token);

        try
        {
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
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    [Fact]
    public async Task HostApplication_WhenUnknownRouteRequested_ReturnsProblemDetails()
    {
        using var timeout = CreateTimeout();
        await using var app = CreateApplication();
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            using var response = await client.GetAsync(
                "/not-a-product-route",
                timeout.Token);
            using var document = await ReadJsonAsync(response, timeout.Token);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            AssertProblemDetails(
                response,
                document.RootElement,
                StatusCodes.Status404NotFound,
                "legivum.http.not_found",
                "/not-a-product-route");
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    [Fact]
    public async Task HostApplication_WhenUnhandledExceptionOccurs_ReturnsSanitizedProblemDetails()
    {
        using var timeout = CreateTimeout();
        await using var app = CreateApplication();
        app.MapGet(
            "/test/unhandled-exception",
            ThrowUnexpectedException);
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            using var response = await client.GetAsync(
                "/test/unhandled-exception",
                timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            using var document = JsonDocument.Parse(body);

            Assert.Equal(
                HttpStatusCode.InternalServerError,
                response.StatusCode);
            AssertProblemDetails(
                response,
                document.RootElement,
                StatusCodes.Status500InternalServerError,
                "legivum.system.unexpected",
                "/test/unhandled-exception");
            Assert.DoesNotContain(
                ExceptionCanary,
                body,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                nameof(InvalidOperationException),
                body,
                StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    [Fact]
    public void ProblemDetailsPolicy_WhenTraceIdConflicts_UsesCurrentRequestCorrelationId()
    {
        using var activity = new Activity("problem-details-test").Start();
        var httpContext = new DefaultHttpContext
        {
            TraceIdentifier = "request-trace-id",
        };
        var problem = new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
        };
        problem.Extensions["traceId"] = "forged-trace-id";

        ProblemDetailsPolicy.Customize(
            new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problem,
            });

        Assert.Equal(activity.Id, problem.Extensions["traceId"]);
    }

    [Fact]
    public void HostApplication_WithoutDatabaseConnectionString_FailsSafely()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => HostApplication.Build(
            [
                "--ConnectionStrings:Database=",
            ]));

        Assert.Equal(
            "The Database connection string is required.",
            exception.Message);
    }

    private static WebApplication CreateApplication() =>
        HostApplication.Build(
        [
            "--environment",
            "Production",
            "--urls",
            "http://127.0.0.1:0",
            "--ConnectionStrings:Database",
            "Host=127.0.0.1;Database=legivum",
        ]);

    private static CancellationTokenSource CreateTimeout() =>
        new(TimeSpan.FromSeconds(10));

    private static IResult ThrowUnexpectedException() =>
        throw new InvalidOperationException(ExceptionCanary);

    private static async Task<HttpClient> StartAsync(
        WebApplication app,
        CancellationToken cancellationToken)
    {
        await app.StartAsync(cancellationToken);

        var server = app.Services.GetRequiredService<IServer>();
        var addresses = server.Features.Get<IServerAddressesFeature>();
        var address = Assert.Single(addresses?.Addresses ?? []);

        return new HttpClient
        {
            BaseAddress = new Uri(address),
        };
    }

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

    private static void AssertProblemDetails(
        HttpResponseMessage response,
        JsonElement problem,
        int expectedStatus,
        string expectedCode,
        string expectedInstance)
    {
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(expectedStatus, problem.GetProperty("status").GetInt32());
        Assert.Equal(
            expectedCode,
            problem.GetProperty("code").GetString());
        Assert.Equal(
            expectedInstance,
            problem.GetProperty("instance").GetString());
        Assert.False(
            string.IsNullOrWhiteSpace(
                problem.GetProperty("traceId").GetString()));
    }
}
