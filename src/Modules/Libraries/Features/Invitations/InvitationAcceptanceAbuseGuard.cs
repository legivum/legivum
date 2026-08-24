using System.Security.Cryptography;
using System.Text;

namespace Legivum.Modules.Libraries.Features.Invitations;

internal sealed class InvitationAcceptanceAbuseGuard(TimeProvider timeProvider) : IDisposable
{
    private const int PartitionLimit = 12;
    private const int MaximumPartitions = 4_096;
    private const int AuditLimit = 32;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly Lock _sync = new();
    private readonly Dictionary<string, WindowCounter> _partitions = [];
    private readonly SemaphoreSlim _concurrency = new(initialCount: 8, maxCount: 8);
    private readonly SemaphoreSlim _auditConcurrency = new(initialCount: 2, maxCount: 2);
    private readonly HashSet<string> _auditedSubjects = [];
    private DateTimeOffset _auditWindowStarted;
    private int _auditCount;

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
                SemaphoreSlim? auditSemaphore = TryReserveAudit(credentialKey, now)
                    ? _auditConcurrency
                    : null;
                return InvitationAbuseLease.Rejected(
                    Window,
                    subjectDigest,
                    auditSemaphore);
            }

            Increment(clientKey, now);
            Increment(credentialKey, now);
        }

        CryptographicOperations.ZeroMemory(subjectDigest);
        return InvitationAbuseLease.Acquired(_concurrency);
    }

    internal InvitationAuditLease TryAcquireAudit(string eventPartition)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        string key = "audit:" + Fingerprint(eventPartition);
        lock (_sync)
        {
            return TryReserveAudit(key, now)
                ? InvitationAuditLease.Acquired(_auditConcurrency)
                : InvitationAuditLease.Rejected;
        }
    }

    private bool TryReserveAudit(string subjectKey, DateTimeOffset now)
    {
        if (_auditWindowStarted == default || now - _auditWindowStarted >= Window)
        {
            _auditWindowStarted = now;
            _auditCount = 0;
            _auditedSubjects.Clear();
        }
        if (_auditCount >= AuditLimit || !_auditedSubjects.Add(subjectKey))
        {
            return false;
        }
        if (!_auditConcurrency.Wait(0))
        {
            _auditedSubjects.Remove(subjectKey);
            return false;
        }

        _auditCount++;
        return true;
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

    public void Dispose()
    {
        _concurrency.Dispose();
        _auditConcurrency.Dispose();
    }

    private sealed record WindowCounter(DateTimeOffset StartedAt, int InitialCount)
    {
        internal int Count { get; set; } = InitialCount;
    }
}

internal sealed class InvitationAbuseLease : IDisposable
{
    private SemaphoreSlim? _requestSemaphore;
    private SemaphoreSlim? _auditSemaphore;
    private readonly byte[] _subjectDigest;

    private InvitationAbuseLease(
        bool isAcquired,
        TimeSpan retryAfter,
        SemaphoreSlim? requestSemaphore,
        SemaphoreSlim? auditSemaphore,
        byte[] subjectDigest)
    {
        IsAcquired = isAcquired;
        RetryAfter = retryAfter;
        _requestSemaphore = requestSemaphore;
        _auditSemaphore = auditSemaphore;
        _subjectDigest = subjectDigest;
    }

    internal bool IsAcquired { get; }
    internal TimeSpan RetryAfter { get; }
    internal ReadOnlyMemory<byte> SubjectDigest => _subjectDigest;
    internal bool ShouldAuditRejection => _auditSemaphore is not null;

    internal static InvitationAbuseLease Acquired(SemaphoreSlim semaphore) =>
        new(true, TimeSpan.Zero, semaphore, null, []);

    internal static InvitationAbuseLease Rejected(
        TimeSpan retryAfter,
        byte[] subjectDigest,
        SemaphoreSlim? auditSemaphore) =>
        new(false, retryAfter, null, auditSemaphore, subjectDigest);

    public void Dispose()
    {
        Interlocked.Exchange(ref _requestSemaphore, null)?.Release();
        Interlocked.Exchange(ref _auditSemaphore, null)?.Release();
        CryptographicOperations.ZeroMemory(_subjectDigest);
    }
}

internal sealed class InvitationAuditLease : IDisposable
{
    private SemaphoreSlim? _semaphore;

    private InvitationAuditLease(SemaphoreSlim? semaphore) => _semaphore = semaphore;

    internal bool IsAcquired => _semaphore is not null;
    internal static InvitationAuditLease Acquired(SemaphoreSlim semaphore) => new(semaphore);
    internal static InvitationAuditLease Rejected { get; } = new(null);

    public void Dispose() => Interlocked.Exchange(ref _semaphore, null)?.Release();
}
