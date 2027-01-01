using System.Globalization;
using System.Threading.RateLimiting;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.Assistants.Features;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Legivum.Modules.Assistants.Endpoints;

// The door for access keys on the ordinary API. Only requests that carry a key
// come here; those of the web and Android app pass by. An endpoint that does
// not name the permissions it takes is closed to every key.
internal sealed class AccessKeyApiMiddleware(RequestDelegate next)
{
    private const long MaximumRequestBytes = 16 * 1024;

    public async Task InvokeAsync(
        HttpContext context,
        AssistantRateLimits rateLimits,
        IAssistantAuthenticator authenticator,
        AssistantRequest assistantRequest)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.Request.Cookies.ContainsKey(AccessKeyCredential.SessionCookieName))
        {
            // Two identities in one request: neither is picked.
            await ProgramProblems.WriteAsync(
                context,
                StatusCodes.Status400BadRequest,
                "A request carries an access key or a browser session, not both.",
                "two_identities");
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
            await UnauthorizedAsync(context);
            return;
        }

        // The same room as at the assistant endpoint: a key has one allowance,
        // wherever it is used.
        using RateLimitLease lease = await rateLimits.AcquireAsync(recognized, context.RequestAborted);
        if (!lease.IsAcquired)
        {
            context.Response.Headers.RetryAfter = "60";
            await ProgramProblems.WriteAsync(
                context,
                StatusCodes.Status429TooManyRequests,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A key can send {AssistantRateLimits.RequestsPerCredential} requests a minute."),
                "rate_limited");
            return;
        }

        AssistantActor? actor = await authenticator.AuthenticateAsync(credential, context.RequestAborted);
        if (actor is null)
        {
            await UnauthorizedAsync(context);
            return;
        }

        if (context.GetEndpoint()?.Metadata.GetMetadata<AccessKeyOpening>() is not { } opening)
        {
            await ProgramProblems.WriteAsync(
                context,
                StatusCodes.Status403Forbidden,
                "This address is not open to access keys.",
                "closed_to_keys");
            return;
        }
        if (!opening.Permissions.All(actor.Can))
        {
            await ProgramProblems.WriteAsync(
                context,
                StatusCodes.Status403Forbidden,
                $"The key needs these permissions: {string.Join(", ", opening.Permissions)}.",
                "permission_missing");
            return;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
        {
            bodySize.MaxRequestBodySize = MaximumRequestBytes;
        }
        assistantRequest.Authenticate(actor);
        context.Features.Set(new AcceptedAccessKey(actor));
        await next(context);
    }

    // The same answer for an invented, expired and revoked key.
    private static Task UnauthorizedAsync(HttpContext context)
    {
        context.Response.Headers.WWWAuthenticate = "Bearer";
        return ProgramProblems.WriteAsync(
            context,
            StatusCodes.Status401Unauthorized,
            "The access key does not work.",
            "key_invalid");
    }
}
