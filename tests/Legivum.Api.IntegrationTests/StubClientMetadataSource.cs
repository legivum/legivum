using System.Collections.Concurrent;
using System.Text;
using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;

namespace Legivum.Api.IntegrationTests;

internal sealed class StubClientMetadataSource : IClientMetadataSource
{
    private readonly ConcurrentDictionary<string, string> documents = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> fetched = new();

    internal IReadOnlyCollection<string> Fetched => fetched;

    internal void Publish(string address, string document) => documents[address] = document;

    public Task<FetchedClientMetadata?> FetchAsync(Uri address, CancellationToken cancellationToken)
    {
        fetched.Enqueue(address.AbsoluteUri);
        return Task.FromResult(documents.TryGetValue(address.AbsoluteUri, out string? document)
            ? new FetchedClientMetadata(Encoding.UTF8.GetBytes(document), MaxAge: null)
            : null);
    }
}
