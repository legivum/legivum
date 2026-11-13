using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// This probe uses only the pre-cover public API and can run unchanged against
// the supported pre-feature revision on the same runner. It never resets data.
public sealed class NoCoverBookListPerformanceTests : IAsyncLifetime
{
    private readonly IdentityAccessWebApplicationFactory factory = new();
    public ValueTask InitializeAsync() => factory.InitializeAsync();
    public ValueTask DisposeAsync() => factory.DisposeAsync();

    [Fact]
    [Trait("Category", "Performance")]
    public async Task MeasureNoCoverBookListOnOneThousandBooks()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        string credential = await factory.IssueSetupCredentialAsync(timeout.Token);
        using HttpResponseMessage setup = await client.PostAsJsonAsync("/api/v1/setup/complete", new
        {
            credential,
            username = "BenchmarkOwner",
            password = "benchmark-only-password-2026!",
        }, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        string cookie = string.Join("; ", setup.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]));
        using JsonDocument session = JsonDocument.Parse(await setup.Content.ReadAsByteArrayAsync(timeout.Token));
        string csrf = session.RootElement.GetProperty("csrfToken").GetString()!;
        using HttpResponseMessage library = await SendAsync(HttpMethod.Post, "/api/v1/libraries", new { name = "Benchmark" });
        Assert.Equal(HttpStatusCode.Created, library.StatusCode);
        using JsonDocument created = JsonDocument.Parse(await library.Content.ReadAsByteArrayAsync(timeout.Token));
        string books = $"/api/v1/libraries/{created.RootElement.GetProperty("id").GetGuid():D}/books";
        for (int index = 0; index < 1000; index++)
        {
            using HttpResponseMessage response = await SendAsync(HttpMethod.Post, books,
                new { title = "Benchmark book", format = "Print", copyMedium = "Physical" });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
        var rounds = new List<LatencySummary>();
        for (int round = 0; round < 3; round++)
            rounds.Add(await ApiPerformanceArtifact.MeasureAsync(async () =>
            {
                using HttpResponseMessage response = await SendAsync(HttpMethod.Get, books, null);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using JsonDocument page = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
                Assert.InRange(page.RootElement.GetProperty("items").GetArrayLength(), 1, 100);
            }));
        await ApiPerformanceArtifact.WriteAsync("no-cover-list", new
        {
            datasetBooks = 1000,
            covers = 0,
            protocol = "in-process HTTP pipeline + real PostgreSQL; excludes TCP; 20 warmups and 200 samples per round; nearest-rank percentiles",
            rounds,
            comparisonMillisecondsP95 = rounds.Select(item => item.DurationMillisecondsP95).Order().ElementAt(1),
        }, timeout.Token);

        async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
            if (body is not null)
            {
                request.Headers.TryAddWithoutValidation("X-CSRF-Token", csrf);
                request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
                request.Content = JsonContent.Create(body);
            }
            return await client.SendAsync(request, timeout.Token);
        }
    }
}

internal sealed record LatencySummary(int Samples, double DurationMillisecondsP50, double DurationMillisecondsP95,
    double MaximumDurationMilliseconds);

internal static class ApiPerformanceArtifact
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    internal static async Task<LatencySummary> MeasureAsync(Func<Task> action)
    {
        for (int index = 0; index < 20; index++) await action();
        var durations = new double[200];
        for (int index = 0; index < durations.Length; index++)
        {
            long started = Stopwatch.GetTimestamp();
            await action();
            durations[index] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        Array.Sort(durations);
        return new LatencySummary(durations.Length, durations[99], durations[189], durations[^1]);
    }

    internal static async Task WriteAsync(string scenario, object observations, CancellationToken cancellationToken)
    {
        DirectoryInfo? root = new(Directory.GetCurrentDirectory());
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, ".legivum"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("Benchmark repository root was not found.");
        string revision = Git("rev-parse", "HEAD").Trim();
        if (revision.Length != 40 || revision.Any(character => !Uri.IsHexDigit(character)))
            throw new InvalidOperationException("Benchmark revision is invalid.");
        string report = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            workItem = "M3-COVER-001",
            scenario,
            source = new { revision, dirty = Git("status", "--porcelain").Length != 0 },
            runner = new
            {
                framework = RuntimeInformation.FrameworkDescription,
                os = RuntimeInformation.OSDescription,
                processors = Environment.ProcessorCount,
                architecture = RuntimeInformation.ProcessArchitecture.ToString()
            },
            observations,
        }, JsonOptions);
        string directory = Path.Combine(root.FullName, "artifacts", "performance", "M3-COVER-001",
            DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH-mm-ss-fff'Z'", CultureInfo.InvariantCulture) + "-p" + Environment.ProcessId);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, scenario + ".json");
        await File.WriteAllTextAsync(path + ".tmp", report + Environment.NewLine, cancellationToken);
        File.Move(path + ".tmp", path);

        string Git(params string[] arguments)
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = root.FullName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using Process process = Process.Start(start) ?? throw new InvalidOperationException("Benchmark Git metadata failed.");
            string output = process.StandardOutput.ReadToEnd();
            _ = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? output : throw new InvalidOperationException("Benchmark Git metadata failed.");
        }
    }
}
