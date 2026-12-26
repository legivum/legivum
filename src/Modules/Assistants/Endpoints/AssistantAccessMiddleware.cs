using System.Threading.RateLimiting;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.Assistants.Features;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Legivum.Modules.Assistants.Endpoints;

// Stands in front of the protocol library: nothing reaches it without a
// credential that works at this moment. The credential is read from the
// Authorization header only, so one in a URL, a form or a cookie is ignored.
internal sealed class AssistantAccessMiddleware(RequestDelegate next)
{
    private const long MaximumRequestBytes = 256 * 1024;

    public async Task InvokeAsync(
        HttpContext context,
        AssistantOriginPolicy originPolicy,
        AssistantRateLimits rateLimits,
        IAssistantAuthenticator authenticator,
        AssistantRequest assistantRequest)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!originPolicy.IsAllowed(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        using RateLimitLease address = rateLimits.AcquireForAddress(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        if (!address.IsAcquired)
        {
            TooManyRequests(context);
            return;
        }

        AssistantActor? actor =
            context.Request.Headers.Authorization.Count == 1 &&
            BearerCredentialPolicy.TryReadToken(context.Request.Headers.Authorization, out string credential)
                ? await authenticator.AuthenticateAsync(credential, context.RequestAborted)
                : null;
        if (actor is null)
        {
            // The same answer for a missing, unknown, expired and revoked
            // credential: it says nothing about which one it was.
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.WWWAuthenticate = authenticator.ResourceMetadataAddress is { } metadata
                ? $"Bearer resource_metadata=\"{metadata}\""
                : "Bearer";
            return;
        }

        using RateLimitLease credentialLease = await rateLimits.AcquireForCredentialAsync(
            actor.CredentialId,
            context.RequestAborted);
        if (!credentialLease.IsAcquired)
        {
            TooManyRequests(context);
            return;
        }

        IHttpMaxRequestBodySizeFeature? bodySize =
            context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodySize is { IsReadOnly: false })
        {
            bodySize.MaxRequestBodySize = MaximumRequestBytes;
        }

        assistantRequest.Authenticate(actor);
        await next(context);
    }

    private static void TooManyRequests(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = "60";
    }
}
