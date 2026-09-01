using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Sync.Contracts;
using Legivum.Modules.Sync.Features;
using Legivum.Modules.Sync.Features.LibraryPull;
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
        endpoints.MapGet("/api/v1/sync/libraries", PullLibrariesAsync)
            .WithName("pullSyncLibraries")
            .WithSummary("Pull accessible library changes")
            .WithDescription(
                "Returns a bounded library baseline followed by mandatory incremental catch-up pages using an opaque account-bound cursor.")
            .WithTags("Sync")
            .Produces<PullLibrariesResponse>()
            .Produces<SyncProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<SyncProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<SyncProblemDetails>(StatusCodes.Status410Gone, "application/problem+json");
        return endpoints;
    }

    private static async Task<IResult> PullLibrariesAsync(
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        LibraryPullService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }

        int pageSize = limit ?? 100;
        if (pageSize is < 1 or > 500)
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The library sync page size is invalid.",
                "legivum.sync.limit_invalid");
        }

        LibraryPullResult result = await service.PullAsync(
            actor.AccountId,
            pageSize,
            cursor,
            cancellationToken);
        return result.Status switch
        {
            LibraryPullStatus.Succeeded => TypedResults.Ok(ToResponse(result)),
            LibraryPullStatus.Invalid => Problem(
                StatusCodes.Status400BadRequest,
                "The library sync cursor is invalid.",
                "legivum.sync.cursor_invalid"),
            LibraryPullStatus.Stale => Problem(
                StatusCodes.Status410Gone,
                "The library sync cursor is stale; a full resynchronization is required.",
                "legivum.sync.cursor_stale"),
            _ => throw new InvalidOperationException("The library pull result is invalid."),
        };
    }

    private static PullLibrariesResponse ToResponse(LibraryPullResult result)
    {
        if (result.Phase is not LibraryPullCursorPhase phase ||
            result.NextCursor is not { } nextCursor)
        {
            throw new InvalidOperationException("A successful library pull result is incomplete.");
        }

        PulledLibraryResponse[] libraries = [.. result.BaselineItems.Select(ToResponse)];
        PulledLibraryChangeResponse[] changes =
        [
            .. result.Changes.Select(change => new PulledLibraryChangeResponse(
                change.LibraryId,
                change.Version,
                change.Kind.ToString(),
                change.OccurredAt,
                change.RemovedExpiresAt,
                change.Projection is null ? null : ToResponse(change.Projection))),
        ];
        return new PullLibrariesResponse(
            phase.ToString(),
            libraries,
            changes,
            nextCursor,
            result.OfflineAccessExpiresAtUtc);
    }

    private static PulledLibraryResponse ToResponse(LibraryPullProjection projection) =>
        new(
            projection.LibraryId,
            projection.Name,
            projection.Description,
            projection.IsVisibleOnProfile,
            projection.Role,
            projection.CreatedAt,
            projection.JoinedAt,
            projection.SyncVersion);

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
