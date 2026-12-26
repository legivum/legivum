using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using OpenIddict.Server;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// Remembers for a minute which codes this server just handed out. A code is a
// random reference, so nothing in it tells a real one from an invented one. The
// memory decides about the rate limit only: a code it does not know, for example
// after a restart, is exchanged all the same, under the shared limit.
internal sealed class IssuedAuthorizationCodes : IDisposable
{
    private const int MaximumRemembered = 1_024;

    private readonly MemoryCache codes = new(new MemoryCacheOptions { SizeLimit = MaximumRemembered });

    internal void Remember(string code) =>
        codes.Set(Key(code), true, new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = NativeClientRegistry.AuthorizationCodeLifetime,
        });

    internal bool Knows(string code) => codes.TryGetValue(Key(code), out _);

    public void Dispose() => codes.Dispose();

    private static string Key(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
}

internal sealed class RememberIssuedCodeHandler(IssuedAuthorizationCodes codes)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyAuthorizationResponseContext>
{
    internal static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor
            .CreateBuilder<OpenIddictServerEvents.ApplyAuthorizationResponseContext>()
            .UseSingletonHandler<RememberIssuedCodeHandler>()
            .SetOrder(OpenIddictServerHandlers.Authentication.AttachIssuer.Descriptor.Order - 400)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ApplyAuthorizationResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Response.Code is { Length: > 0 } code)
        {
            codes.Remember(code);
        }
        return ValueTask.CompletedTask;
    }
}
