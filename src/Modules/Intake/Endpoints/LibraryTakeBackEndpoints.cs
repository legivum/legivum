using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features.PhoneCopies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Intake.Endpoints;

internal static class LibraryTakeBackEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        Describe<LibraryTakeBackPreviewResponse>(endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/take-back/preview", PreviewAsync))
            .WithName("previewLibraryTakeBack")
            .WithSummary("Say what taking back a copied library would remove")
            .WithDescription("For the owner of a library that was created with a phoneCopyId. The caller names what its copying made and at which revision; everything else stays. Changes nothing.");
        Describe<LibraryTakeBackResponse>(endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/take-back", TakeBackAsync))
            .WithName("takeBackLibrary")
            .WithSummary("Take back a library copied from a phone, for good")
            .WithDescription("Removes exactly what the confirmation token of the preview stands for, all or nothing. If that has changed, nothing is removed and the answer is 409. Repeating the request changes nothing more; once the library itself is gone, the answer is 404.")
            .Produces<IntakeProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json");
    }

    private static RouteHandlerBuilder Describe<TResponse>(RouteHandlerBuilder builder) =>
        BookImportEndpoints.Describe<TResponse>(builder)
            .Produces<IntakeProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");

    private static Task<IResult> PreviewAsync(
        Guid libraryId,
        CopiedLibraryRecords request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryTakeBackService service,
        CancellationToken cancellationToken) =>
        BookImportEndpoints.WriteAsync(context, antiforgery, actorAccessor, async accountId =>
        {
            LibraryTakeBackResult result =
                await service.PreviewAsync(accountId, libraryId, request, cancellationToken);
            return result.Status == LibraryTakeBackStatus.Ok
                ? TypedResults.Ok(new LibraryTakeBackPreviewResponse(result.Outcome!, result.ConfirmationToken!))
                : Refuse(result.Status);
        }, cancellationToken);

    private static Task<IResult> TakeBackAsync(
        Guid libraryId,
        TakeBackLibraryRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryTakeBackService service,
        CancellationToken cancellationToken) =>
        BookImportEndpoints.WriteAsync(context, antiforgery, actorAccessor, async accountId =>
        {
            LibraryTakeBackResult result =
                await service.TakeBackAsync(accountId, libraryId, request, cancellationToken);
            return result.Status == LibraryTakeBackStatus.Ok
                ? TypedResults.Ok(result.Outcome)
                : Refuse(result.Status);
        }, cancellationToken);

    private static ProblemHttpResult Refuse(LibraryTakeBackStatus status) =>
        status switch
        {
            LibraryTakeBackStatus.Invalid => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status400BadRequest,
                "The copied records are invalid.",
                "legivum.intake.take_back_invalid"),
            LibraryTakeBackStatus.NotFound => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status404NotFound,
                "The library was not found.",
                "legivum.intake.library_not_found"),
            LibraryTakeBackStatus.Forbidden => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status403Forbidden,
                "Only the owner can take back a library.",
                "legivum.intake.take_back_forbidden"),
            LibraryTakeBackStatus.NotCopied => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status409Conflict,
                "The library was not copied from a phone.",
                "legivum.intake.library_not_copied"),
            LibraryTakeBackStatus.Changed => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status409Conflict,
                "Something has changed since the preview. Nothing was removed.",
                "legivum.intake.take_back_changed"),
            LibraryTakeBackStatus.Busy => IntakeEndpointRouteBuilderExtensions.Problem(
                StatusCodes.Status503ServiceUnavailable,
                "The library is busy. Nothing was removed.",
                "legivum.intake.take_back_busy"),
            _ => throw new InvalidOperationException("The take-back result is invalid."),
        };
}
