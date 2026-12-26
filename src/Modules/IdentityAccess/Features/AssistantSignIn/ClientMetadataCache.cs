using System.Threading.RateLimiting;
using Microsoft.Extensions.Caching.Memory;

namespace Legivum.Modules.IdentityAccess.Features.AssistantSignIn;

// Keeps good documents for as long as their server allows, within bounds, and
// limits how often one account can make this server fetch something. Failures
// are never kept, so a client that repairs its document works at once.
internal sealed class ClientMetadataCache(IClientMetadataSource source) : IAsyncDisposable
{
    private const int MaximumEntries = 64;
    private const int FetchesPerAccountPerMinute = 10;
    private static readonly TimeSpan MinimumAge = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DefaultAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaximumAge = TimeSpan.FromHours(24);

    private readonly MemoryCache entries = new(new MemoryCacheOptions { SizeLimit = MaximumEntries });

    private readonly PartitionedRateLimiter<Guid> fetches =
        PartitionedRateLimiter.Create<Guid, Guid>(static accountId =>
            RateLimitPartition.GetFixedWindowLimiter(accountId, static _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = FetchesPerAccountPerMinute,
                QueueLimit = 0,
                Window = TimeSpan.FromMinutes(1),
            }));

    internal async Task<ClientMetadataResult> GetAsync(
        Guid accountId,
        string clientId,
        CancellationToken cancellationToken)
    {
        if (!ClientMetadata.TryParseAddress(clientId, out Uri address))
        {
            return ClientMetadataResult.Unusable;
        }
        if (entries.TryGetValue(address.AbsoluteUri, out ClientMetadata? known))
        {
            return new ClientMetadataResult(ClientMetadataStatus.Found, known);
        }

        using RateLimitLease lease = fetches.AttemptAcquire(accountId);
        if (!lease.IsAcquired)
        {
            return ClientMetadataResult.RateLimited;
        }

        FetchedClientMetadata? fetched = await source.FetchAsync(address, cancellationToken);
        if (fetched is null || ClientMetadata.Parse(address, fetched.Document) is not { } metadata)
        {
            return ClientMetadataResult.Unusable;
        }

        TimeSpan age = fetched.MaxAge ?? DefaultAge;
        entries.Set(address.AbsoluteUri, metadata, new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow =
                age < MinimumAge ? MinimumAge : age > MaximumAge ? MaximumAge : age,
        });
        return new ClientMetadataResult(ClientMetadataStatus.Found, metadata);
    }

    public async ValueTask DisposeAsync()
    {
        entries.Dispose();
        await fetches.DisposeAsync();
    }
}

internal enum ClientMetadataStatus
{
    Found,
    Unusable,
    RateLimited,
}

internal sealed record ClientMetadataResult(ClientMetadataStatus Status, ClientMetadata? Metadata)
{
    internal static ClientMetadataResult Unusable { get; } = new(ClientMetadataStatus.Unusable, null);

    internal static ClientMetadataResult RateLimited { get; } = new(ClientMetadataStatus.RateLimited, null);
}
