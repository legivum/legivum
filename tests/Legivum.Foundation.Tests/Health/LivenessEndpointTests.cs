using System.Net;
using System.Text;
using Legivum.Host;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace Legivum.Foundation.Tests.Health;

public sealed class LivenessEndpointTests
{
    private const string HealthyBody =
        """{"status":"healthy"}""";

    [Fact]
    public async Task Liveness_WhenDatabaseIsBroken_ReturnsExactDependencyFreeContract()
    {
        var dependency = new DependencyHealthCheck();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var app = BuildApplication(
            builder => builder.Services
                .AddHealthChecks()
                .AddCheck("dependency-spy", dependency));
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            using var getResponse = await client.GetAsync(
                "/health/live",
                timeout.Token);
            byte[] getBody = await getResponse.Content.ReadAsByteArrayAsync(
                timeout.Token);

            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            Assert.Equal(
                Encoding.UTF8.GetBytes(HealthyBody),
                getBody);
            Assert.Equal(20, getResponse.Content.Headers.ContentLength);
            Assert.Equal(
                "application/json; charset=utf-8",
                getResponse.Content.Headers.ContentType?.ToString());
            AssertNoCache(getResponse);

            using var headRequest = new HttpRequestMessage(
                HttpMethod.Head,
                "/health/live");
            using var headResponse = await client.SendAsync(
                headRequest,
                timeout.Token);
            byte[] headBody = await headResponse.Content.ReadAsByteArrayAsync(
                timeout.Token);

            Assert.Equal(HttpStatusCode.OK, headResponse.StatusCode);
            Assert.Empty(headBody);
            Assert.Equal(20, headResponse.Content.Headers.ContentLength);
            Assert.Equal(
                "application/json; charset=utf-8",
                headResponse.Content.Headers.ContentType?.ToString());
            AssertNoCache(headResponse);
            Assert.Equal(0, dependency.InvocationCount);
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    [Fact]
    public async Task Liveness_WhenMethodIsUnsupported_ReturnsExactMethodContract()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var app = BuildApplication();
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            HttpMethod[] methods =
            [
                HttpMethod.Post,
                HttpMethod.Put,
                HttpMethod.Patch,
                HttpMethod.Delete,
                HttpMethod.Options,
                new HttpMethod("PURGE"),
            ];

            foreach (var method in methods)
            {
                using var request = new HttpRequestMessage(
                    method,
                    "/health/live");
                using var response = await client.SendAsync(
                    request,
                    timeout.Token);

                Assert.Equal(
                    HttpStatusCode.MethodNotAllowed,
                    response.StatusCode);
                Assert.Equal(
                    ["GET", "HEAD"],
                    response.Content.Headers.Allow);
                AssertNoCache(response);
            }
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    [Fact]
    public async Task Readiness_WhenDatabaseIsUnreachable_ReturnsExactSanitizedContract()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var app = BuildApplication();
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            using var getResponse = await client.GetAsync(
                "/health/ready",
                timeout.Token);
            string getBody = await getResponse.Content.ReadAsStringAsync(
                timeout.Token);

            Assert.Equal(
                HttpStatusCode.ServiceUnavailable,
                getResponse.StatusCode);
            Assert.Equal("""{"status":"unhealthy"}""", getBody);
            Assert.Equal(22, getResponse.Content.Headers.ContentLength);
            Assert.Equal(
                "application/json; charset=utf-8",
                getResponse.Content.Headers.ContentType?.ToString());
            Assert.DoesNotContain(
                "legivum",
                getBody,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                "127.0.0.1",
                getBody,
                StringComparison.Ordinal);
            AssertNoCache(getResponse);

            using var headRequest = new HttpRequestMessage(
                HttpMethod.Head,
                "/health/ready");
            using var headResponse = await client.SendAsync(
                headRequest,
                timeout.Token);

            Assert.Equal(
                HttpStatusCode.ServiceUnavailable,
                headResponse.StatusCode);
            Assert.Empty(
                await headResponse.Content.ReadAsByteArrayAsync(
                    timeout.Token));
            Assert.Equal(22, headResponse.Content.Headers.ContentLength);
            AssertNoCache(headResponse);

            using var postResponse = await client.PostAsync(
                "/health/ready",
                content: null,
                timeout.Token);
            Assert.Equal(
                HttpStatusCode.MethodNotAllowed,
                postResponse.StatusCode);
            Assert.Equal(
                ["GET", "HEAD"],
                postResponse.Content.Headers.Allow);
            AssertNoCache(postResponse);
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    private static WebApplication BuildApplication(
        Action<WebApplicationBuilder>? configure = null) =>
        HostApplication.Build(
        [
            "--environment=Production",
            "--urls=http://127.0.0.1:0",
            "--ConnectionStrings:Database=Host=127.0.0.1;Port=1;Database=legivum;Timeout=1",
        ],
        configure);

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

    private static void AssertNoCache(
        HttpResponseMessage response)
    {
        Assert.Equal(
            "no-store, no-cache",
            response.Headers.CacheControl?.ToString());
        Assert.Equal(
            ["no-cache"],
            response.Headers.Pragma.Select(value => value.Name));
        Assert.Equal(
            "Thu, 01 Jan 1970 00:00:00 GMT",
            response.Content.Headers.GetValues("Expires").Single());
    }

    private sealed class DependencyHealthCheck : IHealthCheck
    {
        internal int InvocationCount { get; private set; }

        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            InvocationCount++;
            return Task.FromResult(
                HealthCheckResult.Unhealthy("Must not run."));
        }
    }
}
