using System.Threading.RateLimiting;

namespace Legivum.Modules.Assistants.Features;

// Two limits. The first counts every request of one address before its
// credential is looked up, so guessing cannot keep the database busy; it is
// wide because a reverse proxy can put everyone behind one address. The second
// belongs to one credential and bounds what a verified assistant can ask for.
internal sealed class AssistantRateLimits : IAsyncDisposable
{
    internal const int RequestsPerAddress = 600;
    internal const int RequestsPerCredential = 120;
    internal const int ConcurrentPerCredential = 6;
    private const int QueuedPerCredential = 12;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly PartitionedRateLimiter<string> addresses =
        PartitionedRateLimiter.Create<string, string>(static address =>
            RateLimitPartition.GetFixedWindowLimiter(address, static _ => PerMinute(RequestsPerAddress)));

    private readonly PartitionedRateLimiter<Guid> credentials = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<Guid, Guid>(static credential =>
            RateLimitPartition.GetFixedWindowLimiter(credential, static _ => PerMinute(RequestsPerCredential))),
        PartitionedRateLimiter.Create<Guid, Guid>(static credential =>
            RateLimitPartition.GetConcurrencyLimiter(credential, static _ => new ConcurrencyLimiterOptions
            {
                PermitLimit = ConcurrentPerCredential,
                QueueLimit = QueuedPerCredential,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            })));

    internal RateLimitLease AcquireForAddress(string address) => addresses.AttemptAcquire(address);

    internal ValueTask<RateLimitLease> AcquireForCredentialAsync(
        Guid credentialId,
        CancellationToken cancellationToken) =>
        credentials.AcquireAsync(credentialId, cancellationToken: cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await addresses.DisposeAsync();
        await credentials.DisposeAsync();
    }

    private static FixedWindowRateLimiterOptions PerMinute(int permits) => new()
    {
        AutoReplenishment = true,
        PermitLimit = permits,
        QueueLimit = 0,
        Window = Window,
    };
}
