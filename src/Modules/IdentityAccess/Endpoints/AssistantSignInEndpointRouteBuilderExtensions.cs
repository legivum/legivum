using System.Text.Json.Serialization;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.IdentityAccess.Endpoints;

public static class AssistantSignInEndpointRouteBuilderExtensions
{
    private const string ProblemContentType = "application/problem+json";
    private static readonly string[] HeaderOnly = ["header"];
    private static readonly string[] Code = ["code"];
    private static readonly string[] Query = ["query"];
    private static readonly string[] Grants = ["authorization_code", "refresh_token"];
    private static readonly string[] HashedChallenge = ["S256"];
    private static readonly string[] PublicClient = ["none"];

    public static IApplicationBuilder UseAssistantSignIn(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseWhen(
            static context => context.Request.Path.Equals(
                NativeAuthorizationEndpointRouteBuilderExtensions.AuthorizationPath,
                StringComparison.OrdinalIgnoreCase),
            static branch => branch.UseMiddleware<AssistantClientMiddleware>());
    }

    public static IEndpointRouteBuilder MapAssistantSignInEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        // Discovery documents are part of the OAuth protocol, not of the API.
        endpoints.MapGet(AssistantSignInPolicy.ServerMetadataPath, GetServerMetadata)
            .ExcludeFromDescription();
        endpoints.MapGet(AssistantSignInPolicy.ResourceMetadataPath, GetResourceMetadata)
            .ExcludeFromDescription();
        endpoints.MapGet(
                AssistantSignInPolicy.ResourceMetadataPath + AssistantEndpoint.Path,
                GetResourceMetadata)
            .ExcludeFromDescription();

