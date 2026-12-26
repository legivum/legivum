using System.Threading.RateLimiting;

namespace Legivum.Modules.Assistants.Features;

// Bounds what one credential can ask for, before it is looked up. There is no
// limit by address: behind a tunnel or a reverse proxy everyone shares one, and
// a stranger could then use up the room of every real assistant. Strangers have
// no credential this server recognises, and are refused without a lookup.
internal sealed class AssistantRateLimits : IAsyncDisposable
{
    internal const int RequestsPerCredential = 120;
    internal const int ConcurrentPerCredential = 6;
    private const int QueuedPerCredential = 12;

    // Enough to put a list in order in one conversation, far too little to
    // rework it without anyone noticing.
    internal const int ChangesPerMinute = 20;
    internal const int ChangesPerDay = 100;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly PartitionedRateLimiter<string> credentials = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<string, string>(static credential =>
            RateLimitPartition.GetFixedWindowLimiter(credential, static _ => PerMinute(RequestsPerCredential))),
        PartitionedRateLimiter.Create<string, string>(static credential =>
            RateLimitPartition.GetConcurrencyLimiter(credential, static _ => new ConcurrencyLimiterOptions
            {
                PermitLimit = ConcurrentPerCredential,
                QueueLimit = QueuedPerCredential,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            })));

    private readonly PartitionedRateLimiter<Guid> changes = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<Guid, Guid>(static credential =>
            RateLimitPartition.GetFixedWindowLimiter(credential, static _ => PerMinute(ChangesPerMinute))),
        PartitionedRateLimiter.Create<Guid, Guid>(static credential =>
            RateLimitPartition.GetSlidingWindowLimiter(credential, static _ => new SlidingWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = ChangesPerDay,
                QueueLimit = 0,
                SegmentsPerWindow = 24,
                Window = TimeSpan.FromDays(1),
            })));

    // Counts one attempt to change something, whether or not it succeeds.
    internal bool MayChange(Guid credentialId)
    {
        using RateLimitLease lease = changes.AttemptAcquire(credentialId);
        return lease.IsAcquired;
    }

    internal ValueTask<RateLimitLease> AcquireAsync(
        string credential,
        CancellationToken cancellationToken) =>
        credentials.AcquireAsync(credential, cancellationToken: cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await credentials.DisposeAsync();
        await changes.DisposeAsync();
    }

    private static FixedWindowRateLimiterOptions PerMinute(int permits) => new()
    {
        AutoReplenishment = true,
        PermitLimit = permits,
        QueueLimit = 0,
        Window = Window,
    };
}
