namespace Legivum.Modules.Intake.Infrastructure;

internal sealed class OpenLibraryRequestGate : MetadataSourceRequestGate
{
    internal static OpenLibraryRequestGate OneRequestPerSecond() =>
        new(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(15),
            maximumConcurrentLookups: 4);

    internal static OpenLibraryRequestGate UnthrottledForTests() =>
        ForTests(
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(250),
            maximumConcurrentLookups: 16);

    internal static OpenLibraryRequestGate ForTests(
        TimeSpan minimumInterval,
        TimeSpan totalLookupTimeout,
        int maximumConcurrentLookups) =>
        new(minimumInterval, totalLookupTimeout, maximumConcurrentLookups);

    private OpenLibraryRequestGate(
        TimeSpan minimumInterval,
        TimeSpan totalLookupTimeout,
        int maximumConcurrentLookups)
        : base(minimumInterval, totalLookupTimeout, maximumConcurrentLookups)
    {
    }
}

internal abstract class MetadataSourceRequestGate : IDisposable
{
    private readonly SemaphoreSlim admission;
    private readonly SemaphoreSlim scheduleMutex = new(1, 1);
    private readonly TimeSpan minimumInterval;
    private DateTimeOffset nextRequestAt = DateTimeOffset.MinValue;

    protected MetadataSourceRequestGate(
        TimeSpan minimumInterval,
        TimeSpan totalLookupTimeout,
        int maximumConcurrentLookups)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(totalLookupTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumConcurrentLookups, 1);
        this.minimumInterval = minimumInterval;
        TotalLookupTimeout = totalLookupTimeout;
        admission = new SemaphoreSlim(maximumConcurrentLookups, maximumConcurrentLookups);
    }

    internal TimeSpan TotalLookupTimeout { get; }

    internal async ValueTask<RequestLease?> TryAcquireAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!admission.Wait(0, cancellationToken))
        {
            return null;
        }

        bool leaseCreated = false;
        try
        {
            await scheduleMutex.WaitAsync(cancellationToken);
            try
            {
                DateTimeOffset now = DateTimeOffset.UtcNow;
                TimeSpan delay = nextRequestAt - now;
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, cancellationToken);
                    now = DateTimeOffset.UtcNow;
                }
                nextRequestAt = now + minimumInterval;
            }
            finally
            {
                scheduleMutex.Release();
            }

            var lease = new RequestLease(this);
            leaseCreated = true;
            return lease;
        }
        finally
        {
            if (!leaseCreated)
            {
                admission.Release();
            }
        }
    }

    private void Release() => admission.Release();

    public void Dispose()
    {
        admission.Dispose();
        scheduleMutex.Dispose();
    }

    internal sealed class RequestLease(MetadataSourceRequestGate owner) : IDisposable
    {
        private MetadataSourceRequestGate? owner = owner;

        public void Dispose() => Interlocked.Exchange(ref owner, null)?.Release();
    }
}

internal sealed class KygmCatalogRequestGate : MetadataSourceRequestGate
{
    private KygmCatalogRequestGate(
        TimeSpan minimumInterval,
        TimeSpan totalLookupTimeout,
        int maximumConcurrentLookups)
        : base(minimumInterval, totalLookupTimeout, maximumConcurrentLookups)
    {
    }

    internal static KygmCatalogRequestGate OneRequestPerSecond() =>
        new(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(15),
            maximumConcurrentLookups: 4);

    internal static KygmCatalogRequestGate UnthrottledForTests() =>
        new(TimeSpan.Zero, TimeSpan.FromMilliseconds(250), maximumConcurrentLookups: 16);
}

internal sealed class GoogleBooksGdataRequestGate : MetadataSourceRequestGate
{
    private GoogleBooksGdataRequestGate(
        TimeSpan minimumInterval,
        TimeSpan totalLookupTimeout,
        int maximumConcurrentLookups)
        : base(minimumInterval, totalLookupTimeout, maximumConcurrentLookups)
    {
    }

    internal static GoogleBooksGdataRequestGate OneRequestPerSecond() =>
        new(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(15),
            maximumConcurrentLookups: 4);

    internal static GoogleBooksGdataRequestGate UnthrottledForTests() =>
        new(TimeSpan.Zero, TimeSpan.FromMilliseconds(250), maximumConcurrentLookups: 16);
}

internal sealed class TurkishUnionCatalogRequestGate : MetadataSourceRequestGate
{
    private TurkishUnionCatalogRequestGate(
        TimeSpan minimumInterval,
        TimeSpan totalLookupTimeout,
        int maximumConcurrentLookups)
        : base(minimumInterval, totalLookupTimeout, maximumConcurrentLookups)
    {
    }

    // A record whose details fail takes six seconds before it can be listed.
    internal static TurkishUnionCatalogRequestGate OneRequestPerSecond() =>
        new(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(10),
            maximumConcurrentLookups: 2);

    internal static TurkishUnionCatalogRequestGate UnthrottledForTests() =>
        new(TimeSpan.Zero, TimeSpan.FromSeconds(2), maximumConcurrentLookups: 16);
}

internal sealed class LibraryCatalogRequestGate : MetadataSourceRequestGate
{
    private LibraryCatalogRequestGate(
        TimeSpan minimumInterval,
        TimeSpan totalLookupTimeout,
        int maximumConcurrentLookups)
        : base(minimumInterval, totalLookupTimeout, maximumConcurrentLookups)
    {
    }

    internal static LibraryCatalogRequestGate OneRequestPerSecond() =>
        new(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(5),
            maximumConcurrentLookups: 4);

    internal static LibraryCatalogRequestGate UnthrottledForTests() =>
        new(TimeSpan.Zero, TimeSpan.FromSeconds(2), maximumConcurrentLookups: 16);
}
