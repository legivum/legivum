using System.Security.Cryptography;
using System.Text;

namespace Legivum.Modules.Libraries.Features.Invitations;

internal sealed class InvitationAcceptanceAbuseGuard(TimeProvider timeProvider) : IDisposable
{
    private const int PartitionLimit = 12;
    private const int MaximumPartitions = 4_096;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly Lock _sync = new();
    private readonly Dictionary<string, WindowCounter> _partitions = [];
    private readonly SemaphoreSlim _concurrency = new(initialCount: 8, maxCount: 8);

    internal InvitationAbuseLease TryAcquire(string clientPartition, string? credential)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        string clientKey = "client:" + Fingerprint(clientPartition);
        byte[] subjectDigest = Digest(credential ?? string.Empty);
        string credentialKey = "credential:" + Convert.ToHexString(subjectDigest);
        lock (_sync)
        {
            Prune(now);
            if (IsLimited(clientKey, now) || IsLimited(credentialKey, now) ||
                !_concurrency.Wait(0))
            {
                return InvitationAbuseLease.Rejected(Window, subjectDigest);
            }

            Increment(clientKey, now);
            Increment(credentialKey, now);
        }

        CryptographicOperations.ZeroMemory(subjectDigest);
        return InvitationAbuseLease.Acquired(_concurrency);
    }

    private bool IsLimited(string key, DateTimeOffset now) =>
        _partitions.TryGetValue(key, out WindowCounter? counter) &&
        now - counter.StartedAt < Window &&
        counter.Count >= PartitionLimit;

    private void Increment(string key, DateTimeOffset now)
    {
        if (!_partitions.TryGetValue(key, out WindowCounter? counter) ||
            now - counter.StartedAt >= Window)
        {
            _partitions[key] = new WindowCounter(now, 1);
            return;
        }
        counter.Count++;
    }

    private void Prune(DateTimeOffset now)
    {
        if (_partitions.Count < MaximumPartitions)
        {
            return;
        }
        foreach (string key in _partitions
            .Where(pair => now - pair.Value.StartedAt >= Window)
            .Select(pair => pair.Key)
            .ToArray())
        {
            _partitions.Remove(key);
        }
        if (_partitions.Count >= MaximumPartitions)
        {
            foreach (string key in _partitions
                .OrderBy(pair => pair.Value.StartedAt)
                .Take(_partitions.Count - MaximumPartitions + 2)
                .Select(pair => pair.Key)
                .ToArray())
            {
                _partitions.Remove(key);
            }
        }
    }

    private static string Fingerprint(string value)
    {
        byte[] digest = Digest(value);
        try
        {
            return Convert.ToHexString(digest);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(digest);
        }
    }

    private static byte[] Digest(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        try
        {
            return SHA256.HashData(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public void Dispose() => _concurrency.Dispose();

    private sealed record WindowCounter(DateTimeOffset StartedAt, int InitialCount)
    {
        internal int Count { get; set; } = InitialCount;
    }
}

internal sealed class InvitationAbuseLease : IDisposable
{
    private SemaphoreSlim? _semaphore;
    private readonly byte[] _subjectDigest;

    private InvitationAbuseLease(
        bool isAcquired,
        TimeSpan retryAfter,
        SemaphoreSlim? semaphore,
        byte[] subjectDigest)
    {
        IsAcquired = isAcquired;
        RetryAfter = retryAfter;
        _semaphore = semaphore;
        _subjectDigest = subjectDigest;
    }

    internal bool IsAcquired { get; }
    internal TimeSpan RetryAfter { get; }
    internal ReadOnlyMemory<byte> SubjectDigest => _subjectDigest;

    internal static InvitationAbuseLease Acquired(SemaphoreSlim semaphore) =>
        new(true, TimeSpan.Zero, semaphore, []);

    internal static InvitationAbuseLease Rejected(
        TimeSpan retryAfter,
        byte[] subjectDigest) =>
        new(false, retryAfter, null, subjectDigest);

    public void Dispose()
    {
        Interlocked.Exchange(ref _semaphore, null)?.Release();
        CryptographicOperations.ZeroMemory(_subjectDigest);
    }
}
