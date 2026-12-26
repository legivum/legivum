using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Microsoft.AspNetCore.Http;

namespace Legivum.Modules.IdentityAccess.Endpoints;

// Runs before OpenIddict looks at an authorization request of an assistant,
// because OpenIddict can only judge a client it knows. Nothing is fetched or
// stored for a visitor who is not signed in.
internal sealed class AssistantClientMiddleware(RequestDelegate next)
{
    internal const string ConsentPath = "/assistants/connect";

    public async Task InvokeAsync(
        HttpContext context,
        AssistantSignInPolicy policy,
        SessionService sessions,
        ClientMetadataCache clients,
        AssistantClientRegistrar registrar)
    {
        string? clientId = context.Request.Query["client_id"];
        if (!HttpMethods.IsGet(context.Request.Method) ||
            context.Request.Query["client_id"].Count != 1 ||
            !AssistantSignInPolicy.IsAssistantClient(clientId))
        {
            await next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        if (!policy.IsEnabled)
        {
            context.Response.Redirect($"{ConsentPath}?problem=https");
            return;
        }

        context.Request.Cookies.TryGetValue(IdentityAccessDefaults.SessionCookieName, out string? token);
        AuthenticatedSession? session = await sessions.AuthenticateAsync(
            token,
            touch: true,
            context.RequestAborted);
        if (session is null)
        {
            context.Response.Redirect(
                NativeAuthorizationEndpointRouteBuilderExtensions.SignInRedirect(context));
            return;
        }

        ClientMetadataResult result = await clients.GetAsync(
            session.AccountId,
            clientId!,
            context.RequestAborted);
        if (result.Metadata is null)
        {
            context.Response.Redirect(result.Status == ClientMetadataStatus.RateLimited
                ? $"{ConsentPath}?problem=busy"
                : $"{ConsentPath}?problem=client");
            return;
        }

        await registrar.EnsureAsync(result.Metadata, context.RequestAborted);
        await next(context);
    }
}
