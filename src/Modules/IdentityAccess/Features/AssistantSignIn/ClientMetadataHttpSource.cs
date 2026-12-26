using System.Net;
using System.Net.Sockets;

namespace Legivum.Modules.IdentityAccess.Features.AssistantSignIn;

internal interface IClientMetadataSource
{
    // Null when the document could not be read safely, whatever the reason.
    Task<FetchedClientMetadata?> FetchAsync(Uri address, CancellationToken cancellationToken);
}

internal sealed record FetchedClientMetadata(byte[] Document, TimeSpan? MaxAge);

// Reads a document from an address that the caller of the sign-in page chose.
// The name is resolved once, every answer must be public, and the connection
// goes to exactly the address that was checked, so a second DNS answer cannot
// swap in a private one. There is no redirect, no proxy, no cookie and no
// credential, and time and size are bounded.
internal sealed class ClientMetadataHttpSource : IClientMetadataSource, IDisposable
{
    internal const int MaximumDocumentBytes = 8 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly HttpClient client;

    public ClientMetadataHttpSource()
        : this(CreateHandler(static (host, cancellationToken) =>
            Dns.GetHostAddressesAsync(host, cancellationToken)))
    {
    }

    internal ClientMetadataHttpSource(HttpMessageHandler handler)
    {
        client = new HttpClient(handler)
        {
            Timeout = Timeout,
            DefaultRequestVersion = HttpVersion.Version11,
        };
    }

    internal static SocketsHttpHandler CreateHandler(
        Func<string, CancellationToken, Task<IPAddress[]>> resolve) => new()
        {
            ActivityHeadersPropagator = null,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectCallback = (context, cancellationToken) =>
                ConnectAsync(context, resolve, cancellationToken),
            ConnectTimeout = Timeout,
            MaxResponseHeadersLength = 16,
            // Every fetch resolves and checks the address again.
            PooledConnectionLifetime = TimeSpan.Zero,
            UseCookies = false,
            UseProxy = false,
        };

    public async Task<FetchedClientMetadata?> FetchAsync(Uri address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // Covers the body too; the client's own timeout ends with the headers.
        bounded.CancelAfter(Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.UserAgent.ParseAdd("Legivum");
            using HttpResponseMessage response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                bounded.Token);
            if (response.StatusCode != HttpStatusCode.OK ||
                !IsJson(response.Content.Headers.ContentType?.MediaType) ||
                response.Content.Headers.ContentLength > MaximumDocumentBytes)
            {
                return null;
            }

            await using Stream body = await response.Content.ReadAsStreamAsync(bounded.Token);
            var buffer = new byte[MaximumDocumentBytes + 1];
            int length = await body.ReadAtLeastAsync(
                buffer,
                buffer.Length,
                throwOnEndOfStream: false,
                bounded.Token);
            return length > MaximumDocumentBytes
                ? null
                : new FetchedClientMetadata(
                    buffer[..length],
                    response.Headers.CacheControl is { NoStore: false, NoCache: false } cache
                        ? cache.MaxAge
                        : TimeSpan.Zero);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or SocketException ||
            (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    public void Dispose() => client.Dispose();

    private static async ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext context,
        Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        CancellationToken cancellationToken)
    {
        IPAddress[] addresses = await resolve(context.DnsEndPoint.Host, cancellationToken);
        if (addresses.Length == 0 || !addresses.All(PublicAddressPolicy.IsPublic))
        {
            throw new HttpRequestException("The client metadata address is not public.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsJson(string? mediaType) =>
        mediaType is not null &&
        (mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) ||
         (mediaType.StartsWith("application/", StringComparison.OrdinalIgnoreCase) &&
          mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase)));
}
