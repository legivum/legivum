using System.Diagnostics;
using Legivum.Modules.Media.Features.Covers;

namespace Legivum.Media.PerformanceTests;

internal static class DecoderWorker
{
    internal static async Task<DecodeObservation> MeasureAsync(string path, bool accepted)
    {
        // A small warmup initializes native libraries/JIT before the baseline.
        // Large fixture generation happens in the parent, never in this process.
        byte[] warmup = CoverFixtures.SmallPng();
        _ = CoverImageProcessor.Encode(warmup, CancellationToken.None)
            ?? throw new InvalidOperationException("Decoder warmup failed.");
        using Process process = Process.GetCurrentProcess();
        process.Refresh();
        long baseline = process.WorkingSet64;
        var durations = new List<double>();
        var outputs = new List<int>();
        int inputBytes = 0;
        using var processor = new CoverImageProcessor();
        for (int round = 0; round < 3; round++)
        {
            // Match two separately buffered HTTP bodies, rather than sharing
            // one array and underreporting memory for two upload slots.
            byte[] first = await File.ReadAllBytesAsync(path);
            byte[] second = await File.ReadAllBytesAsync(path);
            inputBytes = first.Length;
            using var start = new Barrier(2);
            Task<(double Duration, int Bytes)>[] tasks = [Run(first), Run(second)];
            foreach ((double duration, int bytes) in await Task.WhenAll(tasks))
            {
                durations.Add(duration);
                outputs.Add(bytes);
            }

            Task<(double, int)> Run(byte[] input) => Task.Factory.StartNew(() =>
            {
                using IDisposable lease = processor.TryAcquire()
                    ?? throw new InvalidOperationException("The two decoder slots were unavailable.");
                if (!start.SignalAndWait(TimeSpan.FromSeconds(10)))
                    throw new InvalidOperationException("Parallel decoder start timed out.");
                long timestamp = Stopwatch.GetTimestamp();
                EncodedCover? result = CoverImageProcessor.Encode(input, CancellationToken.None);
                double duration = Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
                if ((result is not null) != accepted || result is { Width: > 1600 } or { Height: > 1600 } ||
                    result?.Bytes.Length > CoverImageProcessor.MaximumOutputBytes)
                    throw new InvalidOperationException("The decoder violated its fixture contract.");
                return (duration, result?.Bytes.Length ?? 0);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        process.Refresh();
        double[] ordered = durations.Order().ToArray();
        return new DecodeObservation(inputBytes, accepted, ordered.Length, ordered[2], ordered[5],
            ordered[^1], outputs.Max(), baseline, process.PeakWorkingSet64,
            Math.Max(0, process.PeakWorkingSet64 - baseline));
    }
}

internal sealed record DecodeObservation(int InputBytes, bool Accepted, int Samples,
    double DurationMillisecondsP50, double DurationMillisecondsP95, double MaximumDurationMilliseconds,
    int MaximumOutputBytes, long BaselineWorkingSetBytes, long PeakWorkingSetBytes, long IncrementalPeakBytes);
