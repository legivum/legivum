using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Legivum.Host.Observability;

internal static class ObservabilityServiceCollectionExtensions
{
    private const string ServiceNamespace = "Legivum";
    private const string ServiceName = "Legivum.Host";

    internal static IServiceCollection AddLegivumObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);

        var telemetry = OpenTelemetryConfiguration.From(configuration);
        services.AddSingleton(telemetry);

        if (!telemetry.Enabled)
        {
            return services;
        }

        var openTelemetry = services
            .AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(
                serviceName: ServiceName,
                serviceNamespace: ServiceNamespace,
                serviceVersion: GetServiceVersion()))
            .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation())
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddMeter("System.Runtime"));

        openTelemetry.UseOtlpExporter();

        return services;
    }

    private static string GetServiceVersion()
    {
        var attribute = typeof(HostApplication)
            .Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>();

        return attribute?.InformationalVersion ??
            typeof(HostApplication).Assembly.GetName().Version?.ToString() ??
            "0.0.0";
    }
}
