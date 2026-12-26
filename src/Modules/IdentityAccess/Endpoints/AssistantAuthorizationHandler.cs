using System.Security.Claims;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Microsoft.AspNetCore.Http;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace Legivum.Modules.IdentityAccess.Endpoints;

// The assistant half of the authorization and token endpoints. OpenIddict has
// checked the client, the redirect address, PKCE, the scopes and the resource
// by the time either method runs; what is left is who agreed to what.
internal sealed class AssistantAuthorizationHandler(
    AssistantSignInPolicy policy,
    AssistantConsentProtector protector,
    AssistantConnectionService connections,
    ClientMetadataCache clients,
    SessionService sessions)
{
    internal async Task<IResult> AuthorizeAsync(
        HttpContext context,
        OpenIddictRequest request,
        CancellationToken cancellationToken)
    {
        if (!policy.IsEnabled || !HttpMethods.IsGet(context.Request.Method))
        {
            return Refuse(
                OpenIddictConstants.Errors.InvalidRequest,
                "Assistants cannot sign in this way.");
        }
        if (request.GetScopes().Except(AssistantSignInPolicy.GrantableScopes, StringComparer.Ordinal).Any())
        {
            return Refuse(
                OpenIddictConstants.Errors.InvalidScope,
                "The requested scope is not available to assistants.");
        }
        if (!NamesOnlyThisResource(request, required: true))
        {
            return Refuse(
                OpenIddictConstants.Errors.InvalidTarget,
                "The resource parameter must name this server's assistant endpoint.");
        }

        context.Request.Cookies.TryGetValue(IdentityAccessDefaults.SessionCookieName, out string? token);
        AuthenticatedSession? session = await sessions.AuthenticateAsync(token, touch: true, cancellationToken);
        if (session is null)
        {
            return Results.Redirect(
                NativeAuthorizationEndpointRouteBuilderExtensions.SignInRedirect(context));
        }

        (string query, string? sealedDecision) = SplitDecision(context.Request.QueryString.Value ?? string.Empty);
        if (protector.OpenDecision(sealedDecision) is { } decision &&
            decision.AccountId == session.AccountId &&
            decision.QueryHash == AssistantConsentProtector.Hash(query))
        {
            if (decision.ConnectionId is not Guid connectionId)
            {
                return Refuse(
                    OpenIddictConstants.Errors.AccessDenied,
                    "The user did not allow the connection.");
            }

            ClaimsPrincipal? principal = await connections.ActivateAsync(
                session,
                connectionId,
                request.ClientId!,
                cancellationToken);
            if (principal is not null)
            {
                return SignIn(principal);
            }
            // Used once already, or too old: the reader is asked again.
        }

        if (request.HasPromptValue(OpenIddictConstants.PromptValues.None))
        {
            return Refuse(
                OpenIddictConstants.Errors.ConsentRequired,
                "The user has to allow the connection.");
        }

        ClientMetadataResult client = await clients.GetAsync(
            session.AccountId,
            request.ClientId!,
            cancellationToken);
        if (client.Metadata is null)
        {
            return Results.Redirect($"{AssistantClientMiddleware.ConsentPath}?problem=client");
        }

        string[] requested =
        [
            .. AssistantPermissions.All.Where(permission =>
                request.GetScopes().Length == 0 || request.HasScope(permission)),
        ];
        string sealedRequest = protector.Seal(new PendingAssistantRequest(
            session.AccountId,
            client.Metadata.ClientId,
            client.Metadata.Name,
            client.Metadata.Host,
            request.RedirectUri!,
            requested,
            query));
        // In the fragment, so the request never reaches a log or a referrer.
        return Results.Redirect(
            $"{AssistantClientMiddleware.ConsentPath}#request={Uri.EscapeDataString(sealedRequest)}");
    }

    internal async Task<IResult> ExchangeAsync(
        OpenIddictRequest request,
        ClaimsPrincipal grant,
        Guid connectionId,
        CancellationToken cancellationToken)
    {
        if (!NamesOnlyThisResource(request, required: false))
        {
            return Refuse(
                OpenIddictConstants.Errors.InvalidTarget,
                "The grant belongs to another resource.");
        }

        ClaimsPrincipal? principal = policy.IsEnabled
            ? await connections.CreatePrincipalAsync(
                connectionId,
                request.ClientId,
                grant.GetScopes(),
                cancellationToken)
            : null;
        return principal is null
            ? Refuse(
                OpenIddictConstants.Errors.InvalidGrant,
                "The supplied grant is no longer valid.")
            : SignIn(principal);
    }

    private bool NamesOnlyThisResource(OpenIddictRequest request, bool required)
    {
        var resources = request.GetResources();
        return resources.Length == 0
            ? !required
            : resources.All(resource => string.Equals(resource, policy.Resource, StringComparison.Ordinal));
    }

    private static (string Query, string? Decision) SplitDecision(string query)
    {
        const string Separator = "&" + AssistantConsentProtector.DecisionParameter + "=";
        int start = query.IndexOf(Separator, StringComparison.Ordinal);
        return start < 0
            ? (query, null)
            : (query[..start], Uri.UnescapeDataString(query[(start + Separator.Length)..]));
    }

    private static IResult SignIn(ClaimsPrincipal principal) =>
        Results.SignIn(
            principal,
            properties: null,
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

    private static IResult Refuse(string error, string description) =>
        NativeAuthorizationEndpointRouteBuilderExtensions.Forbid(error, description);
}
