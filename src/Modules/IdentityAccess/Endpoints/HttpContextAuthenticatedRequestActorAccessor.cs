using System.Security.Claims;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Legivum.Modules.IdentityAccess.Features.NativeAuthorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;

namespace Legivum.Modules.IdentityAccess.Endpoints;

// A protected API request is authorized by exactly one of three credentials: the
// same-origin browser session cookie, an OpenIddict bearer access token from
// the native client, or an access key on an endpoint that is open to keys. A
// bearer credential is preferred when present so that a stray cookie can never
// silently upgrade a native request (D-057).
internal sealed class HttpContextAuthenticatedRequestActorAccessor(
    IHttpContextAccessor httpContextAccessor,
    SessionService sessionService,
    NativeGrantSessionStore nativeSessions) : IAuthenticatedRequestActorAccessor
{
    public async ValueTask<AuthenticatedRequestActor?> GetCurrentAsync(
        CancellationToken cancellationToken)
    {
        HttpContext? context = httpContextAccessor.HttpContext;
        if (context is not null && AccessKeyCredential.IsPresentedIn(context.Request.Headers.Authorization))
        {
            // A key has no session and is never an administrator, whoever owns
            // it. It counts only where the key check let it through.
            return context.Features.Get<AcceptedAccessKey>() is { Actor: { } key }
                ? new AuthenticatedRequestActor(key.AccountId, Guid.Empty, IsInstanceAdmin: false)
                : null;
        }

        AuthenticatedSession? session = await GetCurrentSessionAsync(cancellationToken);
        return session is null
            ? null
            : new AuthenticatedRequestActor(
                session.AccountId,
                session.SessionId,
                session.IsInstanceAdmin);
    }

    internal async ValueTask<AuthenticatedSession?> GetCurrentSessionAsync(
        CancellationToken cancellationToken)
    {
        HttpContext? context = httpContextAccessor.HttpContext;
        if (context is null)
        {
            return null;
        }

        // Accounts, keys and passwords ask for the session itself, which a key
        // does not have.
        if (AccessKeyCredential.IsPresentedIn(context.Request.Headers.Authorization))
        {
            return null;
        }

        if (BearerCredentialPolicy.CarriesBearerCredential(context.Request.Headers.Authorization))
        {
            return await AuthenticateBearerAsync(context, cancellationToken);
        }

        context.Request.Cookies.TryGetValue(
            IdentityAccessDefaults.SessionCookieName,
            out string? token);
        return await sessionService.AuthenticateAsync(
            token,
            touch: true,
            cancellationToken);
    }

    private async ValueTask<AuthenticatedSession?> AuthenticateBearerAsync(
        HttpContext context,
        CancellationToken cancellationToken)
    {
        AuthenticateResult result = await context.AuthenticateAsync(
            OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        if (result.Principal is not { } principal)
        {
            return null;
        }

        Guid? accountId = NativeAuthorizationService.ReadAccountId(principal);
        Guid? sessionId = NativeAuthorizationService.ReadSessionId(principal);
        if (accountId is null || sessionId is null || !HasApiScope(principal))
        {
            return null;
        }

        // The token is cryptographically intact and its storage entry is still
        // valid, but the device session is the final authority: revoking it
        // ends access immediately rather than at token expiry.
        NativeGrantSession? session = await nativeSessions.FindActiveAsync(
            sessionId.Value,
            cancellationToken);
        return session is null || session.AccountId != accountId.Value
            ? null
            : new AuthenticatedSession(
                session.AccountId,
                session.Username,
                session.IsInstanceAdmin,
                session.SessionId,
                session.SecurityStamp);
    }

    // Audience as well as scope: a token for another resource of this instance,
    // such as the assistant endpoint, is not a token for this API.
    private static bool HasApiScope(ClaimsPrincipal principal) =>
        principal.HasAudience(NativeClientRegistry.ApiResource) &&
        principal.HasScope(NativeClientRegistry.ApiScope);
}
