using OpenIddict.Server;

namespace Legivum.Modules.IdentityAccess.Features.AssistantSignIn;

// RFC 9207: every answer to an assistant names this server, exactly as its
// metadata does, so a client that talks to several servers can tell them apart.
// OpenIddict would derive the name from the request's host and add a slash.
internal sealed class AttachAssistantIssuerHandler(AssistantSignInPolicy policy)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyAuthorizationResponseContext>
{
    internal static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor
            .CreateBuilder<OpenIddictServerEvents.ApplyAuthorizationResponseContext>()
            .UseSingletonHandler<AttachAssistantIssuerHandler>()
            .SetOrder(OpenIddictServerHandlers.Authentication.AttachIssuer.Descriptor.Order - 500)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ApplyAuthorizationResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!string.IsNullOrEmpty(context.RedirectUri) &&
            AssistantSignInPolicy.IsAssistantClient(context.Request?.ClientId))
        {
            context.Response.Iss = policy.Issuer;
        }
        return ValueTask.CompletedTask;
    }
}
