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
            .WithDescription("Adds at most 50 rows, each whole or not at all. Sending a row again adds nothing twice. Readings, ratings and notes belong to the account and never replace what is there.");
    }

    private static RouteHandlerBuilder Describe(RouteHandlerBuilder builder) =>
        builder
            .WithTags("Intake")
            .Produces<ImportBooksResponse>()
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

    private static async Task<IResult> RunAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        Func<Guid, Task<BookImportResult>> run,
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
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }
        BookImportResult result = await run(actor.AccountId);
        return result.Status switch
        {
            BookImportStatus.Ok => TypedResults.Ok(result.Response),
            BookImportStatus.Invalid => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status400BadRequest,
                "The import request is invalid.",
                "legivum.intake.import_invalid"),
            BookImportStatus.NotFound => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status404NotFound,
                "The library was not found.",
                "legivum.intake.library_not_found"),
            BookImportStatus.Forbidden => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status403Forbidden,
                "The library role cannot add books.",
                "legivum.intake.import_forbidden"),
            _ => throw new InvalidOperationException("The import result is invalid."),
        };
    }
}
