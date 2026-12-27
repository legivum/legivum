using System.ComponentModel.DataAnnotations;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Features.Goals;
using Legivum.Modules.Planning.Features.ToRead;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Planning.Endpoints;

public static class PlanningEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapPlanningEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/to-read", ReadListAsync)
            .WithName("getToReadList")
            .WithSummary("Get the personal list of books to read")
            .WithDescription("Returns every listed book in the reader's own order, at most 300.")
            .WithTags("Planning")
            .Produces<ToReadListResponse>()
            .Produces<PlanningProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapGet("/api/v1/to-read/works", ReadWorksAsync)
            .WithName("getToReadWorks")
            .WithSummary("Get which works are on the list")
            .WithDescription("Also names the entries that finishing a reading recently took off, so that can be undone.")
            .WithTags("Planning")
            .Produces<ToReadWorksResponse>()
            .Produces<PlanningProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        Describe(endpoints.MapPost("/api/v1/to-read/entries", AddAsync), "addToReadEntry", "Add a book to the list")
            .WithDescription("Adds it at the end. A work that is already listed is returned as it is.")
            .Produces<ToReadChangeResponse>(StatusCodes.Status201Created);
        Describe(endpoints.MapPut("/api/v1/to-read/entries/{entryId:guid}/note", ChangeNoteAsync), "changeToReadNote", "Change the note of a listed book");
        Describe(endpoints.MapPut("/api/v1/to-read/entries/{entryId:guid}/position", MoveAsync), "moveToReadEntry", "Move a listed book");
        Describe(endpoints.MapPut("/api/v1/to-read/entries/{entryId:guid}/book", ConnectAsync), "connectToReadEntry", "Connect a wanted book to one Legivum knows");
        Describe(endpoints.MapPost("/api/v1/to-read/entries/{entryId:guid}/decline-match", DeclineMatchAsync), "declineToReadMatch", "Stop suggesting a work for a wanted book");
        Describe(endpoints.MapPost("/api/v1/to-read/entries/{entryId:guid}/remove", RemoveAsync), "removeToReadEntry", "Take a book off the list");
        Describe(endpoints.MapPost("/api/v1/to-read/entries/{entryId:guid}/restore", RestoreAsync), "restoreToReadEntry", "Put a book back where it was on the list")
            .WithDescription("Undoes a removal or a finished reading for 30 days.");
        endpoints.MapGet("/api/v1/reading-goals/{year:int}", ReadGoalAsync)
            .WithName("getYearlyReadingGoal")
            .WithSummary("Get the reading goal of a year")
            .WithDescription("Returns the readings finished in that year, and the number of books the reader wants to finish when a goal is set.")
            .WithTags("Planning")
            .Produces<YearlyGoalResponse>()
            .Produces<PlanningProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<PlanningProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapPut("/api/v1/reading-goals/{year:int}", SetGoalAsync)
            .WithName("setYearlyReadingGoal")
            .WithSummary("Set the reading goal of a year")
            .WithDescription("Sets how many books the reader wants to finish, up to the coming year. A new goal replaces the old one.")
            .WithTags("Planning")
            .Produces<YearlyGoalResponse>()
            .Produces<PlanningProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<PlanningProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<PlanningProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapDelete("/api/v1/reading-goals/{year:int}", RemoveGoalAsync)
            .WithName("removeYearlyReadingGoal")
            .WithSummary("Remove the reading goal of a year")
            .WithDescription("Changes no reading. Succeeds when there is no goal.")
            .WithTags("Planning")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<PlanningProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<PlanningProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<PlanningProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        return endpoints;
    }

    private static RouteHandlerBuilder Describe(
        RouteHandlerBuilder builder,
        string name,
        string summary) =>
        builder
            .WithName(name)
            .WithSummary(summary)
            .WithTags("Planning")
            .Produces<ToReadChangeResponse>()
            .Produces<PlanningProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<PlanningProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<PlanningProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<PlanningProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");

    private static async Task<IResult> ReadListAsync(
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ToReadService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        return actor is null
            ? UnauthorizedProblem()
            : TypedResults.Ok(await service.ReadAsync(actor.AccountId, cancellationToken));
    }

    private static async Task<IResult> ReadWorksAsync(
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ToReadService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        return actor is null
            ? UnauthorizedProblem()
            : TypedResults.Ok(await service.ReadWorksAsync(actor.AccountId, cancellationToken));
    }

    private static Task<IResult> AddAsync(
        AddToReadEntryRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required] string? idempotencyKey,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ToReadService service,
        CancellationToken cancellationToken) =>
        RunAsync(
            context,
            antiforgery,
            actorAccessor,
            async accountId => TryReadRequestId(context, idempotencyKey, out Guid requestId)
                ? await service.AddAsync(accountId, requestId, request, cancellationToken)
                : ToReadStatus.Invalid,
            cancellationToken);

    private static Task<IResult> ChangeNoteAsync(
        Guid entryId,
        ChangeToReadNoteRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ToReadService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.ChangeNoteAsync(accountId, entryId, request, cancellationToken),
            cancellationToken);

    private static Task<IResult> MoveAsync(
        Guid entryId,
        MoveToReadEntryRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ToReadService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.MoveAsync(accountId, entryId, request, cancellationToken),
            cancellationToken);

    private static Task<IResult> ConnectAsync(
        Guid entryId,
        ConnectToReadEntryRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ToReadService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.ConnectAsync(accountId, entryId, request, cancellationToken),
            cancellationToken);

    private static Task<IResult> DeclineMatchAsync(
        Guid entryId,
        DeclineToReadMatchRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ToReadService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.DeclineMatchAsync(accountId, entryId, request, cancellationToken),
            cancellationToken);

    private static Task<IResult> RemoveAsync(
        Guid entryId,
        RemoveToReadEntryRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ToReadService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.RemoveAsync(accountId, entryId, request, cancellationToken),
            cancellationToken);

    private static Task<IResult> RestoreAsync(
        Guid entryId,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ToReadService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.PutBackAsync(accountId, entryId, cancellationToken),
            cancellationToken);

    private static async Task<IResult> ReadGoalAsync(
        int year,
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        YearlyGoalService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        return actor is null
            ? UnauthorizedProblem()
            : MapGoal(await service.ReadAsync(actor.AccountId, year, cancellationToken));
    }

    private static Task<IResult> SetGoalAsync(
        int year,
        SetYearlyGoalRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        YearlyGoalService service,
        CancellationToken cancellationToken) =>
        AuthorizeChangeAsync(
            context,
            antiforgery,
            actorAccessor,
            async accountId => MapGoal(await service.SetAsync(accountId, year, request, cancellationToken)),
            cancellationToken);

    private static Task<IResult> RemoveGoalAsync(
        int year,
        long expectedRevision,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        YearlyGoalService service,
        CancellationToken cancellationToken) =>
        AuthorizeChangeAsync(
            context,
            antiforgery,
            actorAccessor,
            async accountId => MapGoal(await service.RemoveAsync(accountId, year, expectedRevision, cancellationToken)),
            cancellationToken);

    private static IResult MapGoal(YearlyGoalResult result) =>
        result.Status switch
        {
            YearlyGoalStatus.Found => TypedResults.Ok(result.Goal),
            YearlyGoalStatus.Removed => TypedResults.NoContent(),
            YearlyGoalStatus.Invalid => Problem(
                StatusCodes.Status400BadRequest,
                "The goal request is invalid.",
                "legivum.planning.invalid_request"),
            YearlyGoalStatus.RevisionConflict => ConflictProblem("revision_conflict"),
            _ => throw new InvalidOperationException("The goal result is invalid."),
        };

    private static Task<IResult> RunAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        Func<Guid, Task<ToReadResult>> change,
        CancellationToken cancellationToken) =>
        AuthorizeChangeAsync(
            context,
            antiforgery,
            actorAccessor,
            async accountId => MapChange(await change(accountId)),
            cancellationToken);

    private static async Task<IResult> AuthorizeChangeAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        Func<Guid, Task<IResult>> change,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        // A bearer-authenticated request cannot be a cross-site forgery: the
        // browser never attaches an Authorization header on its own.
        if (!BearerCredentialPolicy.CarriesBearerCredential(context.Request.Headers.Authorization))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "The request could not be validated.",
                    "legivum.planning.csrf_invalid");
            }
        }

        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        return actor is null ? UnauthorizedProblem() : await change(actor.AccountId);
    }

    private static IResult MapChange(ToReadResult result) =>
        result.Status switch
        {
            ToReadStatus.Ok => TypedResults.Ok(result.Change),
            ToReadStatus.Created => Results.Json(result.Change, statusCode: StatusCodes.Status201Created),
            ToReadStatus.Invalid => Problem(
                StatusCodes.Status400BadRequest,
                "The list request is invalid.",
                "legivum.planning.invalid_request"),
            ToReadStatus.NotFound => Problem(
                StatusCodes.Status404NotFound,
                "The list entry or book was not found.",
                "legivum.planning.not_found"),
            ToReadStatus.RevisionConflict => ConflictProblem("revision_conflict"),
            ToReadStatus.StateConflict => ConflictProblem("state_conflict"),
            ToReadStatus.AlreadyListed => ConflictProblem("already_listed"),
            ToReadStatus.ListFull => ConflictProblem("list_full"),
            ToReadStatus.IdempotencyConflict => ConflictProblem("idempotency_conflict"),
            _ => throw new InvalidOperationException("The list change result is invalid."),
        };

    private static bool TryReadRequestId(
        HttpContext context,
        string? boundValue,
        out Guid requestId)
    {
        requestId = Guid.Empty;
        Microsoft.Extensions.Primitives.StringValues values = context.Request.Headers["Idempotency-Key"];
        return boundValue is not null &&
            values.Count == 1 &&
            Guid.TryParseExact(values[0], "D", out requestId) &&
            requestId != Guid.Empty;
    }

    private static ProblemHttpResult UnauthorizedProblem() =>
        Problem(
            StatusCodes.Status401Unauthorized,
            "Authentication is required.",
            "legivum.identity.unauthorized");

    private static ProblemHttpResult ConflictProblem(string suffix) =>
        Problem(
            StatusCodes.Status409Conflict,
            "The list request conflicts with the current state.",
            $"legivum.planning.{suffix}");

    private static ProblemHttpResult Problem(int status, string title, string code) =>
        TypedResults.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}

internal sealed class PlanningProblemDetails : ProblemDetails
{
    public required string Code { get; init; }
    public required string TraceId { get; init; }
}
