using Legivum.Host;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

namespace Legivum.Foundation.Tests.Observability;

public sealed class OpenTelemetryConfigurationTests
{
    private const string MissingEndpointMessage =
        "OpenTelemetry OTLP endpoint is required when telemetry export is enabled.";

    private const string InvalidEndpointMessage =
        "OpenTelemetry OTLP endpoint must be an absolute HTTP or HTTPS URI without user information, query, or fragment.";

    [Fact]
    public async Task HostApplication_WhenTelemetryIsNotEnabled_DoesNotRegisterProviders()
    {
        await using var app = BuildApplication();

        Assert.Null(app.Services.GetService<TracerProvider>());
        Assert.Null(app.Services.GetService<MeterProvider>());
        Assert.Null(app.Services.GetService<LoggerProvider>());
    }

    [Fact]
    public void HostApplication_WhenTelemetryIsEnabledWithoutEndpoint_FailsSafely()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => BuildApplication(
                "--Observability:OpenTelemetry:Enabled=true"));

        Assert.Equal(MissingEndpointMessage, exception.Message);
    }

    [Theory]
    [InlineData("collector:4317")]
    [InlineData("ftp://collector.example:4317")]
    [InlineData("https://user:password@collector.example:4317")]
    [InlineData("https://collector.example:4317?token=secret")]
    [InlineData("https://collector.example:4317#secret")]
    public void HostApplication_WhenTelemetryEndpointIsInvalid_FailsWithoutReflectingValue(
        string endpoint)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => BuildApplication(
                "--Observability:OpenTelemetry:Enabled=true",
                $"--OTEL_EXPORTER_OTLP_ENDPOINT={endpoint}"));

        Assert.Equal(InvalidEndpointMessage, exception.Message);
        Assert.DoesNotContain(endpoint, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostApplication_WhenTelemetryIsExplicitlyConfigured_RegistersAllProviders()
    {
        await using var app = BuildApplication(
            "--Observability:OpenTelemetry:Enabled=true",
            "--OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317/otel");

        Assert.NotNull(app.Services.GetService<TracerProvider>());
        Assert.NotNull(app.Services.GetService<MeterProvider>());
        Assert.NotNull(app.Services.GetService<LoggerProvider>());
    }

    private static WebApplication BuildApplication(params string[] options)
    {
        string[] requiredOptions =
        [
            "--environment=Production",
            "--urls=http://127.0.0.1:0",
            "--ConnectionStrings:Database=Host=127.0.0.1;Database=legivum",
        ];

        return HostApplication.Build([.. requiredOptions, .. options]);
    }
}
