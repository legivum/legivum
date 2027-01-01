using Legivum.BuildingBlocks.Security;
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
            .Produces<ReadingDetailResponse>()
            .Produces<ReadingDetailResponse>(StatusCodes.Status201Created)
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapGet("/api/v1/readings", ListReadingsAsync)
            .WithName("listReadings")
            .WithSummary("List personal readings")
            .WithDescription("Returns a bounded page owned by the current account: readings in progress first, then the others, each by latest activity.")
            .WithTags("Reading")
            .Produces<ReadingListResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapGet("/api/v1/reading-export", ExportReadingsAsync)
            .WithName("exportReadings")
            .WithSummary("Read all personal readings for a file")
            .WithDescription("Returns every reading of the current account with its dates, latest progress and rating in pages.")
            .WithTags("Reading")
            .Produces<AccountReadingPage>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapGet("/api/v1/readings/{readingId:guid}", GetReadingAsync)
            .WithName("getReading")
            .WithSummary("Get personal reading history")
            .WithTags("Reading")
            .Produces<ReadingDetailResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapPut("/api/v1/readings/{readingId:guid}/times", SetReadingTimesAsync)
            .WithName("setReadingTimes")
            .WithSummary("Give a copied reading its original times")
            .WithDescription("For a reading that was recorded elsewhere first, such as on a phone without a server: when it was begun and last changed there. A time in the future counts as now.")
            .WithTags("Reading")
            .Produces<ReadingDetailResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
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
        endpoints.MapPut("/api/v1/work-ratings/{workId:guid}", SetWorkRatingAsync)
            .WithName("setWorkRating")
            .WithSummary("Rate a work")
            .WithDescription("Sets the account's own rating, from a quarter star to five stars in quarters. A new rating replaces the old one.")
            .WithTags("Reading")
            .Produces<WorkRatingResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapDelete("/api/v1/work-ratings/{workId:guid}", RemoveWorkRatingAsync)
            .WithName("removeWorkRating")
            .WithSummary("Remove the rating of a work")
            .WithDescription("Removes the account's own rating. Succeeds when there is none.")
            .WithTags("Reading")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapGet("/api/v1/works/{workId:guid}/reading-notes", ListBookNotesAsync)
            .WithName("listBookNotes")
            .WithSummary("List personal notes on a work")
            .WithDescription("Returns the account's own notes on one work by page; notes without a page come last.")
            .WithTags("Reading")
            .Produces<BookNotesResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapGet("/api/v1/reading-notes", ListReadingNotesAsync)
            .WithName("listReadingNotes")
            .WithSummary("List personal reading notes")
            .WithDescription("Returns a bounded newest-first page of the account's own notes. Every word of the query has to be in the quote or the text.")
            .WithTags("Reading")
            .Produces<ReadingNoteListResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapPut("/api/v1/reading-notes/{noteId:guid}", SetReadingNoteAsync)
            .WithName("setReadingNote")
            .WithSummary("Write or change a reading note")
            .WithDescription("Creates the note under the client's ID, or replaces what it says when the expected revision matches.")
            .WithTags("Reading")
            .Produces<ReadingNoteResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapDelete("/api/v1/reading-notes/{noteId:guid}", RemoveReadingNoteAsync)
            .WithName("removeReadingNote")
            .WithSummary("Remove a reading note")
            .WithDescription("Removes the account's own note for good. Succeeds when there is none.")
            .WithTags("Reading")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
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
        MapAttemptMutation<CorrectReadingHistoryRequest>(endpoints, "/api/v1/reading-attempts/{attemptId:guid}/history", "correctReadingHistory", "Correct reading history", CorrectHistoryAsync);
        MapAttemptMutation<ReadingAttemptRevisionRequest>(endpoints, "/api/v1/reading-attempts/{attemptId:guid}/reopen", "reopenReadingAttempt", "Reopen reading history", ReopenAsync);
        MapAttemptMutation<ReadingAttemptRevisionRequest>(endpoints, "/api/v1/reading-attempts/{attemptId:guid}/trash", "trashReadingAttempt", "Move reading history to trash", MoveToTrashAsync);
        MapAttemptMutation<ReadingAttemptRevisionRequest>(endpoints, "/api/v1/reading-attempts/{attemptId:guid}/restore", "restoreReadingAttempt", "Restore reading history", RestoreAsync);
        endpoints.MapPost("/api/v1/reading-sessions", StartReadingSessionAsync)
            .WithName("startReadingSession")
            .WithSummary("Start the personal reading timer")
            .WithDescription("Starts one server-timed session or returns the already active session.")
            .WithTags("Reading")
            .Produces<ReadingSessionResponse>(StatusCodes.Status200OK)
            .Produces<ReadingSessionResponse>(StatusCodes.Status201Created)
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapGet("/api/v1/reading-sessions", ListReadingSessionsAsync)
            .WithName("listReadingSessions")
            .WithSummary("Get the active timer and recent personal sessions")
            .WithTags("Reading")
            .Produces<ReadingSessionListResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapPost("/api/v1/reading-sessions/{sessionId:guid}/stop", StopReadingSessionAsync)
            .WithName("stopReadingSession")
            .WithSummary("Stop the personal reading timer")
            .WithTags("Reading")
            .Produces<ReadingSessionResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapPost("/api/v1/reading-sessions/completed", RecordReadingSessionAsync)
            .WithName("recordReadingSession")
            .WithSummary("Record a past reading session")
            .WithDescription("Adds a completed session. The client-generated ID makes the request safe to repeat.")
            .WithTags("Reading")
            .Produces<ReadingSessionResponse>(StatusCodes.Status200OK)
            .Produces<ReadingSessionResponse>(StatusCodes.Status201Created)
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        MapSessionMutation<CorrectReadingSessionRequest>(endpoints, HttpMethods.Put, "/api/v1/reading-sessions/{sessionId:guid}", "correctReadingSession", "Correct a completed reading session", (service, accountId, sessionId, request, token) => service.CorrectAsync(accountId, sessionId, request, token));
        MapSessionMutation<ReadingSessionRevisionRequest>(endpoints, HttpMethods.Post, "/api/v1/reading-sessions/{sessionId:guid}/trash", "trashReadingSession", "Move a reading session to trash", (service, accountId, sessionId, request, token) => service.MoveToTrashAsync(accountId, sessionId, request, token));
        MapSessionMutation<ReadingSessionRevisionRequest>(endpoints, HttpMethods.Post, "/api/v1/reading-sessions/{sessionId:guid}/restore", "restoreReadingSession", "Restore a reading session from trash", (service, accountId, sessionId, request, token) => service.RestoreAsync(accountId, sessionId, request, token));
        return endpoints;
    }

    private static void MapSessionMutation<TRequest>(
        IEndpointRouteBuilder endpoints,
        string method,
        string pattern,
        string name,
        string summary,
        Func<ReadingSessionService, Guid, Guid, TRequest, CancellationToken, Task<ReadingSessionResult>> mutation)
    {
        endpoints.MapMethods(
                pattern,
                [method],
                async (
                    Guid sessionId,
                    TRequest request,
                    HttpContext context,
                    IAntiforgery antiforgery,
                    IAuthenticatedRequestActorAccessor actorAccessor,
                    ReadingSessionService service,
                    CancellationToken cancellationToken) =>
                {
                    AuthenticatedRequestActor? actor = await GetMutationActorAsync(
                        context,
                        antiforgery,
                        actorAccessor,
                        cancellationToken);
                    return actor is null
                        ? AuthenticationOrCsrfProblem(context)
                        : MapSessionChange(await mutation(
                            service,
                            actor.AccountId,
                            sessionId,
                            request,
                            cancellationToken));
                })
            .WithName(name)
            .WithSummary(summary)
            .WithTags("Reading")
            .Produces<ReadingSessionResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
    }

    private static void MapAttemptMutation<TRequest>(
        IEndpointRouteBuilder endpoints,
        string pattern,
        string name,
        string summary,
        Func<Guid, TRequest, HttpContext, IAntiforgery, IAuthenticatedRequestActorAccessor, ReadingService, CancellationToken, Task<IResult>> handler)
    {
        endpoints.MapPost(pattern, handler)
            .WithName(name)
            .WithSummary(summary)
            .WithTags("Reading")
            .Produces<ReadingAttemptResponse>()
            .Produces<ReadingProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<ReadingProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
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
            ReadingResultStatus.Existing => TypedResults.Ok(result.Detail),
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

    private static async Task<IResult> ExportReadingsAsync(
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        IAccountReadingReader reader,
        int limit = 50,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }
        AccountReadingPage? page = await reader.ListAllAsync(
            actor.AccountId, limit, cursor, cancellationToken);
        return page is null ? InvalidProblem() : TypedResults.Ok(page);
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

    private static async Task<IResult> SetReadingTimesAsync(
        Guid readingId,
        SetReadingTimesRequest request,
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
        ReadingResult result = await service.SetTimesAsync(
            actor.AccountId,
            readingId,
            request,
            cancellationToken);
        return result.Status switch
        {
            ReadingResultStatus.Found => TypedResults.Ok(result.Detail),
            ReadingResultStatus.Invalid => InvalidProblem(),
            _ => NotFoundProblem(),
        };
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

    private static async Task<IResult> SetWorkRatingAsync(
        Guid workId,
        SetWorkRatingRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        WorkRatingService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await GetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        return actor is null
            ? AuthenticationOrCsrfProblem(context)
            : MapRating(await service.SetAsync(
                actor.AccountId,
                workId,
                request,
                cancellationToken));
    }

    private static async Task<IResult> RemoveWorkRatingAsync(
        Guid workId,
        long expectedRevision,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        WorkRatingService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await GetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        return actor is null
            ? AuthenticationOrCsrfProblem(context)
            : MapRating(await service.RemoveAsync(
                actor.AccountId,
                workId,
                expectedRevision,
                cancellationToken));
    }

    private static IResult MapRating(WorkRatingResult result) =>
        result.Status switch
        {
            WorkRatingResultStatus.Saved => TypedResults.Ok(result.Rating),
            WorkRatingResultStatus.Removed => TypedResults.NoContent(),
            WorkRatingResultStatus.Invalid => InvalidProblem(),
            WorkRatingResultStatus.NotFound => NotFoundProblem(),
            WorkRatingResultStatus.RevisionConflict => ConflictProblem("revision_conflict"),
            _ => throw new InvalidOperationException("The rating result is invalid."),
        };

    private static async Task<IResult> ListBookNotesAsync(
        Guid workId,
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingNoteService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        return actor is null
            ? UnauthorizedProblem()
            : TypedResults.Ok(await service.ListForWorkAsync(actor.AccountId, workId, cancellationToken));
    }

    private static async Task<IResult> ListReadingNotesAsync(
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingNoteService service,
        int limit = 20,
        string? cursor = null,
        string? query = null,
        CancellationToken cancellationToken = default)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        return actor is null
            ? UnauthorizedProblem()
            : MapNote(await service.ListAsync(actor.AccountId, limit, cursor, query, workId: null, cancellationToken));
    }

    private static async Task<IResult> SetReadingNoteAsync(
        Guid noteId,
        SetReadingNoteRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingNoteService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await GetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        return actor is null
            ? AuthenticationOrCsrfProblem(context)
            : MapNote(await service.SetAsync(actor.AccountId, noteId, request, cancellationToken));
    }

    private static async Task<IResult> RemoveReadingNoteAsync(
        Guid noteId,
        long expectedRevision,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingNoteService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await GetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        return actor is null
            ? AuthenticationOrCsrfProblem(context)
            : MapNote(await service.RemoveAsync(actor.AccountId, noteId, expectedRevision, cancellationToken));
    }

    private static IResult MapNote(ReadingNoteResult result) =>
        result.Status switch
        {
            ReadingNoteResultStatus.Saved => TypedResults.Ok(result.Note),
            ReadingNoteResultStatus.Listed => TypedResults.Ok(result.List),
            ReadingNoteResultStatus.Removed => TypedResults.NoContent(),
            ReadingNoteResultStatus.Invalid => InvalidProblem(),
            ReadingNoteResultStatus.NotFound => NotFoundProblem(),
            ReadingNoteResultStatus.RevisionConflict => ConflictProblem("revision_conflict"),
            ReadingNoteResultStatus.LimitReached => ConflictProblem("note_limit_reached"),
            _ => throw new InvalidOperationException("The note result is invalid."),
        };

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

    private static Task<IResult> CorrectHistoryAsync(
        Guid attemptId,
        CorrectReadingHistoryRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        CancellationToken cancellationToken) =>
        RunAttemptMutationAsync(context, antiforgery, actorAccessor,
            accountId => service.CorrectHistoryAsync(accountId, attemptId, request, cancellationToken),
            cancellationToken);

    private static Task<IResult> ReopenAsync(
        Guid attemptId,
        ReadingAttemptRevisionRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        CancellationToken cancellationToken) =>
        RunAttemptMutationAsync(context, antiforgery, actorAccessor,
            accountId => service.ReopenAsync(accountId, attemptId, request, cancellationToken),
            cancellationToken);

    private static Task<IResult> MoveToTrashAsync(
        Guid attemptId,
        ReadingAttemptRevisionRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        CancellationToken cancellationToken) =>
        RunAttemptMutationAsync(context, antiforgery, actorAccessor,
            accountId => service.MoveToTrashAsync(accountId, attemptId, request, cancellationToken),
            cancellationToken);

    private static Task<IResult> RestoreAsync(
        Guid attemptId,
        ReadingAttemptRevisionRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingService service,
        CancellationToken cancellationToken) =>
        RunAttemptMutationAsync(context, antiforgery, actorAccessor,
            accountId => service.RestoreAsync(accountId, attemptId, request, cancellationToken),
            cancellationToken);

    private static async Task<IResult> RunAttemptMutationAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        Func<Guid, Task<ReadingResult>> mutation,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await GetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        return actor is null
            ? AuthenticationOrCsrfProblem(context)
            : MapMutation(await mutation(actor.AccountId));
    }

    private static async Task<IResult> StartReadingSessionAsync(
        StartReadingSessionRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingSessionService service,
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
        ReadingSessionResult result = await service.StartAsync(
            actor.AccountId,
            request,
            cancellationToken);
        return result.Status switch
        {
            ReadingSessionResultStatus.Created => Results.Json(
                result.Session,
                statusCode: StatusCodes.Status201Created),
            ReadingSessionResultStatus.Existing => TypedResults.Ok(result.Session),
            ReadingSessionResultStatus.Invalid => InvalidProblem(),
            ReadingSessionResultStatus.NotFound => NotFoundProblem(),
            ReadingSessionResultStatus.Conflict => ConflictProblem("session_conflict"),
            _ => throw new InvalidOperationException("The session start result is invalid."),
        };
    }

    private static async Task<IResult> ListReadingSessionsAsync(
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingSessionService service,
        Guid? readingId = null,
        bool trashed = false,
        string? cursor = null,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }
        ReadingSessionResult result = await service.ListAsync(
            actor.AccountId,
            readingId,
            trashed,
            cursor,
            limit,
            cancellationToken);
        return result.Status switch
        {
            ReadingSessionResultStatus.Listed => TypedResults.Ok(result.List),
            ReadingSessionResultStatus.Invalid => InvalidProblem(),
            ReadingSessionResultStatus.NotFound => NotFoundProblem(),
            _ => throw new InvalidOperationException("The session list result is invalid."),
        };
    }

    private static async Task<IResult> StopReadingSessionAsync(
        Guid sessionId,
        StopReadingSessionRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingSessionService service,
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
        return MapSessionChange(await service.StopAsync(
            actor.AccountId,
            sessionId,
            request,
            cancellationToken));
    }

    private static async Task<IResult> RecordReadingSessionAsync(
        RecordReadingSessionRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        ReadingSessionService service,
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
        ReadingSessionResult result = await service.RecordAsync(
            actor.AccountId,
            request,
            cancellationToken);
        return result.Status switch
        {
            ReadingSessionResultStatus.Created => Results.Json(
                result.Session,
                statusCode: StatusCodes.Status201Created),
            ReadingSessionResultStatus.Existing => TypedResults.Ok(result.Session),
            _ => MapSessionChange(result),
        };
    }

    private static IResult MapSessionChange(ReadingSessionResult result) =>
        result.Status switch
        {
            ReadingSessionResultStatus.Updated => TypedResults.Ok(result.Session),
            ReadingSessionResultStatus.Invalid => InvalidProblem(),
            ReadingSessionResultStatus.NotFound => NotFoundProblem(),
            ReadingSessionResultStatus.Conflict => ConflictProblem("session_conflict"),
            ReadingSessionResultStatus.RevisionConflict => ConflictProblem("revision_conflict"),
            _ => throw new InvalidOperationException("The session change result is invalid."),
        };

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
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return null;
            }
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
