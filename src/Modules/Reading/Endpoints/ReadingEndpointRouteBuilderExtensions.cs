using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Reading.Contracts;
using Legivum.Modules.Reading.Features;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Reading.Endpoints;

public static class ReadingEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapReadingEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/v1/readings", StartReadingAsync)
            .WithName("startReading")
            .WithSummary("Start or record a reading attempt")
            .WithDescription("Starts a personal reading independently of copy ownership.")
            .WithTags("Reading")
            .Produces<ReadingDetailResponse>(StatusCodes.Status201Created)
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapGet("/api/v1/readings", ListReadingsAsync)
            .WithName("listReadings")
            .WithSummary("List personal readings")
            .WithDescription("Returns a bounded activity-ordered page owned by the current account.")
            .WithTags("Reading")
            .Produces<ReadingListResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapGet("/api/v1/readings/{readingId:guid}", GetReadingAsync)
            .WithName("getReading")
            .WithSummary("Get personal reading history")
            .WithTags("Reading")
            .Produces<ReadingDetailResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapGet("/api/v1/reading-states", GetReadingStatesAsync)
            .WithName("getReadingStates")
            .WithSummary("Get personal reading states for works")
            .WithDescription("Returns personal state for at most 50 comma-separated work IDs.")
            .WithTags("Reading")
            .Produces<ReadingStateListResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapPut("/api/v1/reading-attempts/{attemptId:guid}/status", ChangeStatusAsync)
            .WithName("changeReadingStatus")
            .WithSummary("Change a reading attempt status")
            .WithTags("Reading")
            .Produces<ReadingAttemptResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapPost("/api/v1/reading-attempts/{attemptId:guid}/progress", AppendProgressAsync)
            .WithName("appendReadingProgress")
            .WithSummary("Append a reading progress observation")
            .WithTags("Reading")
            .Produces<ReadingAttemptResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        return endpoints;
    }

    private static async Task<IResult> StartReadingAsync(
        StartReadingRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await GetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        if (actor is null)
        {
            return AuthenticationOrCsrfProblem(context);
        }

        ReadingResult result = await service.StartAsync(
            actor.AccountId,
            request,
            cancellationToken);
        return result.Status switch
        {
            ReadingResultStatus.Created => Results.Json(
                result.Detail,
                statusCode: StatusCodes.Status201Created),
            ReadingResultStatus.Invalid => InvalidProblem(),
            ReadingResultStatus.NotFound => NotFoundProblem(),
            ReadingResultStatus.StateConflict => ConflictProblem("state_conflict"),
            _ => throw new InvalidOperationException("The reading start result is invalid."),
        };
    }

    private static async Task<IResult> ListReadingsAsync(
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        int limit = 20,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }
        ReadingResult result = await service.ListAsync(
            actor.AccountId,
            limit,
            cursor,
            cancellationToken);
        return result.Status == ReadingResultStatus.Listed
            ? TypedResults.Ok(result.List)
            : InvalidProblem();
    }

    private static async Task<IResult> GetReadingAsync(
        Guid readingId,
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }
        ReadingResult result = await service.GetAsync(
            actor.AccountId,
            readingId,
            cancellationToken);
        return result.Status == ReadingResultStatus.Found
            ? TypedResults.Ok(result.Detail)
            : NotFoundProblem();
    }

    private static async Task<IResult> GetReadingStatesAsync(
        string? workIds,
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }
        ReadingResult result = await service.GetStatesAsync(
            actor.AccountId,
            workIds,
            cancellationToken);
        return result.Status == ReadingResultStatus.Listed
            ? TypedResults.Ok(result.States)
            : InvalidProblem();
    }

    private static async Task<IResult> ChangeStatusAsync(
        Guid attemptId,
        ChangeReadingStatusRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await GetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        if (actor is null)
        {
            return AuthenticationOrCsrfProblem(context);
        }
        return MapMutation(await service.ChangeStatusAsync(
            actor.AccountId,
            attemptId,
            request,
            cancellationToken));
    }

    private static async Task<IResult> AppendProgressAsync(
        Guid attemptId,
        AppendReadingProgressRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await GetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        if (actor is null)
        {
            return AuthenticationOrCsrfProblem(context);
        }
        return MapMutation(await service.AppendProgressAsync(
            actor.AccountId,
            attemptId,
            request,
            cancellationToken));
    }

    private static IResult MapMutation(ReadingResult result) =>
        result.Status switch
        {
            ReadingResultStatus.Updated => TypedResults.Ok(result.Attempt),
            ReadingResultStatus.Invalid => InvalidProblem(),
            ReadingResultStatus.NotFound => NotFoundProblem(),
            ReadingResultStatus.RevisionConflict => ConflictProblem("revision_conflict"),
            ReadingResultStatus.StateConflict => ConflictProblem("state_conflict"),
            _ => throw new InvalidOperationException("The reading mutation result is invalid."),
        };

    private static async Task<AuthenticatedRequestActor?> GetMutationActorAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return null;
        }

        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        }
        return actor;
    }

    private static ProblemHttpResult AuthenticationOrCsrfProblem(HttpContext context) =>
        context.Response.StatusCode == StatusCodes.Status401Unauthorized
            ? UnauthorizedProblem()
            : Problem(
                StatusCodes.Status400BadRequest,
                "The request could not be validated.",
                "legivum.reading.csrf_invalid");

    private static ProblemHttpResult UnauthorizedProblem() =>
        Problem(
            StatusCodes.Status401Unauthorized,
            "Authentication is required.",
            "legivum.identity.unauthorized");

    private static ProblemHttpResult InvalidProblem() =>
        Problem(
            StatusCodes.Status400BadRequest,
            "The reading request is invalid.",
            "legivum.reading.invalid_request");

    private static ProblemHttpResult NotFoundProblem() =>
        Problem(
            StatusCodes.Status404NotFound,
            "The reading resource was not found.",
            "legivum.reading.not_found");

    private static ProblemHttpResult ConflictProblem(string suffix) =>
        Problem(
            StatusCodes.Status409Conflict,
            "The reading request conflicts with the current state.",
            $"legivum.reading.{suffix}");

    private static ProblemHttpResult Problem(int status, string title, string code) =>
        TypedResults.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}

internal sealed class ReadingProblemDetails : ProblemDetails
{
    public required string Code { get; init; }
    public required string TraceId { get; init; }
}
