using System.Collections.Concurrent;
using System.Net;
using Legivum.Host;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Foundation.Tests.Observability;

public sealed class StructuredLoggingTests
{
    private const string ExceptionCanary =
        "exception-canary-must-not-reach-logs";

    private const string PathCanary =
        "raw-path-canary-must-not-reach-logs";

    private const string QueryCanary =
        "query-canary-must-not-reach-logs";

    private const string HeaderCanary =
        "header-canary-must-not-reach-logs";

    private const string DatabaseCanary =
        "database-canary-must-not-reach-logs";

    [Fact]
    public async Task HostApplication_WhenBuilt_ConfiguresJsonUtcCorrelationLogging()
    {
        await using var app = BuildApplication();

        var jsonOptions = app.Services
            .GetRequiredService<IOptionsMonitor<JsonConsoleFormatterOptions>>()
            .CurrentValue;
        var loggerFactoryOptions = app.Services
            .GetRequiredService<IOptions<LoggerFactoryOptions>>()
            .Value;
        var filterOptions = app.Services
            .GetRequiredService<IOptions<LoggerFilterOptions>>()
            .Value;

        Assert.True(jsonOptions.IncludeScopes);
        Assert.True(jsonOptions.UseUtcTimestamp);
        Assert.Equal(
            "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
            jsonOptions.TimestampFormat);
        Assert.False(jsonOptions.JsonWriterOptions.Indented);
        Assert.Equal(
            ActivityTrackingOptions.TraceId |
                ActivityTrackingOptions.SpanId,
            loggerFactoryOptions.ActivityTrackingOptions);
        Assert.Contains(
            filterOptions.Rules,
            rule =>
                rule.CategoryName ==
                    "Microsoft.AspNetCore.Hosting.Diagnostics" &&
                rule.LogLevel == LogLevel.None);
        Assert.Contains(
            filterOptions.Rules,
            rule =>
                rule.CategoryName ==
                    "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware" &&
                rule.LogLevel == LogLevel.None);
        Assert.Contains(
            filterOptions.Rules,
            rule =>
                rule.CategoryName ==
                    "Microsoft.AspNetCore.Routing.EndpointMiddleware" &&
                rule.LogLevel == LogLevel.Warning);
        Assert.Contains(
            filterOptions.Rules,
            rule =>
                rule.CategoryName ==
                    "Microsoft.EntityFrameworkCore.Database.Connection" &&
                rule.LogLevel == LogLevel.None);
    }

    [Fact]
    public async Task HostApplication_WhenReadinessDatabaseFails_DoesNotLogConnectionDetails()
    {
        var logs = new CapturingLoggerProvider();
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(10));
        await using var app = BuildApplication(
            builder => builder.Logging.AddProvider(logs),
            DatabaseCanary);
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            using var response = await client.GetAsync(
                "/health/ready",
                timeout.Token);

            Assert.Equal(
                HttpStatusCode.ServiceUnavailable,
                response.StatusCode);

            string allLogData = string.Join(
                '\n',
                logs.Records.Select(record =>
                    record.ToSearchableText()));
            Assert.DoesNotContain(
                DatabaseCanary,
                allLogData,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "tcp://127.0.0.1:1",
                allLogData,
                StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    [Fact]
    public async Task HostApplication_WhenRequestThrows_LogsOnlyStableSanitizedEvent()
    {
        var logs = new CapturingLoggerProvider();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var app = BuildApplication(
            builder => builder.Logging.AddProvider(logs));
        app.MapGet(
            $"/test/{PathCanary}",
            ThrowUnexpectedException);
        using var client = await StartAsync(app, timeout.Token);

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"/test/{PathCanary}?secret={QueryCanary}");
            request.Headers.Add("X-Canary", HeaderCanary);
            using var response = await client.SendAsync(request, timeout.Token);

            Assert.Equal(
                HttpStatusCode.InternalServerError,
                response.StatusCode);

            var safeEvent = Assert.Single(
                logs.Records,
                record =>
                    record.Category ==
                        "Legivum.Host.Observability.SafeExceptionHandler" &&
                    record.EventId.Name == "UnexpectedRequest");

            Assert.Equal(LogLevel.Error, safeEvent.Level);
            Assert.Null(safeEvent.Exception);
            Assert.Equal(
                StatusCodes.Status500InternalServerError,
                safeEvent.Properties["StatusCode"]);
            Assert.Equal(
                "legivum.system.unexpected",
                safeEvent.Properties["ErrorCode"]);
            Assert.False(
                string.IsNullOrWhiteSpace(
                    Assert.IsType<string>(
                        safeEvent.Properties["TraceId"])));

            string allLogData = string.Join(
                '\n',
                logs.Records.Select(record => record.ToSearchableText()));
            Assert.DoesNotContain(
                ExceptionCanary,
                allLogData,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                PathCanary,
                allLogData,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                QueryCanary,
                allLogData,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                HeaderCanary,
                allLogData,
                StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    private static WebApplication BuildApplication(
        Action<WebApplicationBuilder>? configure = null,
        string databaseName = "legivum") =>
        HostApplication.Build(
        [
            "--environment=Production",
            "--urls=http://127.0.0.1:0",
            "--ConnectionStrings:Database=" +
                $"Host=127.0.0.1;Port=1;Database={databaseName};Timeout=1",
        ],
        configure);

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

    private sealed class CapturingLoggerProvider :
        ILoggerProvider,
        ISupportExternalScope
    {
        private IExternalScopeProvider? scopeProvider;

        internal ConcurrentQueue<CapturedLog> Records { get; } = [];

        public ILogger CreateLogger(string categoryName) =>
            new CapturingLogger(
                categoryName,
                Records,
                () => scopeProvider);

        public void Dispose()
        {
        }

        public void SetScopeProvider(
            IExternalScopeProvider externalScopeProvider)
        {
            scopeProvider = externalScopeProvider;
        }
    }

    private sealed class CapturingLogger(
        string category,
        ConcurrentQueue<CapturedLog> records,
        Func<IExternalScopeProvider?> getScopeProvider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull =>
            null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var properties =
                state as IEnumerable<KeyValuePair<string, object?>>;
            var scopes = new List<string>();
            getScopeProvider()?.ForEachScope(
                static (scope, capturedScopes) =>
                {
                    capturedScopes.Add(scope?.ToString() ?? string.Empty);
                    if (scope is IEnumerable<KeyValuePair<string, object?>>
                        scopeProperties)
                    {
                        capturedScopes.AddRange(
                            scopeProperties.Select(
                                property =>
                                    $"{property.Key}={property.Value}"));
                    }
                },
                scopes);
            records.Enqueue(
                new CapturedLog(
                    category,
                    logLevel,
                    eventId,
                    formatter(state, exception),
                    exception?.ToString(),
                    properties?.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value) ??
                        new Dictionary<string, object?>(),
                    scopes));
        }
    }

    private sealed record CapturedLog(
        string Category,
        LogLevel Level,
        EventId EventId,
        string Message,
        string? Exception,
        IReadOnlyDictionary<string, object?> Properties,
        IReadOnlyCollection<string> Scopes)
    {
        internal string ToSearchableText() =>
            string.Join(
                '|',
                Category,
                EventId.Id,
                EventId.Name,
                Message,
                Exception,
                string.Join(
                    ',',
                    Properties.Select(
                        property =>
                            $"{property.Key}={property.Value}")),
                string.Join(',', Scopes));
    }
}
