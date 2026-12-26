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

    internal ValueTask<RateLimitLease> AcquireAsync(
        string credential,
        CancellationToken cancellationToken) =>
        credentials.AcquireAsync(credential, cancellationToken: cancellationToken);

    public ValueTask DisposeAsync() => credentials.DisposeAsync();

    private static FixedWindowRateLimiterOptions PerMinute(int permits) => new()
    {
        AutoReplenishment = true,
        PermitLimit = permits,
        QueueLimit = 0,
        Window = Window,
    };
}
