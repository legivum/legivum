using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features.Imports;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Intake.Endpoints;

internal static class BookImportEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        Describe(endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/book-imports/preview", PreviewAsync))
            .WithName("previewBookImport")
            .WithSummary("Compare rows of a book list with a library")
            .WithDescription("Says for at most 200 rows what adding them would do. Nothing is written and no outside source is asked.");
        Describe(endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/book-imports", AddAsync))
            .WithName("addImportedBooks")
            .WithSummary("Add rows of a book list to a library")
            .WithDescription("Adds at most 50 rows, each whole or not at all. Sending a row again adds nothing twice. Readings, ratings and notes belong to the account and never replace what is there. Parts with the same import ID are remembered as one import, which can be undone.")
            .Produces<IntakeProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        Describe<BookImportListResponse>(endpoints.MapGet("/api/v1/libraries/{libraryId:guid}/book-imports", ListAsync))
            .WithName("listBookImports")
            .WithSummary("List the account's imports into a library")
            .WithDescription("The newest 50, also those that were undone. Imports of other members are not listed.");
        Describe<BookImportUndoPreviewResponse>(endpoints.MapGet("/api/v1/libraries/{libraryId:guid}/book-imports/{importId:guid}/undo", PreviewUndoAsync))
            .WithName("previewBookImportUndo")
            .WithSummary("Say what undoing an import would remove")
            .WithDescription("Counts what the import added and nobody has changed or used since, and names the books that stay. Changes nothing.")
            .Produces<IntakeProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        Describe<BookImportResponse>(endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/book-imports/{importId:guid}/undo", UndoAsync))
            .WithName("undoBookImport")
            .WithSummary("Undo an import for good")
            .WithDescription("Removes exactly what the confirmation token of the preview stands for, all or nothing. If that has changed, nothing is removed and the answer is 409. Repeating the request changes nothing more.")
            .Produces<IntakeProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
    }

    private static RouteHandlerBuilder Describe(RouteHandlerBuilder builder) =>
        Describe<ImportBooksResponse>(builder);

    internal static RouteHandlerBuilder Describe<TResponse>(RouteHandlerBuilder builder) =>
        builder
            .WithTags("Intake")
            .Produces<TResponse>()
            .Produces<IntakeProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<IntakeProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<IntakeProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<IntakeProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");

    private static Task<IResult> PreviewAsync(
        Guid libraryId,
        ImportBooksRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookImportService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.PreviewAsync(accountId, libraryId, request, cancellationToken), cancellationToken);

    private static Task<IResult> AddAsync(
        Guid libraryId,
        ImportBooksRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookImportService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.AddAsync(accountId, libraryId, request, cancellationToken), cancellationToken);

    private static Task<IResult> ListAsync(
        Guid libraryId,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookImportUndoService service,
        CancellationToken cancellationToken) =>
        ReadAsync(context, actorAccessor, async accountId =>
        {
            BookImportUndoResult result = await service.ListAsync(accountId, libraryId, cancellationToken);
            return Answer(result.Status, result.List);
        }, cancellationToken);

    private static Task<IResult> PreviewUndoAsync(
        Guid libraryId,
        Guid importId,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookImportUndoService service,
        CancellationToken cancellationToken) =>
        ReadAsync(context, actorAccessor, async accountId =>
        {
            BookImportUndoResult result = await service.PreviewAsync(accountId, libraryId, importId, cancellationToken);
            return Answer(result.Status, result.Preview);
        }, cancellationToken);

    private static Task<IResult> UndoAsync(
        Guid libraryId,
        Guid importId,
        UndoBookImportRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookImportUndoService service,
        CancellationToken cancellationToken) =>
        WriteAsync(context, antiforgery, actorAccessor, async accountId =>
        {
            BookImportUndoResult result = await service.UndoAsync(
                accountId, libraryId, importId, request, cancellationToken);
            return Answer(result.Status, result.Import);
        }, cancellationToken);

    private static Task<IResult> RunAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        Func<Guid, Task<BookImportResult>> run,
        CancellationToken cancellationToken) =>
        WriteAsync(context, antiforgery, actorAccessor, async accountId =>
        {
            BookImportResult result = await run(accountId);
            return Answer(result.Status, result.Response);
        }, cancellationToken);

    internal static async Task<IResult> WriteAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        Func<Guid, Task<IResult>> run,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        // A browser never attaches a bearer credential on its own.
        if (!BearerCredentialPolicy.CarriesBearerCredential(context.Request.Headers.Authorization))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                return IntakeEndpointRouteBuilderExtensions.Problem(
                    StatusCodes.Status400BadRequest,
                    "The request could not be validated.",
                    "legivum.intake.csrf_invalid");
            }
        }
        return await ReadAsync(context, actorAccessor, run, cancellationToken);
    }

    private static async Task<IResult> ReadAsync(
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        Func<Guid, Task<IResult>> run,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }
        return await run(actor.AccountId);
    }

    private static IResult Answer<TResponse>(BookImportStatus status, TResponse? response) =>
        status switch
        {
            BookImportStatus.Ok => TypedResults.Ok(response),
            BookImportStatus.Invalid => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status400BadRequest,
                "The import request is invalid.",
                "legivum.intake.import_invalid"),
            BookImportStatus.NotFound => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status404NotFound,
                "The library or the import was not found.",
                "legivum.intake.library_not_found"),
            BookImportStatus.Forbidden => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status403Forbidden,
                "The library role cannot add books.",
                "legivum.intake.import_forbidden"),
            BookImportStatus.Undone => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status409Conflict,
                "The import was undone.",
                "legivum.intake.import_undone"),
            BookImportStatus.Changed => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status409Conflict,
                "Something has changed since the preview. Nothing was removed.",
                "legivum.intake.import_changed"),
            _ => throw new InvalidOperationException("The import result is invalid."),
        };
}
