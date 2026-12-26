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

        string credential = string.Empty;
        string? recognized =
            context.Request.Headers.Authorization.Count == 1 &&
            BearerCredentialPolicy.TryReadToken(context.Request.Headers.Authorization, out credential)
                ? await authenticator.RecognizeAsync(credential, context.RequestAborted)
                : null;
        if (recognized is null)
        {
            Unauthorized(context, authenticator);
            return;
        }

        using RateLimitLease lease = await rateLimits.AcquireAsync(recognized, context.RequestAborted);
        if (!lease.IsAcquired)
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = "60";
            return;
        }

        AssistantActor? actor = await authenticator.AuthenticateAsync(credential, context.RequestAborted);
        if (actor is null)
        {
            Unauthorized(context, authenticator);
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

    // The same answer for a missing, invented, expired and revoked credential:
    // it says nothing about which one it was.
    private static void Unauthorized(HttpContext context, IAssistantAuthenticator authenticator)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = authenticator.ResourceMetadataAddress is { } metadata
            ? $"Bearer resource_metadata=\"{metadata}\""
            : "Bearer";
    }
}
