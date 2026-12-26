using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// OpenIddict revokes the stored token family when a redeemed refresh token is
// presented again. Legivum also keeps a device-session projection that every
// bearer request checks, so the same compromise signal must close that record
// and create the corresponding security audit event.
internal sealed class RevokeReplayedRefreshTokenSessionHandler(
    NativeGrantSessionStore sessions,
    AssistantConnectionService connections,
    IOpenIddictTokenManager tokenManager)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateTokenContext>
{
    internal static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor
            .CreateBuilder<OpenIddictServerEvents.ValidateTokenContext>()
            .UseScopedHandler<RevokeReplayedRefreshTokenSessionHandler>()
            // Run after the token principal and entry metadata are restored,
            // immediately before OpenIddict rejects a redeemed token and
            // revokes its stored family.
            .SetOrder(
                OpenIddictServerHandlers.Protection.ValidateTokenEntry.Descriptor.Order - 500)
            .Build();

    public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateTokenContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.EndpointType is not OpenIddictServerEndpointType.Token ||
            context.Request is not { } request ||
            !request.IsRefreshTokenGrantType() ||
            context.Principal is not { } principal ||
            !principal.HasTokenType(OpenIddictConstants.TokenTypeIdentifiers.RefreshToken) ||
            string.IsNullOrEmpty(context.TokenId))
        {
            return;
        }

        object? token = await tokenManager.FindByIdAsync(
            context.TokenId,
            context.CancellationToken);
        if (token is null || !await tokenManager.HasStatusAsync(
            token,
            OpenIddictConstants.Statuses.Redeemed,
            context.CancellationToken))
        {
            return;
        }

        if (AssistantConnectionService.ReadConnectionId(principal) is { } connectionId)
        {
            await connections.EndAsync(
                connectionId,
                "RefreshTokenReuseDetected",
                context.CancellationToken);
        }
        else if (NativeAuthorizationService.ReadSessionId(principal) is { } sessionId)
        {
            await sessions.RevokeAsync(
                sessionId,
                "RefreshTokenReuseDetected",
                context.CancellationToken);
        }
    }
}
