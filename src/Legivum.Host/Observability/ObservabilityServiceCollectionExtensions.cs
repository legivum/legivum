using System.Reflection;
using Legivum.Modules.IdentityAccess;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Legivum.Host.Observability;

internal static class ObservabilityServiceCollectionExtensions
{
    private const string ServiceNamespace = "Legivum";
    private const string ServiceName = "Legivum.Host";

    private const string ServerRequestDurationMetric =
        "http.server.request.duration";

    private const int ServerMetricCardinalityLimit = 256;

    private static readonly string[] AllowedServerMetricTags =
    [
        "error.type",
        "http.request.method",
        "http.response.status_code",
        "http.route",
        "network.protocol.version",
        "url.scheme",
    ];

    internal static IServiceCollection AddLegivumObservability(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<OpenTelemetryBuilder>?
            configureTelemetryExportersForTests = null)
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
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options =>
                {
                    options.Filter = static context =>
                        !context.Request.Path.StartsWithSegments(
                            "/health",
                            StringComparison.Ordinal);
                    options.RecordException = false;
                })
                .AddProcessor(
                    new SanitizedServerActivityProcessor()))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddMeter("System.Runtime")
                .AddMeter(ModuleRegistration.AuditRetentionMeterName)
                .SetExemplarFilter(ExemplarFilterType.AlwaysOff)
                .AddView(
                    ServerRequestDurationMetric,
                    new MetricStreamConfiguration
                    {
                        TagKeys = AllowedServerMetricTags,
                        CardinalityLimit =
                            ServerMetricCardinalityLimit,
                    }))
            .WithLogging(logging => logging.AddProcessor(
                new SanitizedLogRecordProcessor()));

        if (configureTelemetryExportersForTests is null)
        {
            openTelemetry.UseOtlpExporter();
        }
        else
        {
            configureTelemetryExportersForTests(openTelemetry);
        }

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
