using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

const string WorkItemId = "M1-IA-001";
const int WarmupCount = 3;
const int MeasurementCount = 30;

DateTimeOffset startedAtUtc = DateTimeOffset.UtcNow;
string repositoryRoot = Directory.GetCurrentDirectory();
var services = new ServiceCollection();
services.AddIdentityAccessModule();
await using ServiceProvider provider = services.BuildServiceProvider();
IPasswordHasher<Account> hasher = provider.GetRequiredService<IPasswordHasher<Account>>();
LoginAbuseGuard abuseGuard = provider.GetRequiredService<LoginAbuseGuard>();
Account account = Account.CreateAdministrator("benchmark-admin", startedAtUtc);
string password = CreatePasswordCanary();
var secretCanaries = new List<string> { password };
var subjectCanaries = new List<byte[]>();

using Process process = Process.GetCurrentProcess();
long baselineObservedWorkingSetBytes = ObserveWorkingSet(process);
long peakObservedWorkingSetBytes = baselineObservedWorkingSetBytes;

for (var iteration = 0; iteration < WarmupCount; iteration++)
{
    string warmupHash = hasher.HashPassword(account, password);
    EnsureSuccessfulVerification(hasher.VerifyHashedPassword(account, warmupHash, password));
    secretCanaries.Add(warmupHash);
    peakObservedWorkingSetBytes = Math.Max(
        peakObservedWorkingSetBytes,
        ObserveWorkingSet(process));
}

var hashSamples = new List<OperationSample>(MeasurementCount);
var measuredHashes = new List<string>(MeasurementCount);
for (var iteration = 0; iteration < MeasurementCount; iteration++)
{
    long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
    long timestamp = Stopwatch.GetTimestamp();
    string hash = hasher.HashPassword(account, password);
    double elapsedMilliseconds = Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
    long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

    hashSamples.Add(new OperationSample(elapsedMilliseconds, allocatedBytes));
    measuredHashes.Add(hash);
    secretCanaries.Add(hash);
    peakObservedWorkingSetBytes = Math.Max(
        peakObservedWorkingSetBytes,
        ObserveWorkingSet(process));
}

var verifySamples = new List<OperationSample>(MeasurementCount);
for (var iteration = 0; iteration < MeasurementCount; iteration++)
{
    long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
    long timestamp = Stopwatch.GetTimestamp();
    PasswordVerificationResult result = hasher.VerifyHashedPassword(
        account,
        measuredHashes[iteration],
        password);
    double elapsedMilliseconds = Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
    long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

    EnsureSuccessfulVerification(result);
    verifySamples.Add(new OperationSample(elapsedMilliseconds, allocatedBytes));
    peakObservedWorkingSetBytes = Math.Max(
        peakObservedWorkingSetBytes,
        ObserveWorkingSet(process));
}

PasswordPolicy policy = ReadIdentityV3Policy(measuredHashes[0]);
ConcurrencyObservation concurrency = ObserveConcurrency(abuseGuard, subjectCanaries);
DateTimeOffset completedAtUtc = DateTimeOffset.UtcNow;
(string revision, bool dirty) = ReadGitState(repositoryRoot);
string runId = string.Create(
    CultureInfo.InvariantCulture,
    $"{startedAtUtc:yyyy-MM-dd'T'HH-mm-ss-fff'Z'}-p{Environment.ProcessId}");

var report = new BenchmarkReport(
    SchemaVersion: 1,
    WorkItem: WorkItemId,
    Status: "passed",
    Source: new SourceObservation(revision, dirty),
    StartedAtUtc: startedAtUtc,
    CompletedAtUtc: completedAtUtc,
    Runner: new RunnerObservation(
        RuntimeInformation.FrameworkDescription,
        GetOperatingSystemFamily(),
        RuntimeInformation.ProcessArchitecture.ToString(),
        Environment.ProcessorCount,
        GCSettings.IsServerGC,
        GCSettings.LatencyMode.ToString()),
    Protocol: new BenchmarkProtocol(
        WarmupCount,
        MeasurementCount,
        MeasurementCount,
        "nearest-rank",
        "GC.GetAllocatedBytesForCurrentThread",
        "Process.WorkingSet64 observations"),
    Policy: policy,
    Hash: Summarize(hashSamples),
    VerifySuccessful: Summarize(verifySamples),
    ProcessMemoryObserved: new ProcessMemoryObservation(
        baselineObservedWorkingSetBytes,
        peakObservedWorkingSetBytes),
    Concurrency: concurrency);

string json = JsonSerializer.Serialize(report, BenchmarkJson.Options);
EnsurePayloadContainsNoCanaries(json, secretCanaries, subjectCanaries, repositoryRoot);
string relativeArtifactPath = Path.Combine(
    "artifacts",
    "performance",
    WorkItemId,
    runId,
    "password-benchmark.json");
