using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Legivum.BuildingBlocks.Security;
using Legivum.Host;
using Legivum.Host.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Foundation.Tests.Hosting;

public sealed class HostApplicationTests
{
    private const string ExceptionCanary = "exception-canary-must-not-leak";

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

    [Fact]
    public void CanonicalOrigin_DefaultsToLoopbackHttpAndRejectsUnsafeConfiguration()
    {
        IConfiguration defaults = new ConfigurationBuilder().Build();
        Assert.Equal(
            CanonicalOriginPolicy.DefaultOrigin,
            CanonicalOriginPolicy.Resolve(defaults).AbsoluteUri.TrimEnd('/'));

        IConfiguration hostile = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CanonicalOriginPolicy.ConfigurationKey] = "http://public.example",
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() =>
            CanonicalOriginPolicy.Resolve(hostile));
    }

    [Fact]
    public void CanonicalOrigin_AllowsExplicitInsecureHttpWithoutWeakeningUrlValidation()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CanonicalOriginPolicy.ConfigurationKey] = "http://192.168.1.29:8080",
                [CanonicalOriginPolicy.InsecureHttpConfigurationKey] = "true",
            })
            .Build();

        Assert.Equal("http://192.168.1.29:8080/", CanonicalOriginPolicy.Resolve(configuration).AbsoluteUri);

        foreach (string origin in new[]
        {
            "http://user@192.168.1.29:8080",
            "http://192.168.1.29:8080/subpath",
            "http://192.168.1.29:8080/?token=value",
            "http://8.8.8.8:8080/",
            "http://books.example:8080/",
        })
        {
            configuration[CanonicalOriginPolicy.ConfigurationKey] = origin;
            Assert.Throws<InvalidOperationException>(() => CanonicalOriginPolicy.Resolve(configuration));
        }
    }

    [Fact]
    public void HostApplication_WithInvalidCanonicalOrigin_FailsBeforeStartup()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => HostApplication.Build(
            [
                "--ConnectionStrings:Database=Host=127.0.0.1;Database=legivum",
                "--LEGIVUM_ORIGIN=http://hostile.example",
            ]));

        Assert.Equal("The canonical origin is invalid.", exception.Message);
        Assert.DoesNotContain("hostile.example", exception.Message, StringComparison.Ordinal);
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
