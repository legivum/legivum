using System.Security.Claims;
using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Legivum.Modules.IdentityAccess.Features.NativeAuthorization;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace Legivum.Modules.IdentityAccess.Endpoints;

// RFC 6749 / 7636 / 7009 protocol surface for the native Android client and,
// through AssistantAuthorizationHandler, for assistants that sign in. These
// are OAuth protocol endpoints, not Legivum CRUD resources: they are excluded
// from the OpenAPI document and the generated TypeScript client on purpose, and
// the standard AppAuth client speaks to them directly.
public static class NativeAuthorizationEndpointRouteBuilderExtensions
{
    // The composition root needs this prefix to scope the authentication
    // middleware to the OAuth protocol surface.
    public const string EndpointPrefix = "/connect";

    internal const string AuthorizationPath = "/connect/authorize";
    internal const string TokenPath = "/connect/token";
    internal const string RevocationPath = "/connect/revoke";

    // Gives real codes and tokens a rate limit of their own. Goes right before
    // the rate limiter.
    public static IApplicationBuilder UseTokenRequestRecognition(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseWhen(
            static context => HttpMethods.IsPost(context.Request.Method) &&
                context.Request.Path.Equals(TokenPath, StringComparison.OrdinalIgnoreCase),
            NativeTokenRateLimitPolicy.UseRecognition);
    }

    public static IEndpointRouteBuilder MapNativeAuthorizationEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapMethods(AuthorizationPath, [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync)
            .ExcludeFromDescription();
        endpoints.MapPost(TokenPath, ExchangeAsync)
            .RequireRateLimiting(NativeTokenRateLimitPolicy.Name)
            .ExcludeFromDescription();
        // The revocation endpoint is not passthrough-enabled: OpenIddict
        // answers it entirely from the authentication middleware, and
        // RevokeNativeGrantSessionHandler ends the device session as part of
        // that flow. Mapping a route here would be unreachable code.
        return endpoints;
    }

    private static async Task<IResult> AuthorizeAsync(
        HttpContext context,
        [FromServices] SessionService sessionService,
        [FromServices] NativeAuthorizationService authorization,
        [FromServices] AssistantAuthorizationHandler assistants,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        OpenIddictRequest request = ReadRequest(context);

        // RequireProofKeyForCodeExchange only makes PKCE mandatory; it still
        // accepts the plain transform, and an omitted method defaults to plain.
        // A public client on a shared device needs the hashed transform, so the
        // S256 requirement is enforced here (RFC 7636 section 4.4).
        if (!string.Equals(
            request.CodeChallengeMethod,
            OpenIddictConstants.CodeChallengeMethods.Sha256,
            StringComparison.Ordinal))
        {
            return Forbid(
                OpenIddictConstants.Errors.InvalidRequest,
                "The S256 code challenge method is required.");
        }

        if (AssistantSignInPolicy.IsAssistantClient(request.ClientId))
        {
            return await assistants.AuthorizeAsync(context, request, cancellationToken);
        }

        // OpenIddict exempts the standard openid and offline_access scopes from
        // the client's scope permissions, so a request for openid would be
        // honoured and then silently narrowed. Legivum refuses it instead: the
        // native client is an API client, and a scope it may not have is an
        // error rather than something to quietly drop.
        if (request.GetScopes().Except(
            NativeClientRegistry.GrantableScopes,
            StringComparer.Ordinal).Any())
        {
            return Forbid(
                OpenIddictConstants.Errors.InvalidScope,
                "The requested scope is not permitted for this client.");
        }

        // The system browser carries the ordinary Legivum session cookie. When
        // it is absent the user is sent to the web sign-in screen and returns
        // to this exact authorization request; the native app never collects
        // credentials itself (RFC 8252).
        context.Request.Cookies.TryGetValue(
            IdentityAccessDefaults.SessionCookieName,
            out string? sessionToken);
        AuthenticatedSession? session = await sessionService.AuthenticateAsync(
            sessionToken,
            touch: true,
            cancellationToken);
        if (session is null)
        {
            return Results.Redirect(SignInRedirect(context));
        }

        ClaimsPrincipal principal = await authorization.CreateGrantPrincipalAsync(
            session.AccountId,
            session.SecurityStamp,
            request.GetScopes(),
            cancellationToken);
        return Results.SignIn(
            principal,
            properties: null,
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> ExchangeAsync(
        HttpContext context,
        [FromServices] NativeAuthorizationService authorization,
        [FromServices] NativeGrantSessionStore sessions,
        [FromServices] AssistantAuthorizationHandler assistants,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        OpenIddictRequest request = ReadRequest(context);
        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
        {
            // Every other grant type is absent from the client's permission
            // allowlist, so OpenIddict rejects it before reaching this handler.
            // This guard keeps the contract explicit if that ever changes.
            return Forbid(
                OpenIddictConstants.Errors.UnsupportedGrantType,
                "Only the authorization code and refresh token grants are supported.");
        }

        AuthenticateResult result = await context.AuthenticateAsync(
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        if (result.Principal is not { } grant)
        {
            return Forbid(
                OpenIddictConstants.Errors.InvalidGrant,
                "The supplied grant is no longer valid.");
        }

        if (AssistantConnectionService.ReadConnectionId(grant) is { } connectionId)
        {
            return await assistants.ExchangeAsync(request, grant, connectionId, cancellationToken);
        }

        Guid? accountId = NativeAuthorizationService.ReadAccountId(grant);
        Guid? sessionId = NativeAuthorizationService.ReadSessionId(grant);
        if (accountId is null || sessionId is null)
        {
            return Forbid(
                OpenIddictConstants.Errors.InvalidGrant,
                "The supplied grant is no longer valid.");
        }

        // The device session is the authority on whether this grant family is
        // still alive. A session revoked by reuse detection, by an explicit
        // revocation or by account deactivation kills the refresh chain even
        // though the presented token itself is still well formed.
        NativeGrantSession? active = await sessions.FindActiveAsync(
            sessionId.Value,
            cancellationToken);
        if (active is null || active.AccountId != accountId.Value)
        {
            return Forbid(
                OpenIddictConstants.Errors.InvalidGrant,
                "The supplied grant is no longer valid.");
        }

        ClaimsPrincipal principal = NativeAuthorizationService.RenewGrantPrincipal(
            active,
            grant.GetScopes());
        await authorization.RecordTokenIssuedAsync(
            active.AccountId,
            active.SessionId,
            request.IsRefreshTokenGrantType()
                ? "RefreshTokenRotated"
                : "AuthorizationCodeRedeemed",
            cancellationToken);
        return Results.SignIn(
            principal,
            properties: null,
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    internal static string SignInRedirect(HttpContext context)
    {
        string returnUrl = context.Request.Path + context.Request.QueryString;
        return $"/login?returnUrl={Uri.EscapeDataString(returnUrl)}";
    }

    private static OpenIddictRequest ReadRequest(HttpContext context) =>
        context.GetOpenIddictServerRequest() ??
            throw new InvalidOperationException(
                "The OpenIddict server request could not be resolved.");

    internal static IResult Forbid(string error, string description) =>
        Results.Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
            }),
            [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

    private static void SetNoStore(HttpContext context) =>
        context.Response.Headers.CacheControl = "no-store";
}