PublishAtomically(Path.Combine(repositoryRoot, relativeArtifactPath), json);
Console.WriteLine(relativeArtifactPath.Replace(Path.DirectorySeparatorChar, '/'));

static string CreatePasswordCanary()
{
    byte[] randomBytes = RandomNumberGenerator.GetBytes(32);
    try
    {
        return $"{Convert.ToBase64String(randomBytes)}!aA9";
    }
    finally
    {
        CryptographicOperations.ZeroMemory(randomBytes);
    }
}

static void EnsureSuccessfulVerification(PasswordVerificationResult result)
{
    if (result is PasswordVerificationResult.Failed)
    {
        throw new InvalidOperationException("Password verification failed during the benchmark.");
    }
}

static long ObserveWorkingSet(Process process)
{
    process.Refresh();
    return process.WorkingSet64;
}

static MeasurementSummary Summarize(IReadOnlyList<OperationSample> samples)
{
    double[] durations = samples.Select(sample => sample.DurationMilliseconds).ToArray();
    long[] allocations = samples.Select(sample => sample.AllocatedBytesPerThread).ToArray();
    return new MeasurementSummary(
        samples.Count,
        Percentile(durations, 0.50),
        Percentile(durations, 0.95),
        Percentile(allocations, 0.50),
        Percentile(allocations, 0.95));
}

static T Percentile<T>(IEnumerable<T> values, double percentile)
    where T : IComparable<T>
{
    T[] ordered = values.Order().ToArray();
    int nearestRankIndex = (int)Math.Ceiling(percentile * ordered.Length) - 1;
    return ordered[nearestRankIndex];
}

static PasswordPolicy ReadIdentityV3Policy(string encodedHash)
{
    byte[] decoded = Convert.FromBase64String(encodedHash);
    try
    {
        if (decoded.Length < 13 || decoded[0] != 0x01)
        {
            throw new InvalidOperationException("The configured password hasher did not emit Identity V3 format.");
        }

        uint prfMarker = BinaryPrimitives.ReadUInt32BigEndian(decoded.AsSpan(1, 4));
        uint iterations = BinaryPrimitives.ReadUInt32BigEndian(decoded.AsSpan(5, 4));
        uint saltLength = BinaryPrimitives.ReadUInt32BigEndian(decoded.AsSpan(9, 4));
        if (saltLength == 0 || saltLength > decoded.Length - 13)
        {
            throw new InvalidOperationException("The Identity V3 password hash metadata is invalid.");
        }

        return new PasswordPolicy(
            "ASP.NET Core Identity V3",
            decoded[0],
            prfMarker,
            PrfName(prfMarker),
            iterations,
            saltLength,
            decoded.Length - 13 - saltLength);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(decoded);
    }
}

static string PrfName(uint marker) => marker switch
{
    0 => "HMACSHA1",
    1 => "HMACSHA256",
    2 => "HMACSHA512",
    _ => $"unknown-{marker.ToString(CultureInfo.InvariantCulture)}",
};

static ConcurrencyObservation ObserveConcurrency(
    LoginAbuseGuard guard,
    ICollection<byte[]> subjectCanaries)
{
    var heldLeases = new List<LoginAttemptLease>(8);
    const string ClientPartition = "performance-smoke";
    var attempted = 0;
    var acquired = 0;
    var rejected = 0;
    try
    {
        for (var subject = 0; subject < 8; subject++)
        {
            byte[] digest = CreateSubjectDigest();
            subjectCanaries.Add(digest);
            attempted++;
            LoginAttemptLease lease = guard.Acquire(digest, ClientPartition);
            if (!lease.IsAcquired)
            {
                lease.Dispose();
                throw new InvalidOperationException("A lease inside the concurrency budget was rejected.");
            }
            acquired++;
            heldLeases.Add(lease);
        }

        byte[] overflowDigest = CreateSubjectDigest();
        subjectCanaries.Add(overflowDigest);
        attempted++;
        using LoginAttemptLease overflowLease = guard.Acquire(
            overflowDigest,
            ClientPartition);
        bool overflowRejectedImmediately = !overflowLease.IsAcquired;
        rejected += overflowRejectedImmediately ? 1 : 0;
        if (!overflowRejectedImmediately)
        {
            throw new InvalidOperationException("The overflow lease was not rejected.");
        }

        heldLeases[0].Dispose();
        heldLeases.RemoveAt(0);
        attempted++;
        using LoginAttemptLease postReleaseLease = guard.Acquire(
            overflowDigest,
            ClientPartition);
        bool postReleaseAcquired = postReleaseLease.IsAcquired;
        acquired += postReleaseAcquired ? 1 : 0;
        rejected += postReleaseAcquired ? 0 : 1;
        if (!postReleaseAcquired)
        {
            throw new InvalidOperationException("A lease was not acquired after releasing capacity.");
        }

        return new ConcurrencyObservation(
            attempted,
            acquired,
            rejected,
            8,
            overflowRejectedImmediately,
            postReleaseAcquired);
    }
    finally
    {
        foreach (LoginAttemptLease lease in heldLeases)
        {
            lease.Dispose();
        }
    }
}

