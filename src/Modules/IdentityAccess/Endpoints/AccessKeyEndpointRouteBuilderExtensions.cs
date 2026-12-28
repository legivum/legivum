using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.AccessKeys;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace Legivum.Modules.IdentityAccess.Endpoints;

public static class AccessKeyEndpointRouteBuilderExtensions
{
    private const string ProblemContentType = "application/problem+json";

    public static IEndpointRouteBuilder MapAccessKeyEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/account/access-keys", ListAsync)
            .WithName("listAccessKeys")
            .WithSummary("List the account's assistant access keys")
            .WithDescription(
                "Returns at most 50 keys, working ones first, and what a new key can be allowed to do. " +
                "A key's secret is never returned.")
            .WithTags("Identity")
            .Produces<AccessKeyListResponse>()
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status401Unauthorized, ProblemContentType);
        endpoints.MapPost("/api/v1/account/access-keys", CreateAsync)
            .WithName("createAccessKey")
            .WithSummary("Create an assistant access key")
            .WithDescription(
                "Requires the account password. The secret is in this response only; the server " +
                "keeps a keyed hash. The key works on the assistant endpoint, not on this API.")
            .WithTags("Identity")
            .Produces<CreatedAccessKeyResponse>(StatusCodes.Status201Created)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status400BadRequest, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status409Conflict, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status429TooManyRequests, ProblemContentType);
        endpoints.MapDelete("/api/v1/account/access-keys/{keyId:guid}", RevokeAsync)
            .WithName("revokeAccessKey")
            .WithSummary("Revoke an assistant access key")
            .WithDescription("Takes effect at the key's next call. Revoking twice is not an error.")
            .WithTags("Identity")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status400BadRequest, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status404NotFound, ProblemContentType);
        return endpoints;
    }

    private static async Task<Results<Ok<AccessKeyListResponse>, ProblemHttpResult>> ListAsync(
        HttpContext context,
        [FromServices] HttpContextAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] AccessKeyService service,
        [FromServices] IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        AuthenticatedSession? session = await actorAccessor.GetCurrentSessionAsync(cancellationToken);
        if (session is null)
        {
            return Unauthorized();
        }

        string endpoint = CanonicalOriginPolicy
            .ResolveForRequest(configuration, context.Request.Host.Host, context.Request.Host.Port)
            .GetLeftPart(UriPartial.Authority) + AssistantEndpoint.Path;
        return TypedResults.Ok(new AccessKeyListResponse(
            endpoint,
            await service.ListAsync(session.AccountId, cancellationToken),
            AccessPermissions.Areas));
    }

    private static async Task<Results<Created<CreatedAccessKeyResponse>, ProblemHttpResult>> CreateAsync(
        CreateAccessKeyRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] HttpContextAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] AccessKeyService service,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        if (!await HasValidOriginAsync(context, antiforgery))
        {
            return CsrfInvalid();
        }
        AuthenticatedSession? session = await actorAccessor.GetCurrentSessionAsync(cancellationToken);
        if (session is null)
        {
            return Unauthorized();
        }

        AccessKeyCreation creation = await service.CreateAsync(
            session,
            request,
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            cancellationToken);
        switch (creation.Status)
        {
            case AccessKeyCreationStatus.Created:
                return TypedResults.Created(
                    $"/api/v1/account/access-keys/{creation.Created!.Key.Id}",
                    creation.Created);
            case AccessKeyCreationStatus.WrongPassword:
                // Not 401: the session is fine, and a client must not end it.
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "The password is not correct.",
                    "legivum.identity.password_confirmation_failed");
            case AccessKeyCreationStatus.RateLimited:
                context.Response.Headers.RetryAfter = "60";
                return Problem(
                    StatusCodes.Status429TooManyRequests,
                    "Too many attempts.",
                    "legivum.identity.password_confirmation_rate_limited");
            case AccessKeyCreationStatus.LimitReached:
                return Problem(
                    StatusCodes.Status409Conflict,
                    $"An account can have at most {AccessKeyService.MaximumActiveKeys} working keys.",
                    "legivum.identity.access_key_limit");
            default:
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "The access key request is not valid.",
                    "legivum.identity.access_key_invalid");
        }
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RevokeAsync(
        Guid keyId,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] HttpContextAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] AccessKeyService service,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        if (!await HasValidOriginAsync(context, antiforgery))
        {
            return CsrfInvalid();
        }
        AuthenticatedSession? session = await actorAccessor.GetCurrentSessionAsync(cancellationToken);
        if (session is null)
        {
            return Unauthorized();
        }

        return await service.RevokeAsync(session, keyId, cancellationToken)
            ? TypedResults.NoContent()
            : Problem(
                StatusCodes.Status404NotFound,
                "The access key was not found.",
                "legivum.identity.access_key_not_found");
    }

    private static async Task<bool> HasValidOriginAsync(HttpContext context, IAntiforgery antiforgery) =>
        BearerCredentialPolicy.CarriesBearerCredential(context.Request.Headers.Authorization) ||
        await antiforgery.IsRequestValidAsync(context);

    private static void SetNoStore(HttpContext context) =>
        context.Response.Headers.CacheControl = "no-store";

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
}
