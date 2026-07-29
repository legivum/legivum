using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using Legivum.Host;
using Legivum.Host.Observability;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

namespace Legivum.Foundation.Tests.Observability;

[Collection(TelemetryExportTestGroup.Name)]
public sealed partial class ThreeSignalExportTests
{
    private const string ExceptionCanary =
        "exception-canary-must-not-be-exported";

    private const string ResourceIdCanary =
        "resource-id-canary-must-not-be-exported";

    private const string QueryCanary =
        "query-canary-must-not-be-exported";

    private const string UserAgentCanary =
        "user-agent-canary-must-not-be-exported";

    private const string HostCanary =
        "host-canary-must-not-be-exported";

    private const string AuthorizationCanary =
        "authorization-canary-must-not-be-exported";

    private const string BodyCanary =
        "body-canary-must-not-be-exported";

    private const string TestRoute =
        "/test/telemetry/{resourceId}";

    private static readonly HashSet<string> AllowedServerMetricTags =
    [
        "error.type",
        "http.request.method",
        "http.response.status_code",
        "http.route",
        "network.protocol.version",
        "url.scheme",
    ];

    [Fact]
    public async Task EnabledTelemetry_WhenRequestFails_ExportsSanitizedCorrelatedSignals()
    {
        var activityExporter = new CapturingActivityExporter();
        var logExporter = new CapturingLogExporter();
        var metricExporter = new CapturingMetricExporter();
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(15));
        await using var app = BuildApplication(
            openTelemetry => openTelemetry
                .WithTracing(tracing => tracing.AddProcessor(
                    new SimpleActivityExportProcessor(activityExporter)))
                .WithMetrics(metrics => metrics.AddReader(
                    new BaseExportingMetricReader(metricExporter)))
                .WithLogging(logging => logging.AddProcessor(
                    new SimpleLogRecordExportProcessor(logExporter))));
        app.MapPost(
            TestRoute,
            ThrowTelemetryException);
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            using var healthResponse = await client.GetAsync(
                "/health/live",
                timeout.Token);
            Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"/test/telemetry/{ResourceIdCanary}" +
                    $"?{QueryCanary}={QueryCanary}")
            {
                Content = new StringContent(BodyCanary),
            };
            request.Headers.Host = $"{HostCanary}.example";
            request.Headers.UserAgent.ParseAdd(UserAgentCanary);
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue(
                    "Bearer",
                    AuthorizationCanary);

            using (var response = await client.SendAsync(
                request,
                timeout.Token))
            {
                Assert.Equal(
                    HttpStatusCode.InternalServerError,
                    response.StatusCode);
            }

            await activityExporter.WaitForExportAsync(timeout.Token);

            var tracerProvider = app.Services
                .GetRequiredService<TracerProvider>();
            var meterProvider = app.Services
                .GetRequiredService<MeterProvider>();
            var loggerProvider = app.Services
                .GetRequiredService<LoggerProvider>();

            Assert.True(tracerProvider.ForceFlush(5_000));
            Assert.True(meterProvider.ForceFlush(5_000));
            Assert.True(loggerProvider.ForceFlush(5_000));

            AssertFixedResource(tracerProvider);
            AssertFixedResource(meterProvider);
            AssertFixedResource(loggerProvider);

            var serverTrace = Assert.Single(
                activityExporter.Records,
                activity =>
                    activity.Kind == ActivityKind.Server &&
                    activity.Tags.GetValueOrDefault("http.route") ==
                        TestRoute);
            Assert.Equal($"POST {TestRoute}", serverTrace.DisplayName);
            Assert.Equal(
                "POST",
                serverTrace.Tags["http.request.method"]);
            Assert.Equal(
                "500",
                serverTrace.Tags["http.response.status_code"]);
            Assert.DoesNotContain(
                activityExporter.Records,
                activity =>
                    activity.Kind == ActivityKind.Server &&
                    activity.Tags.GetValueOrDefault("http.route") ==
                        "/health/live");

            var safeLog = Assert.Single(
                logExporter.Records,
                log =>
                    log.Category ==
                        "Legivum.Host.Observability.SafeExceptionHandler" &&
                    log.EventName == "UnexpectedRequest");
            Assert.Equal(LogLevel.Error, safeLog.Level);
            Assert.Null(safeLog.Exception);
            Assert.Equal(serverTrace.TraceId, safeLog.TraceId);

            var serverMetric = Assert.Single(
                metricExporter.Records,
                metric =>
                    metric.Name == "http.server.request.duration");
            var requestPoint = Assert.Single(
                serverMetric.Points,
                point =>
                    point.Tags.GetValueOrDefault("http.route") ==
                        TestRoute);
            Assert.Equal(
                "POST",
                requestPoint.Tags["http.request.method"]);
            Assert.Equal(
                "500",
                requestPoint.Tags["http.response.status_code"]);
            Assert.False(requestPoint.HasExemplars);
            Assert.All(
                requestPoint.Tags.Keys,
                key => Assert.Contains(
                    key,
                    AllowedServerMetricTags));
            Assert.Contains(
                metricExporter.Records,
                metric => metric.MeterName == "System.Runtime");

            string exportedData = string.Join(
                '\n',
                activityExporter.Records
                    .Select(record => record.ToSearchableText())
                    .Concat(logExporter.Records.Select(
                        record => record.ToSearchableText()))
                    .Concat(metricExporter.Records.Select(
                        record => record.ToSearchableText())));
            foreach (string canary in GetCanaries())
            {
                Assert.DoesNotContain(
                    canary,
                    exportedData,
                    StringComparison.Ordinal);
            }
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    [Fact]
    public void ServerActivityProcessor_WhenSensitiveTagsExist_RemovesAndNormalizesThem()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = static _ => true,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        using var source = new ActivitySource(
            "Legivum.Foundation.Tests");
        using var activity = source.StartActivity(
            "raw server activity",
            ActivityKind.Server);
        Assert.NotNull(activity);

        activity.SetTag("http.request.method", "GET");
        activity.SetTag("http.route", "/books/{bookId}");
        activity.SetTag("url.path", $"/books/{ResourceIdCanary}");
        activity.SetTag(
            "http.request.header.x-canary",
            AuthorizationCanary);
        activity.TraceStateString = QueryCanary;
        activity.Stop();

        new SanitizedServerActivityProcessor().OnEnd(activity);

        Assert.Equal("GET /books/{bookId}", activity.DisplayName);
        Assert.Equal(
            "/books/{bookId}",
            activity.GetTagItem("http.route"));
        Assert.Null(activity.GetTagItem("url.path"));
        Assert.Null(
            activity.GetTagItem(
                "http.request.header.x-canary"));
        Assert.Null(activity.TraceStateString);
    }

    private static WebApplication BuildApplication(
        Action<OpenTelemetryBuilder> configureTelemetryExporters) =>
        HostApplication.Build(
        [
            "--environment=Production",
            "--urls=http://127.0.0.1:0",
            "--ConnectionStrings:Database=Host=127.0.0.1;Database=legivum",
            "--Observability:OpenTelemetry:Enabled=true",
            "--OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317",
        ],
        configureTelemetryExportersForTests:
            configureTelemetryExporters);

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

    private static IResult ThrowTelemetryException() =>
        throw new InvalidOperationException(ExceptionCanary);

    private static void AssertFixedResource(BaseProvider provider)
    {
        var attributes = provider
            .GetResource()
            .Attributes
            .ToDictionary(
                attribute => attribute.Key,
                attribute => attribute.Value?.ToString());
        var version = typeof(HostApplication)
            .Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        Assert.Equal("Legivum", attributes["service.namespace"]);
        Assert.Equal("Legivum.Host", attributes["service.name"]);
        Assert.False(string.IsNullOrWhiteSpace(version));
        Assert.Equal(version, attributes["service.version"]);
    }

    private static string[] GetCanaries() =>
    [
        ExceptionCanary,
        ResourceIdCanary,
        QueryCanary,
        UserAgentCanary,
        HostCanary,
        AuthorizationCanary,
        BodyCanary,
    ];

    private sealed class CapturingActivityExporter :
        BaseExporter<Activity>
    {
        private readonly TaskCompletionSource exported =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal ConcurrentQueue<ActivitySnapshot> Records { get; } = [];

        internal Task WaitForExportAsync(
            CancellationToken cancellationToken) =>
            exported.Task.WaitAsync(cancellationToken);

        public override ExportResult Export(
            in Batch<Activity> batch)
        {
            foreach (var activity in batch)
            {
                Records.Enqueue(ActivitySnapshot.From(activity));
            }

            exported.TrySetResult();
            return ExportResult.Success;
        }
    }

    private sealed class CapturingLogExporter :
        BaseExporter<LogRecord>
    {
        internal ConcurrentQueue<LogSnapshot> Records { get; } = [];

        public override ExportResult Export(
            in Batch<LogRecord> batch)
        {
            foreach (var log in batch)
            {
                Records.Enqueue(LogSnapshot.From(log));
            }

            return ExportResult.Success;
        }
    }

    private sealed class CapturingMetricExporter :
        BaseExporter<Metric>
    {
        internal ConcurrentQueue<MetricSnapshot> Records { get; } = [];

        public override ExportResult Export(
            in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                var points = new List<MetricPointSnapshot>();
                foreach (ref readonly var point in metric.GetMetricPoints())
                {
                    points.Add(MetricPointSnapshot.From(point));
                }

                Records.Enqueue(
                    new MetricSnapshot(
                        metric.Name,
                        metric.MeterName,
                        points));
            }

            return ExportResult.Success;
        }
    }

    private sealed record ActivitySnapshot(
        string DisplayName,
        string OperationName,
        ActivityKind Kind,
        string TraceId,
        IReadOnlyDictionary<string, string?> Tags,
        IReadOnlyCollection<string> Events,
        string? TraceState)
    {
        internal static ActivitySnapshot From(Activity activity) =>
            new(
                activity.DisplayName,
                activity.OperationName,
                activity.Kind,
                activity.TraceId.ToString(),
                activity.TagObjects.ToDictionary(
                    tag => tag.Key,
                    tag => tag.Value?.ToString()),
                activity.Events.Select(
                    activityEvent => string.Join(
                        '|',
                        activityEvent.Name,
                        string.Join(
                            ',',
                            activityEvent.Tags.Select(
                                tag =>
                                    $"{tag.Key}={tag.Value}"))))
                    .ToArray(),
                activity.TraceStateString);

        internal string ToSearchableText() =>
            string.Join(
                '|',
                DisplayName,
                OperationName,
                Kind,
                TraceId,
                TraceState,
                string.Join(
                    ',',
                    Tags.Select(tag => $"{tag.Key}={tag.Value}")),
                string.Join(',', Events));
    }

    private sealed record LogSnapshot(
        string? Category,
        LogLevel Level,
        string? EventName,
        string? Body,
        string? FormattedMessage,
        string? Exception,
        string TraceId,
        IReadOnlyDictionary<string, string?> Attributes,
        IReadOnlyCollection<string> Scopes)
    {
        internal static LogSnapshot From(LogRecord log)
        {
            var scopes = new List<string>();
            log.ForEachScope(
                static (scope, state) =>
                    state.Add(scope.ToString() ?? string.Empty),
                scopes);

            return new LogSnapshot(
                log.CategoryName,
                log.LogLevel,
                log.EventId.Name,
                log.Body,
                log.FormattedMessage,
                log.Exception?.ToString(),
                log.TraceId.ToString(),
                log.Attributes?.ToDictionary(
                    attribute => attribute.Key,
                    attribute => attribute.Value?.ToString()) ??
                    new Dictionary<string, string?>(),
                scopes);
        }

        internal string ToSearchableText() =>
            string.Join(
                '|',
                Category,
                Level,
                EventName,
                Body,
                FormattedMessage,
                Exception,
                TraceId,
                string.Join(
                    ',',
                    Attributes.Select(
                        attribute =>
                            $"{attribute.Key}={attribute.Value}")),
                string.Join(',', Scopes));
    }

    private sealed record MetricSnapshot(
        string Name,
        string MeterName,
        IReadOnlyCollection<MetricPointSnapshot> Points)
    {
        internal string ToSearchableText() =>
            string.Join(
                '|',
                Name,
                MeterName,
                string.Join(
                    ',',
                    Points.Select(point => point.ToSearchableText())));
    }

    private sealed record MetricPointSnapshot(
        IReadOnlyDictionary<string, string?> Tags,
        bool HasExemplars)
    {
        internal static MetricPointSnapshot From(
            in MetricPoint point)
        {
            var tags = new Dictionary<string, string?>();
            foreach (var tag in point.Tags)
            {
                tags.Add(tag.Key, tag.Value?.ToString());
            }

            return new MetricPointSnapshot(
                tags,
                point.TryGetExemplars(out _));
        }

        internal string ToSearchableText() =>
            string.Join(
                ',',
                Tags.Select(tag => $"{tag.Key}={tag.Value}"),
                $"hasExemplars={HasExemplars}");
    }
}