static byte[] CreateSubjectDigest()
{
    byte[] canary = RandomNumberGenerator.GetBytes(32);
    try
    {
        return SHA256.HashData(canary);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(canary);
    }
}

static (string Revision, bool Dirty) ReadGitState(string repositoryRoot)
{
    string revision = RunGit(repositoryRoot, "rev-parse", "HEAD").Trim();
    if (revision.Length != 40 || revision.Any(character => !Uri.IsHexDigit(character)))
    {
        throw new InvalidOperationException("Git did not return a full revision.");
    }
    return (revision, RunGit(repositoryRoot, "status", "--porcelain").Length != 0);
}

static string RunGit(string repositoryRoot, params string[] arguments)
{
    var startInfo = new ProcessStartInfo("git")
    {
        WorkingDirectory = repositoryRoot,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (string argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }
    using Process process = Process.Start(startInfo)
        ?? throw new InvalidOperationException("Git could not be started.");
    string output = process.StandardOutput.ReadToEnd();
    string error = process.StandardError.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0)
    {
        throw new InvalidOperationException($"Git metadata command failed with exit code {process.ExitCode}.");
    }
    _ = error;
    return output;
}

static string GetOperatingSystemFamily()
{
    if (OperatingSystem.IsLinux())
    {
        return "Linux";
    }
    if (OperatingSystem.IsWindows())
    {
        return "Windows";
    }
    if (OperatingSystem.IsMacOS())
    {
        return "macOS";
    }
    return "Other";
}

static void EnsurePayloadContainsNoCanaries(
    string payload,
    IEnumerable<string> secretCanaries,
    IEnumerable<byte[]> subjectCanaries,
    string repositoryRoot)
{
    var forbidden = secretCanaries.Concat(subjectCanaries.SelectMany(digest => new[]
    {
        Convert.ToBase64String(digest),
        Convert.ToHexString(digest),
    })).Append(Environment.MachineName).Append(repositoryRoot);
    if (forbidden.Any(value => value.Length != 0 && payload.Contains(value, StringComparison.Ordinal)))
    {
        throw new InvalidOperationException("The benchmark payload contains forbidden runtime data.");
    }
}

static void PublishAtomically(string artifactPath, string payload)
{
    string directory = Path.GetDirectoryName(artifactPath)
        ?? throw new InvalidOperationException("The artifact directory is invalid.");
    Directory.CreateDirectory(directory);
    string temporaryPath = Path.Combine(directory, $".{Path.GetFileName(artifactPath)}.tmp");
    byte[] contents = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes($"{payload}\n");
    try
    {
        using (var stream = new FileStream(
            temporaryPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.WriteThrough))
        {
            stream.Write(contents);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporaryPath, artifactPath);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(contents);
        File.Delete(temporaryPath);
    }
}

internal sealed record OperationSample(
    double DurationMilliseconds,
    long AllocatedBytesPerThread);

internal static class BenchmarkJson
{
    internal static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };
}

internal sealed record BenchmarkReport(
    int SchemaVersion,
    string WorkItem,
    string Status,
    SourceObservation Source,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    RunnerObservation Runner,
    BenchmarkProtocol Protocol,
    PasswordPolicy Policy,
    MeasurementSummary Hash,
    MeasurementSummary VerifySuccessful,
    ProcessMemoryObservation ProcessMemoryObserved,
    ConcurrencyObservation Concurrency);

internal sealed record SourceObservation(string Revision, bool Dirty);

internal sealed record RunnerObservation(
    string Framework,
    string OperatingSystemFamily,
    string ProcessArchitecture,
    int LogicalProcessorCount,
    bool ServerGarbageCollection,
    string GarbageCollectionLatencyMode);

internal sealed record BenchmarkProtocol(
    int WarmupHashAndSuccessfulVerifyCount,
    int MeasuredHashCount,
    int MeasuredSuccessfulVerifyCount,
    string PercentileMethod,
    string ManagedAllocationMethod,
    string ProcessMemoryMethod);

internal sealed record PasswordPolicy(
    string Format,
    byte FormatMarker,
    uint PrfMarker,
    string Prf,
    uint Iterations,
    uint SaltBytes,
    long SubkeyBytes);

internal sealed record MeasurementSummary(
    int Count,
    double DurationMillisecondsP50,
    double DurationMillisecondsP95,
    long AllocatedBytesPerThreadP50,
    long AllocatedBytesPerThreadP95);

internal sealed record ProcessMemoryObservation(
    long BaselineObservedWorkingSetBytes,
    long PeakObservedWorkingSetBytes);

internal sealed record ConcurrencyObservation(
    int Attempted,
    int Acquired,
    int Rejected,
    int ConfiguredLimitObserved,
    bool OverflowRejectedImmediately,
    bool PostReleaseAcquired);