        endpoints.MapGet("/api/v1/account/assistant-connections", ListAsync)
            .WithName("listAssistantConnections")
            .WithSummary("List the assistants the account signed in")
            .WithDescription("Returns at most 50 connections, working ones first.")
            .WithTags("Identity")
            .Produces<AssistantConnectionListResponse>()
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status401Unauthorized, ProblemContentType);
        endpoints.MapDelete("/api/v1/account/assistant-connections/{connectionId:guid}", DisconnectAsync)
            .WithName("disconnectAssistant")
            .WithSummary("Disconnect an assistant")
            .WithDescription("Ends every token of the connection at once. Repeating it is not an error.")
            .WithTags("Identity")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status400BadRequest, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status404NotFound, ProblemContentType);
        endpoints.MapPost("/api/v1/account/assistant-requests/review", ReviewAsync)
            .WithName("reviewAssistantRequest")
            .WithSummary("Read who asks to connect and for what")
            .WithDescription("Opens the sealed request that the authorization endpoint gave to the consent page.")
            .WithTags("Identity")
            .Produces<AssistantRequestResponse>()
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status400BadRequest, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status410Gone, ProblemContentType);
        endpoints.MapPost("/api/v1/account/assistant-requests/answer", AnswerAsync)
            .WithName("answerAssistantRequest")
            .WithSummary("Allow or refuse an assistant")
            .WithDescription(
                "Allowing requires the account password and at least one requested permission. Returns the " +
                "path of this instance at which the browser finishes the sign-in.")
            .WithTags("Identity")
            .Produces<AssistantAnswerResponse>()
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status400BadRequest, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status409Conflict, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status410Gone, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status429TooManyRequests, ProblemContentType);
        return endpoints;
    }

    // RFC 8414. Only what an assistant may use is announced; the Android app
    // has its own fixed configuration.
    private static IResult GetServerMetadata([FromServices] AssistantSignInPolicy policy) =>
        policy.IsEnabled
            ? Results.Json(new AuthorizationServerMetadata(
                policy.Issuer,
                policy.Issuer + NativeAuthorizationEndpointRouteBuilderExtensions.AuthorizationPath,
                policy.Issuer + NativeAuthorizationEndpointRouteBuilderExtensions.TokenPath,
                policy.Issuer + NativeAuthorizationEndpointRouteBuilderExtensions.RevocationPath,
                AssistantSignInPolicy.GrantableScopes,
                Code,
                Query,
                Grants,
                HashedChallenge,
                PublicClient,
                PublicClient,
                ClientIdMetadataDocumentSupported: true,
                IssuerInResponseSupported: true))
            : Results.NotFound();

    // RFC 9728.
    private static IResult GetResourceMetadata([FromServices] AssistantSignInPolicy policy) =>
        policy.IsEnabled
            ? Results.Json(new ProtectedResourceMetadata(
                policy.Resource,
                [policy.Issuer],
                AssistantPermissions.All,
                HeaderOnly,
                "Legivum"))
            : Results.NotFound();

    private static async Task<Results<Ok<AssistantConnectionListResponse>, ProblemHttpResult>> ListAsync(
        HttpContext context,
        [FromServices] HttpContextAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] AssistantConnectionService connections,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        AuthenticatedSession? session = await actorAccessor.GetCurrentSessionAsync(cancellationToken);
        return session is null
            ? Unauthorized()
            : TypedResults.Ok(new AssistantConnectionListResponse(
                await connections.ListAsync(session.AccountId, cancellationToken)));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DisconnectAsync(
        Guid connectionId,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] HttpContextAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] AssistantConnectionService connections,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        if (!BearerCredentialPolicy.CarriesBearerCredential(context.Request.Headers.Authorization) &&
            !await antiforgery.IsRequestValidAsync(context))
        {
            return CsrfInvalid();
        }
        AuthenticatedSession? session = await actorAccessor.GetCurrentSessionAsync(cancellationToken);
        if (session is null)
        {
            return Unauthorized();
        }

        return await connections.DisconnectAsync(session, connectionId, cancellationToken)
            ? TypedResults.NoContent()
            : Problem(
                StatusCodes.Status404NotFound,
                "The assistant connection was not found.",
                "legivum.identity.assistant_connection_not_found");
    }

    private static async Task<Results<Ok<AssistantRequestResponse>, ProblemHttpResult>> ReviewAsync(
        ReviewAssistantRequest body,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] HttpContextAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] AssistantConnectionService connections,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        if (!await antiforgery.IsRequestValidAsync(context))
        {
            return CsrfInvalid();
        }
        AuthenticatedSession? session = await GetBrowserSessionAsync(context, actorAccessor, cancellationToken);
        if (session is null)
        {
            return Unauthorized();
        }

        return connections.Review(session.AccountId, body.Request) is { } review
            ? TypedResults.Ok(review)
            : RequestEnded();
    }

    private static async Task<Results<Ok<AssistantAnswerResponse>, ProblemHttpResult>> AnswerAsync(
        AnswerAssistantRequest body,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] HttpContextAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] AssistantConnectionService connections,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        if (!await antiforgery.IsRequestValidAsync(context))
        {
            return CsrfInvalid();
        }
        AuthenticatedSession? session = await GetBrowserSessionAsync(context, actorAccessor, cancellationToken);
        if (session is null)
        {
            return Unauthorized();
        }

        AssistantAnswer answer = await connections.AnswerAsync(
            session,
            body,
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            cancellationToken);
        switch (answer.Status)
        {
            case AssistantAnswerStatus.Answered:
                return TypedResults.Ok(new AssistantAnswerResponse(answer.ContinueAt!));
            case AssistantAnswerStatus.RequestEnded:
                return RequestEnded();
            case AssistantAnswerStatus.WrongPassword:
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "The password is not correct.",
                    "legivum.identity.password_confirmation_failed");
            case AssistantAnswerStatus.RateLimited:
                context.Response.Headers.RetryAfter = "60";
                return Problem(
                    StatusCodes.Status429TooManyRequests,
                    "Too many attempts.",
                    "legivum.identity.password_confirmation_rate_limited");
            case AssistantAnswerStatus.LimitReached:
                return Problem(
                    StatusCodes.Status409Conflict,
                    $"An account can have at most {AssistantConnectionService.MaximumActiveConnections} connected assistants.",
                    "legivum.identity.assistant_connection_limit");
            default:
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "The answer is not valid.",
                    "legivum.identity.assistant_answer_invalid");
        }
    }

    // Consent happens in the browser that carries the reader's own session. A
    // token, whoever holds it, cannot give consent for them.
    private static async ValueTask<AuthenticatedSession?> GetBrowserSessionAsync(
        HttpContext context,
        HttpContextAuthenticatedRequestActorAccessor actorAccessor,
        CancellationToken cancellationToken) =>
        BearerCredentialPolicy.CarriesBearerCredential(context.Request.Headers.Authorization)
            ? null
            : await actorAccessor.GetCurrentSessionAsync(cancellationToken);

    private static void SetNoStore(HttpContext context) =>
        context.Response.Headers.CacheControl = "no-store";

    private static ProblemHttpResult RequestEnded() =>
        Problem(
            StatusCodes.Status410Gone,
            "The connection request has ended.",
            "legivum.identity.assistant_request_ended");

    private static ProblemHttpResult CsrfInvalid() =>
        Problem(
            StatusCodes.Status400BadRequest,
            "The request could not be validated.",
            "legivum.identity.csrf_invalid");

    private static ProblemHttpResult Unauthorized() =>
        Problem(
            StatusCodes.Status401Unauthorized,
            "Authentication is required.",
            "legivum.identity.unauthorized");

    private static ProblemHttpResult Problem(int status, string title, string code) =>
        TypedResults.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    private sealed record AuthorizationServerMetadata(
        [property: JsonPropertyName("issuer")] string Issuer,
        [property: JsonPropertyName("authorization_endpoint")] string AuthorizationEndpoint,
        [property: JsonPropertyName("token_endpoint")] string TokenEndpoint,
        [property: JsonPropertyName("revocation_endpoint")] string RevocationEndpoint,
        [property: JsonPropertyName("scopes_supported")] IReadOnlyList<string> Scopes,
        [property: JsonPropertyName("response_types_supported")] IReadOnlyList<string> ResponseTypes,
        [property: JsonPropertyName("response_modes_supported")] IReadOnlyList<string> ResponseModes,
        [property: JsonPropertyName("grant_types_supported")] IReadOnlyList<string> GrantTypes,
        [property: JsonPropertyName("code_challenge_methods_supported")] IReadOnlyList<string> CodeChallengeMethods,
        [property: JsonPropertyName("token_endpoint_auth_methods_supported")] IReadOnlyList<string> TokenAuthMethods,
        [property: JsonPropertyName("revocation_endpoint_auth_methods_supported")] IReadOnlyList<string> RevocationAuthMethods,
        [property: JsonPropertyName("client_id_metadata_document_supported")] bool ClientIdMetadataDocumentSupported,
        [property: JsonPropertyName("authorization_response_iss_parameter_supported")] bool IssuerInResponseSupported);

    private sealed record ProtectedResourceMetadata(
        [property: JsonPropertyName("resource")] string Resource,
        [property: JsonPropertyName("authorization_servers")] IReadOnlyList<string> AuthorizationServers,
        [property: JsonPropertyName("scopes_supported")] IReadOnlyList<string> Scopes,
        [property: JsonPropertyName("bearer_methods_supported")] IReadOnlyList<string> BearerMethods,
        [property: JsonPropertyName("resource_name")] string ResourceName);
}
