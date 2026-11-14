using System.Globalization;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Sync.Contracts;
using Legivum.Modules.Sync.Features;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Sync.Endpoints;

public static class SyncEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapSyncEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/sync/libraries", ReadLibrariesAsync)
            .WithName("pullSyncLibraries")
            .WithSummary("Read an account-scoped library baseline or change page")
            .WithTags("Sync")
            .Produces<LibraryPullResponse>()
            .Produces<SyncProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<SyncProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<SyncProblemDetails>(StatusCodes.Status410Gone, "application/problem+json");
        endpoints.MapPut(
                "/api/v1/sync/operations/{operationId:guid}/reading-progress",
                ApplyReadingProgressAsync)
            .WithName("applySyncReadingProgress")
            .WithSummary("Apply an idempotent reading progress operation")
            .WithTags("Sync")
            .Produces<ApplyReadingProgressOperationResponse>()
            .Produces<SyncProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<SyncProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<SyncProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<SyncProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        return endpoints;
    }

    private static async Task<IResult> ReadLibrariesAsync(
        [FromQuery] string? cursor,
        [FromQuery] string? limit,
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        LibraryPullService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
            return Problem(StatusCodes.Status401Unauthorized, "Authentication is required.", "legivum.identity.unauthorized");
        int pageSize = 100;
        if (limit is not null && (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out pageSize) ||
            pageSize is < 1 or > 500))
            return Problem(StatusCodes.Status400BadRequest, "The sync page limit is invalid.", "legivum.sync.limit_invalid");
        LibraryPullResult result = await service.ReadAsync(actor.AccountId, pageSize, cursor, cancellationToken);
        return result.Status switch
        {
            LibraryPullCursorStatus.Valid when result.Response is not null => TypedResults.Ok(result.Response),
            LibraryPullCursorStatus.Invalid => Problem(StatusCodes.Status400BadRequest,
                "The sync cursor is invalid.", "legivum.sync.cursor_invalid"),
            LibraryPullCursorStatus.Stale => Problem(StatusCodes.Status410Gone,
                "The sync cursor requires a full resync.", "legivum.sync.cursor_stale"),
            _ => throw new InvalidOperationException("The library pull result is invalid."),
        };
    }

    private static async Task<IResult> ApplyReadingProgressAsync(
        Guid operationId,
        ApplyReadingProgressOperationRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingProgressSyncService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        // A bearer-authenticated request cannot be a cross-site forgery: the
        // browser never attaches an Authorization header on its own, and the
        // narrow CORS policy refuses the preflight from any other origin. The
        // bearer token is the only credential such a request carries.
        if (!BearerCredentialPolicy.CarriesBearerCredential(
            context.Request.Headers.Authorization))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "The sync request could not be validated.",
                    "legivum.sync.csrf_invalid");
            }
        }

        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }

        ReadingProgressSyncResult result = await service.ApplyAsync(
            actor.AccountId,
            operationId,
            request,
            cancellationToken);
        return result.Status switch
        {
            ReadingProgressSyncStatus.Applied when result.ResultingRevision is long revision =>
                TypedResults.Ok(new ApplyReadingProgressOperationResponse("Applied", revision)),
            ReadingProgressSyncStatus.InvalidOperationId => Problem(
                StatusCodes.Status400BadRequest,
                "The sync operation identifier is invalid.",
                "legivum.sync.invalid_operation_id"),
            ReadingProgressSyncStatus.Invalid => Problem(
                StatusCodes.Status400BadRequest,
                "The sync request is invalid.",
                "legivum.sync.invalid_request"),
            ReadingProgressSyncStatus.NotFound => Problem(
                StatusCodes.Status404NotFound,
                "The sync resource was not found.",
                "legivum.sync.not_found"),
            ReadingProgressSyncStatus.RevisionConflict => Problem(
                StatusCodes.Status409Conflict,
                "The reading revision has changed.",
                "legivum.sync.revision_conflict"),
            ReadingProgressSyncStatus.StateConflict => Problem(
                StatusCodes.Status409Conflict,
                "The reading state does not accept progress.",
                "legivum.sync.state_conflict"),
            ReadingProgressSyncStatus.OperationIdReused => Problem(
                StatusCodes.Status409Conflict,
                "The operation identifier was already used for another request.",
                "legivum.sync.operation_id_reused"),
            _ => throw new InvalidOperationException("The sync result is invalid."),
        };
    }

    private static ProblemHttpResult Problem(int status, string title, string code) =>
        TypedResults.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}

internal sealed class SyncProblemDetails : ProblemDetails
{
    public required string Code { get; init; }
    public required string TraceId { get; init; }
}
