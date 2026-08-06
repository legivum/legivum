using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace Legivum.Modules.IdentityAccess.Features.Authentication;

internal sealed class LoginAbuseGuard(TimeProvider timeProvider) : IDisposable
{
    private const int GlobalConcurrencyLimit = 8;
    private const int SubjectAttemptLimit = 5;
    private static readonly TimeSpan SubjectWindow = TimeSpan.FromMinutes(1);
    private readonly SemaphoreSlim _globalConcurrency = new(
        GlobalConcurrencyLimit,
        GlobalConcurrencyLimit);
    private readonly MemoryCache _subjects = new(new MemoryCacheOptions
    {
        SizeLimit = 4096,
    });
    private readonly object _subjectsLock = new();

    internal LoginAttemptLease Acquire(
        ReadOnlySpan<byte> subjectDigest,
        string clientPartition)
    {
        if (subjectDigest.Length != 32)
        {
            throw new ArgumentException("Subject digest is invalid.", nameof(subjectDigest));
        }
        if (!_globalConcurrency.Wait(0))
        {
            return LoginAttemptLease.Rejected;
        }

        bool releaseConcurrency = true;
        try
        {
            string key = CreatePartitionKey(subjectDigest, clientPartition);
            LoginWindow window;
            lock (_subjectsLock)
            {
                if (!_subjects.TryGetValue(key, out window!))
                {
                    window = new LoginWindow(timeProvider.GetUtcNow());
                    _subjects.Set(
                        key,
                        window,
                        new MemoryCacheEntryOptions
                        {
                            Size = 1,
                            SlidingExpiration = TimeSpan.FromMinutes(2),
                        });
                }
            }

            if (!window.TryAcquire(timeProvider.GetUtcNow(), SubjectWindow, SubjectAttemptLimit))
            {
                return LoginAttemptLease.Rejected;
            }

            releaseConcurrency = false;
            return new LoginAttemptLease(_globalConcurrency);
        }
        finally
        {
            if (releaseConcurrency)
            {
                _globalConcurrency.Release();
            }
        }
    }

    public void Dispose()
    {
        _subjects.Dispose();
        _globalConcurrency.Dispose();
    }

    private static string CreatePartitionKey(
        ReadOnlySpan<byte> subjectDigest,
        string clientPartition)
    {
        byte[] clientBytes = Encoding.UTF8.GetBytes(clientPartition ?? string.Empty);
        byte[] material = new byte[subjectDigest.Length + clientBytes.Length];
        subjectDigest.CopyTo(material);
        clientBytes.CopyTo(material, subjectDigest.Length);
        byte[] partitionHash = SHA256.HashData(material);
        try
        {
            return Convert.ToHexString(partitionHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
            CryptographicOperations.ZeroMemory(clientBytes);
            CryptographicOperations.ZeroMemory(partitionHash);
        }
    }

    private sealed class LoginWindow(DateTimeOffset startedAt)
    {
        private readonly object _lock = new();
        private DateTimeOffset _startedAt = startedAt;
        private int _attempts;

        internal bool TryAcquire(
            DateTimeOffset now,
            TimeSpan windowLength,
            int attemptLimit)
        {
            lock (_lock)
            {
                if (now - _startedAt >= windowLength)
                {
                    _startedAt = now;
                    _attempts = 0;
                }
                if (_attempts >= attemptLimit)
                {
                    return false;
                }

                _attempts++;
                return true;
            }
        }
    }
}

internal sealed class LoginAttemptLease : IDisposable
{
    internal static LoginAttemptLease Rejected { get; } = new(null);
    private SemaphoreSlim? _concurrency;

    internal LoginAttemptLease(SemaphoreSlim? concurrency)
    {
        _concurrency = concurrency;
    }

    internal bool IsAcquired => _concurrency is not null;

    public void Dispose()
    {
        Interlocked.Exchange(ref _concurrency, null)?.Release();
    }
}
