using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Legivum.Media.PerformanceTests;
using Legivum.Modules.Media.Features.Covers;

var jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
if (args is ["--worker", string fixture, string workerAccepted])
{
    DecodeObservation observation = await DecoderWorker.MeasureAsync(fixture, bool.Parse(workerAccepted));
    Console.WriteLine(JsonSerializer.Serialize(observation, jsonOptions));
    return;
}
if (args.Length != 0) throw new ArgumentException("Unknown benchmark arguments.");

const long MemoryBudgetBytes = 256 * 1024 * 1024;
const double DurationBudgetMilliseconds = 5000;
DateTimeOffset started = DateTimeOffset.UtcNow;
string scratch = Path.Combine(Path.GetTempPath(), "legivum-cover-benchmark-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
var observations = new Dictionary<string, DecodeObservation>(StringComparer.Ordinal);
try
{
    foreach ((string name, byte[] bytes, bool accepted) in CoverFixtures.Create())
    {
        if (bytes.Length > CoverImageProcessor.MaximumInputBytes)
            throw new InvalidOperationException("Benchmark fixture exceeds the upload input limit.");
        string path = Path.Combine(scratch, name);
        await File.WriteAllBytesAsync(path, bytes);
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        foreach (string argument in new[] { "--worker", path, accepted.ToString(CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(argument);
        using Process worker = Process.Start(start) ?? throw new InvalidOperationException("Decoder worker could not start.");
        Task<string> output = worker.StandardOutput.ReadToEndAsync();
        Task<string> error = worker.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await worker.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            worker.Kill(entireProcessTree: true);
            await worker.WaitForExitAsync(CancellationToken.None);
            throw new InvalidOperationException("Decoder benchmark exceeded its process deadline.");
        }
        _ = await error;
        if (worker.ExitCode != 0) throw new InvalidOperationException("Decoder benchmark worker failed.");
        observations.Add(name, JsonSerializer.Deserialize<DecodeObservation>(await output, jsonOptions)
            ?? throw new InvalidOperationException("Decoder worker returned an invalid observation."));
    }
}
finally { Directory.Delete(scratch, recursive: true); }

bool passed = observations.Values.All(item => item.IncrementalPeakBytes <= MemoryBudgetBytes &&
    item.MaximumDurationMilliseconds <= DurationBudgetMilliseconds);
string revision = Git("rev-parse", "HEAD").Trim();
bool dirty = Git("status", "--porcelain").Length != 0;
if (revision.Length != 40 || revision.Any(character => !Uri.IsHexDigit(character)))
    throw new InvalidOperationException("Benchmark source revision is invalid.");
string report = JsonSerializer.Serialize(new
{
    schemaVersion = 1,
    workItem = "M3-COVER-001",
    status = passed ? "passed" : "failed",
    source = new { revision, dirty },
    startedAtUtc = started,
    completedAtUtc = DateTimeOffset.UtcNow,
    runner = new
    {
        framework = RuntimeInformation.FrameworkDescription,
        os = RuntimeInformation.OSDescription,
        architecture = RuntimeInformation.ProcessArchitecture.ToString(),
        processors = Environment.ProcessorCount,
        cpu = ReadCpu(),
        totalMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
        fixtureFilesystem = new DriveInfo(Path.GetPathRoot(Path.GetTempPath())!).DriveFormat
    },
    protocol = new
    {
        parallelDecoders = 2,
        rounds = 3,
        percentile = "nearest-rank",
        memory = "fresh worker per fixture; small warmup; Process.PeakWorkingSet64 minus pre-input WorkingSet64",
        generatedFixturesOutsideMeasuredProcess = true,
        memoryBudgetBytes = MemoryBudgetBytes,
        durationBudgetMilliseconds = DurationBudgetMilliseconds
    },
    observations,
}, jsonOptions);
string directory = Path.Combine("artifacts", "performance", "M3-COVER-001",
    started.ToString("yyyy-MM-dd'T'HH-mm-ss-fff'Z'", CultureInfo.InvariantCulture) + "-p" + Environment.ProcessId);
Directory.CreateDirectory(directory);
string artifact = Path.Combine(directory, "decoder-benchmark.json");
await File.WriteAllTextAsync(artifact + ".tmp", report + Environment.NewLine);
File.Move(artifact + ".tmp", artifact);
Console.WriteLine(artifact.Replace(Path.DirectorySeparatorChar, '/'));
if (!passed) throw new InvalidOperationException("The cover decoder exceeded its resource budget; inspect the benchmark artifact.");

static string Git(params string[] arguments)
{
    var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    foreach (string argument in arguments) start.ArgumentList.Add(argument);
    using Process process = Process.Start(start) ?? throw new InvalidOperationException("Git metadata could not be read.");
    string output = process.StandardOutput.ReadToEnd();
    _ = process.StandardError.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? output : throw new InvalidOperationException("Git metadata could not be read.");
}

static string ReadCpu() => OperatingSystem.IsLinux()
    ? File.ReadLines("/proc/cpuinfo").FirstOrDefault(line => line.StartsWith("model name", StringComparison.Ordinal))?.Split(':', 2)[1].Trim() ?? "unavailable"
    : "unavailable";
