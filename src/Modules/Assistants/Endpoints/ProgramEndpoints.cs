using System.Globalization;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.Assistants.Contracts;
using Legivum.Modules.Assistants.Features;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Reading.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Assistants.Endpoints;

// The part of the API made for a person's own programs and small devices. It
// takes access keys only, names a book by one ID everywhere, and asks for no
// revisions, so that a microcontroller can use it.
public static class ProgramEndpoints
{
    private const string Root = "/api/v1/programs";

    public static IEndpointRouteBuilder MapProgramEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Describe<ProgramBookListResponse>(
            endpoints.MapGet(Root + "/books", ListBooksAsync),
            "listProgramBooks",
            "List or search the books",
            "Books of every library the key's account can open, or of one. query looks at title, author, " +
            "translator and ISBN; sort is newest (default) or title.",
            AccessPermissions.BooksRead);
        Describe<ProgramBookDetailResponse>(
            endpoints.MapGet(Root + "/books/{bookId:guid}", GetBookAsync),
            "getProgramBook",
            "Get a book",
            "The published details of one book.",
            AccessPermissions.BooksRead)
            .Produces<ProgramProblemDetails>(StatusCodes.Status404NotFound, ProgramProblems.ContentType);
        Describe<ProgramReadingListResponse>(
            endpoints.MapGet(Root + "/readings", ListReadingsAsync),
            "listProgramReadings",
            "List the books being read",
            "Books being read now or paused, the latest touched first.",
            AccessPermissions.ReadingRead);
        Describe<ProgramToReadListResponse>(
            endpoints.MapGet(Root + "/to-read", ListToReadAsync),
            "listProgramToRead",
            "List the books to read",
            "The list in the reader's own order, without the notes on it.",
            AccessPermissions.ListsRead);
        Describe<ProgramRunningSessionResponse>(
            endpoints.MapGet(Root + "/session", GetSessionAsync),
            "getProgramSession",
            "Get the session that runs",
            "The reading session whose timer runs now, or null.",
            AccessPermissions.ReadingRead);
        DescribeChange<ProgramSessionChangeResponse>(
            endpoints.MapPost(Root + "/session/start", StartSessionAsync),
            "startProgramSession",
            "Start the timer",
            "Starts a session for a book being read, or for none. One runs at a time: if one runs already, " +
            "nothing starts and the answer shows that one. With a sessionId of the program's own it can be " +
            "repeated; startedAt tells when the reader began if the request comes late.",
            AccessPermissions.SessionsWrite,
            AccessPermissions.ReadingRead);
        DescribeChange<ProgramSessionChangeResponse>(
            endpoints.MapPost(Root + "/session/stop", StopSessionAsync),
            "stopProgramSession",
            "Stop the timer",
            "With a sessionId it stops only that one and can be repeated. endedAt tells when the reader " +
            "stopped if the request comes late.",
            AccessPermissions.SessionsWrite,
            AccessPermissions.ReadingRead);
        DescribeChange<ProgramSessionChangeResponse>(
            endpoints.MapPost(Root + "/sessions", RecordSessionAsync),
            "recordProgramSession",
            "Hand in a session that has ended",
            "Records a session of at most 24 hours that took place without a connection. The program makes the ID, so sending it " +
            "again records nothing new.",
            AccessPermissions.SessionsWrite,
            AccessPermissions.ReadingRead);
        DescribeChange<ProgramProgressChangeResponse>(
            endpoints.MapPost(Root + "/books/{bookId:guid}/progress", RecordProgressAsync),
            "recordProgramProgress",
            "Note the page",
            "Notes the page or the percentage reached in a book being read.",
            AccessPermissions.ReadingWrite,
            AccessPermissions.ReadingRead);
        return endpoints;
    }

    private static RouteHandlerBuilder Describe<TResponse>(
        RouteHandlerBuilder builder,
        string name,
        string summary,
        string description,
        params string[] permissions) =>
        builder
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description)
            .WithTags("Programs")
            .WithMetadata(new AccessKeyOpening(permissions))
            .AddEndpointFilter(RequireKeyAsync)
            .Produces<TResponse>()
            .Produces<ProgramProblemDetails>(StatusCodes.Status400BadRequest, ProgramProblems.ContentType)
            .Produces<ProgramProblemDetails>(StatusCodes.Status401Unauthorized, ProgramProblems.ContentType)
            .Produces<ProgramProblemDetails>(StatusCodes.Status403Forbidden, ProgramProblems.ContentType)
            .Produces<ProgramProblemDetails>(StatusCodes.Status429TooManyRequests, ProgramProblems.ContentType);

    private static RouteHandlerBuilder DescribeChange<TResponse>(
        RouteHandlerBuilder builder,
        string name,
        string summary,
        string description,
        params string[] permissions) =>
        Describe<TResponse>(builder, name, summary, description, permissions)
            .Produces<ProgramProblemDetails>(StatusCodes.Status404NotFound, ProgramProblems.ContentType)
            .Produces<ProgramProblemDetails>(StatusCodes.Status409Conflict, ProgramProblems.ContentType);

    // The app's own sessions have the rest of the API. Without this a request
    // with a cookie would get here with nobody verified.
    private static async ValueTask<object?> RequireKeyAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        if (context.HttpContext.Features.Get<AcceptedAccessKey>() is not null)
        {
            return await next(context);
        }
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        context.HttpContext.Response.Headers.WWWAuthenticate = "Bearer";
        return ProgramProblems.Create(
            StatusCodes.Status401Unauthorized, "An access key is required.", "key_required");
    }

    private static async Task<IResult> ListBooksAsync(
        [FromServices] AssistantRequest caller,
        [FromServices] IAccountBookReader books,
        string? query = null,
        Guid? libraryId = null,
        string? sort = null,
        int limit = 20,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        BookSearchResponse? found = await books.SearchAsync(
            caller.Actor.AccountId,
            new AccountBookQuery(query, libraryId, Sort: sort, Limit: limit, Cursor: cursor),
            cancellationToken);
        return found is null
            ? Invalid("query has 2 to 100 characters, sort is newest or title, limit is 1 to 50, and a cursor works only with what it came from.")
            : TypedResults.Ok(new ProgramBookListResponse(
                [.. found.Items.Select(book => new ProgramBookResponse(
                    book.CopyId,
                    book.Title,
                    book.Subtitle,
                    book.Authors,
                    book.Translators,
                    book.Isbn,
                    book.Format,
                    book.LibraryId))],
                found.NextCursor,
                found.TotalCount));
    }

    private static async Task<IResult> GetBookAsync(
        Guid bookId,
        [FromServices] AssistantRequest caller,
        [FromServices] IAccountBookReader books,
        CancellationToken cancellationToken) =>
        await books.FindAsync(caller.Actor.AccountId, bookId, cancellationToken) is { } copy
            ? TypedResults.Ok(new ProgramBookDetailResponse(
                copy.Id,
                copy.Title,
                copy.Subtitle,
                copy.Authors,
                copy.Translators,
                copy.Isbn,
                copy.Format,
                copy.LibraryId,
                copy.Edition?.Publisher,
                copy.Edition?.PublicationYear,
                copy.Edition?.EditionLanguage,
                copy.Edition?.PageCount,
                copy.Edition?.DurationSeconds,
                copy.State == "Archived"))
            : NoSuchBook();

    private static async Task<IResult> ListReadingsAsync(
        [FromServices] AssistantRequest caller,
        [FromServices] IAccountReadingReader readings,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(new ProgramReadingListResponse(
            [.. (await readings.ListCurrentAsync(caller.Actor.AccountId, cancellationToken)).Select(ToResponse)]));

    private static async Task<IResult> ListToReadAsync(
        [FromServices] AssistantRequest caller,
        [FromServices] IAssistantToReadList list,
        int skip = 0,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        if (skip < 0 || limit is < 1 or > 100)
        {
            return Invalid("skip is 0 or more and limit is 1 to 100.");
        }
        ToReadListResponse found = await list.ReadAsync(caller.Actor.AccountId, cancellationToken);
        bool seesReadings = caller.Actor.Can(AccessPermissions.ReadingRead);
        ProgramToReadEntryResponse[] page =
        [
            .. found.Items.Skip(skip).Take(limit).Select(entry => new ProgramToReadEntryResponse(
                entry.Book?.CopyId,
                entry.Title,
                entry.Author,
                seesReadings ? entry.Reading is not null : null)),
        ];
        int next = skip + page.Length;
        return TypedResults.Ok(new ProgramToReadListResponse(
            found.Items.Count,
            page,
            page.Length > 0 && next < found.Items.Count ? next : null));
    }

    private static async Task<IResult> GetSessionAsync(
        [FromServices] AssistantRequest caller,
        [FromServices] IAssistantReadings changes,
        [FromServices] IAccountReadingReader readings,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(new ProgramRunningSessionResponse(
            await changes.ReadRunningSessionAsync(caller.Actor.AccountId, cancellationToken) is { } running
                ? await ToResponseAsync(running, caller, readings, cancellationToken)
                : null));

    private static async Task<IResult> StartSessionAsync(
        StartProgramSessionRequest request,
        HttpContext context,
        [FromServices] AssistantRequest caller,
        [FromServices] IAssistantReadings changes,
        [FromServices] IAccountReadingReader readings,
        [FromServices] IAccountBookReader books,
        [FromServices] ChangeAllowance allowance,
        CancellationToken cancellationToken)
    {
        AssistantBook? book = null;
        if (request.BookId is Guid bookId && (book = await FindAsync(bookId, caller, books, cancellationToken)) is null)
        {
            return NoSuchBook();
        }
        return TakeRoom(context, caller, allowance, ChangeKind.Timer) ??
            await AnswerAsync(
                await changes.StartSessionAsync(
                    caller.Actor,
                    book,
                    request.SessionId,
                    request.StartedAt,
                    cancellationToken),
                caller,
                readings,
                cancellationToken);
    }

    private static async Task<IResult> StopSessionAsync(
        StopProgramSessionRequest request,
        HttpContext context,
        [FromServices] AssistantRequest caller,
        [FromServices] IAssistantReadings changes,
        [FromServices] IAccountReadingReader readings,
        [FromServices] ChangeAllowance allowance,
        CancellationToken cancellationToken)
    {
        if (TakeRoom(context, caller, allowance, ChangeKind.Timer) is { } refused)
        {
            return refused;
        }
        AssistantSessionAnswer answer = await changes.StopSessionAsync(
            caller.Actor,
            request.SessionId,
            request.EndedAt,
            cancellationToken);
        return answer.Outcome == AssistantReadingOutcome.NotOpen
            ? Conflict("No such timer runs.", "no_session")
            : await AnswerAsync(answer, caller, readings, cancellationToken);
    }

    private static async Task<IResult> RecordSessionAsync(
        RecordProgramSessionRequest request,
        HttpContext context,
        [FromServices] AssistantRequest caller,
        [FromServices] IAssistantReadings changes,
        [FromServices] IAccountReadingReader readings,
        [FromServices] IAccountBookReader books,
        [FromServices] ChangeAllowance allowance,
        CancellationToken cancellationToken)
    {
        AssistantBook? book = null;
        if (request.BookId is Guid bookId && (book = await FindAsync(bookId, caller, books, cancellationToken)) is null)
        {
            return NoSuchBook();
        }
        return TakeRoom(context, caller, allowance, ChangeKind.Timer) ??
            await AnswerAsync(
                await changes.RecordSessionAsync(
                    caller.Actor,
                    request.SessionId,
                    book,
                    request.StartedAt,
                    request.EndedAt,
                    cancellationToken),
                caller,
                readings,
                cancellationToken);
    }

    private static async Task<IResult> RecordProgressAsync(
        Guid bookId,
        RecordProgramProgressRequest request,
        HttpContext context,
        [FromServices] AssistantRequest caller,
        [FromServices] IAssistantReadings changes,
        [FromServices] IAccountReadingReader readings,
        [FromServices] IAccountBookReader books,
        [FromServices] ChangeAllowance allowance,
        CancellationToken cancellationToken)
    {
        if (request.Page is null == request.Percent is null)
        {
            return Invalid("Give either page or percent.");
        }
        if (request.Page is < 1 or > 10_000_000 || request.Percent is < 0 or > 100)
        {
            return Invalid("page is 1 or more and percent is 0 to 100.");
        }
        if (await FindAsync(bookId, caller, books, cancellationToken) is not { } book)
        {
            return NoSuchBook();
        }
        if (TakeRoom(context, caller, allowance, ChangeKind.Readings) is { } refused)
        {
            return refused;
        }

        string unit = request.Page is null ? "Percent" : "Page";
        decimal value = request.Page ?? request.Percent!.Value;
        AccountReading? before = await FindOpenAsync(caller, book, readings, cancellationToken);
        // A request repeated after a lost answer notes nothing new.
        bool same = before?.LatestProgress is { } latest && latest.Unit == unit && latest.Value == value;
        AssistantReadingOutcome outcome = same
            ? AssistantReadingOutcome.Unchanged
            : await changes.RecordProgressAsync(caller.Actor, book, unit, value, cancellationToken);
        if (outcome is not (AssistantReadingOutcome.Done or AssistantReadingOutcome.Unchanged))
        {
            return Refused(outcome);
        }
        return await FindOpenAsync(caller, book, readings, cancellationToken) is { } after
            ? TypedResults.Ok(new ProgramProgressChangeResponse(!same, ToResponse(after)))
            : Refused(AssistantReadingOutcome.NotOpen);
    }

    private static async Task<AssistantBook?> FindAsync(
        Guid bookId,
        AssistantRequest caller,
        IAccountBookReader books,
        CancellationToken cancellationToken) =>
        await books.FindAsync(caller.Actor.AccountId, bookId, cancellationToken) is { } copy
            ? new AssistantBook(copy.Id, copy.CatalogEntryId)
            : null;

    private static async Task<AccountReading?> FindOpenAsync(
        AssistantRequest caller,
        AssistantBook book,
        IAccountReadingReader readings,
        CancellationToken cancellationToken) =>
        (await readings.ReadBookAsync(caller.Actor.AccountId, book.CatalogEntryId, cancellationToken))
            .Readings.FirstOrDefault(reading => reading.Status is "Reading" or "Paused");

    private static ProblemHttpResult? TakeRoom(
        HttpContext context,
        AssistantRequest caller,
        ChangeAllowance allowance,
        ChangeKind kind)
    {
        if (allowance.Take(caller.Actor.CredentialId, kind) is not { } refusal)
        {
            return null;
        }
        context.Response.Headers.RetryAfter =
            refusal.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        return ProgramProblems.Create(
            StatusCodes.Status429TooManyRequests,
            string.Create(
                CultureInfo.InvariantCulture,
                $"A key can make {refusal.Limit} of these changes {(refusal.IsDaily ? "a day" : "a minute")}."),
            "change_limit");
    }

    private static async Task<IResult> AnswerAsync(
        AssistantSessionAnswer answer,
        AssistantRequest caller,
        IAccountReadingReader readings,
        CancellationToken cancellationToken) =>
        answer is
        {
            Outcome: AssistantReadingOutcome.Done or AssistantReadingOutcome.AlreadyOpen or AssistantReadingOutcome.Unchanged,
            Session: { } session,
        }
            ? TypedResults.Ok(new ProgramSessionChangeResponse(
                answer.Outcome == AssistantReadingOutcome.Done,
                await ToResponseAsync(session, caller, readings, cancellationToken)))
            : Refused(answer.Outcome);

    private static ProgramReadingResponse ToResponse(AccountReading reading) => new(
        reading.CopyId,
        reading.Title,
        reading.Authors,
        reading.Status,
        reading.StartedOn,
        reading.LatestProgress is { } progress
            ? new ProgramProgressResponse(progress.Value, progress.Unit, progress.OccurredAt)
            : null);

    private static async Task<ProgramSessionResponse> ToResponseAsync(
        ReadingSessionResponse session,
        AssistantRequest caller,
        IAccountReadingReader readings,
        CancellationToken cancellationToken) => new(
            session.Id,
            session.ReadingId is null
                ? null
                : (await readings.ListCurrentAsync(caller.Actor.AccountId, cancellationToken))
                    .FirstOrDefault(reading => reading.ReadingId == session.ReadingId)?.CopyId,
            session.ReadingTitle,
            session.StartedAt,
            session.EndedAt,
            session.DurationSeconds);

    private static ProblemHttpResult NoSuchBook() => ProgramProblems.Create(
        StatusCodes.Status404NotFound, "The account has no such book.", "book_not_found");

    private static ProblemHttpResult Invalid(string title) =>
        ProgramProblems.Create(StatusCodes.Status400BadRequest, title, "invalid");

    private static ProblemHttpResult Conflict(string title, string code) =>
        ProgramProblems.Create(StatusCodes.Status409Conflict, title, code);

    private static ProblemHttpResult Refused(AssistantReadingOutcome outcome) => outcome switch
    {
        AssistantReadingOutcome.NotFound => NoSuchBook(),
        AssistantReadingOutcome.NotOpen => Conflict("The book is not being read now.", "not_reading"),
        AssistantReadingOutcome.Invalid => Invalid(
            "A time is not possible: a session ends after its start, not in the future, and within 24 hours."),
        _ => Conflict("It was changed in this very moment. Look again.", "changed_meanwhile"),
    };
}
