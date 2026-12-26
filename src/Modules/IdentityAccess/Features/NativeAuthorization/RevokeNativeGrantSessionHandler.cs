using System.Security.Claims;
using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using OpenIddict.Server;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// RFC 7009 revocation removes the presented token from OpenIddict's store, but
// an access token already issued under the same grant would stay usable until
// it expired. Logout hygiene requires the device to lose access immediately, so
// this narrow handler also ends the Legivum device session, which every bearer
// request re-checks. It adds one behaviour to the framework's revocation flow;
// it does not reimplement any part of the protocol.
internal sealed class RevokeNativeGrantSessionHandler(
    NativeGrantSessionStore sessions,
    AssistantConnectionService connections)
    : IOpenIddictServerHandler<OpenIddictServerEvents.HandleRevocationRequestContext>
{
    internal static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor
            .CreateBuilder<OpenIddictServerEvents.HandleRevocationRequestContext>()
            .UseScopedHandler<RevokeNativeGrantSessionHandler>()
            .SetOrder(int.MaxValue - 100_000)
            .Build();

    public async ValueTask HandleAsync(
        OpenIddictServerEvents.HandleRevocationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // An unknown or already-revoked token still answers 200 per RFC 7009,
        // so there is simply no session to end in that case.
        if (context.GenericTokenPrincipal is not ClaimsPrincipal principal)
        {
            return;
        }
        if (AssistantConnectionService.ReadConnectionId(principal) is { } connectionId)
        {
            await connections.EndAsync(connectionId, "ClientRequested", context.CancellationToken);
            return;
        }
        if (NativeAuthorizationService.ReadSessionId(principal) is not { } sessionId)
        {
            return;
        }

        await sessions.RevokeAsync(sessionId, "ClientRequested", context.CancellationToken);
    }
}
