using System.Net;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using Xunit;

namespace Legivum.Foundation.Tests.Observability;

public sealed partial class ThreeSignalExportTests
{
    [Fact]
    public async Task LibraryPullCursorQuery_IsAbsentFromExportedTelemetryAndProblemDetails()
    {
        const string cursor = "library-pull-cursor-canary-must-not-be-exported";
        var activities = new CapturingActivityExporter();
        var logs = new CapturingLogExporter();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var app = BuildApplication(telemetry => telemetry
            .WithTracing(tracing => tracing.AddProcessor(new SimpleActivityExportProcessor(activities)))
            .WithLogging(logging => logging.AddProcessor(new SimpleLogRecordExportProcessor(logs))));
        using var client = await StartAsync(app, timeout.Token);
        try
        {
            using var response = await client.GetAsync("/api/v1/sync/libraries?cursor=" + cursor, timeout.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.DoesNotContain(cursor, await response.Content.ReadAsStringAsync(timeout.Token), StringComparison.Ordinal);
            await activities.WaitForExportAsync(timeout.Token);
            ActivitySnapshot activity = Assert.Single(activities.Records,
                item => item.Tags.GetValueOrDefault("http.route") == "/api/v1/sync/libraries");
            Assert.DoesNotContain(cursor, activity.ToSearchableText(), StringComparison.Ordinal);
            Assert.DoesNotContain(cursor, string.Join('\n', logs.Records.Select(item => item.ToSearchableText())), StringComparison.Ordinal);
            Assert.False(activity.Tags.ContainsKey("url.query"));
            Assert.False(activity.Tags.ContainsKey("url.full"));
        }
        finally { await app.StopAsync(timeout.Token); }
    }
}
