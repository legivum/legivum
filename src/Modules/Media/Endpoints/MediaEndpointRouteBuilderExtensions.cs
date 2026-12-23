using System.ComponentModel.DataAnnotations;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Media.Contracts;
using Legivum.Modules.Media.Features.Covers;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Media.Endpoints;

public static class MediaEndpointRouteBuilderExtensions
{
    private const string CoverPath = "/api/v1/libraries/{libraryId:guid}/catalog-entries/{catalogEntryId:guid}/cover";

    public static IEndpointRouteBuilder MapMediaEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        Describe(endpoints.MapGet(CoverPath, GetAsync).WithName("getLibraryBookCover"))
            .WithSummary("Read a library-private book cover's metadata")
            .Produces<BookCoverResponse>();
        Describe(endpoints.MapGet(CoverPath + "/content", ContentAsync).WithName("getLibraryBookCoverContent"))
            .WithSummary("Read an authenticated private cover JPEG")
            .Produces<byte[]>(StatusCodes.Status200OK, "image/jpeg");
        Describe(endpoints.MapPut(CoverPath, UploadAsync).WithName("uploadLibraryBookCover"))
            .WithSummary("Replace a library-private book cover")
            .Accepts<byte[]>("image/jpeg", "image/png")
            .Produces<BookCoverMutationResponse>();
        Describe(endpoints.MapDelete(CoverPath, RemoveAsync).WithName("removeLibraryBookCover"))
            .WithSummary("Remove a library-private book cover")
            .Produces<BookCoverMutationResponse>();
        Describe(endpoints.MapGet(CoverPath + "/spine/content", SpineContentAsync).WithName("getLibraryBookSpineContent"))
            .WithSummary("Read an authenticated private spine JPEG")
            .Produces<byte[]>(StatusCodes.Status200OK, "image/jpeg");
        Describe(endpoints.MapPut(CoverPath + "/spine", UploadSpineAsync).WithName("uploadLibraryBookSpine"))
            .WithSummary("Replace the photo of a book's spine")
            .WithDescription("The picture shows the spine upright, so it is at least as tall as it is wide.")
            .Accepts<byte[]>("image/jpeg", "image/png")
            .Produces<BookCoverMutationResponse>();
        Describe(endpoints.MapDelete(CoverPath + "/spine", RemoveSpineAsync).WithName("removeLibraryBookSpine"))
            .WithSummary("Remove the photo of a book's spine")
            .Produces<BookCoverMutationResponse>();
        Describe(endpoints.MapPut(CoverPath + "/design", SetDesignAsync).WithName("setLibraryBookCoverDesign"))
            .WithSummary("Choose a generated cover design")
            .WithDescription(
                "Sets the generated cover drawn when there is no photo, written style:colour " +
                "(classic, band, rules or minimal; colour 0-15). Null restores the default.")
            .Accepts<SetBookCoverDesignRequest>("application/json")
            .Produces<BookCoverMutationResponse>();
        return endpoints;
    }

    private static RouteHandlerBuilder Describe(RouteHandlerBuilder builder) => builder.WithTags("Media")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict)
        .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
        .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
        .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
        .ProducesProblem(StatusCodes.Status429TooManyRequests)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    private static Task<IResult> GetAsync(Guid libraryId, Guid catalogEntryId, HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookCoverService service, CancellationToken cancellationToken) =>
        ReadAsync(libraryId, catalogEntryId, context, actorAccessor, service, null, cancellationToken);

    private static Task<IResult> ContentAsync(Guid libraryId, Guid catalogEntryId, HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookCoverService service, CancellationToken cancellationToken) =>
        ReadAsync(libraryId, catalogEntryId, context, actorAccessor, service, CoverSide.Front, cancellationToken);

    private static Task<IResult> SpineContentAsync(Guid libraryId, Guid catalogEntryId, HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookCoverService service, CancellationToken cancellationToken) =>
        ReadAsync(libraryId, catalogEntryId, context, actorAccessor, service, CoverSide.Spine, cancellationToken);

    private static async Task<IResult> ReadAsync(Guid libraryId, Guid catalogEntryId, HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor, BookCoverService service, CoverSide? content,
        CancellationToken cancellationToken)
    {
        SetPrivateHeaders(context);
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null) return Problem(StatusCodes.Status401Unauthorized, "unauthorized");
        BookCoverReadResult result = await service.ReadAsync(actor.AccountId, libraryId, catalogEntryId, content, cancellationToken);
        if (result.Status != BookCoverStatus.Ok) return Failure(context, result.Status);
        return content is not null ? Results.Bytes(result.Content!, "image/jpeg") : TypedResults.Ok(result.Metadata);
    }

    private static Task<IResult> UploadAsync(Guid libraryId, Guid catalogEntryId,
        [FromQuery] long expectedRevision,
        [FromHeader(Name = "Idempotency-Key"), Required] string? idempotencyKey,
        HttpContext context, [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookCoverService service, CancellationToken cancellationToken) =>
        UploadSideAsync(libraryId, catalogEntryId, CoverSide.Front, expectedRevision, idempotencyKey,
            context, antiforgery, actorAccessor, service, cancellationToken);

    private static Task<IResult> UploadSpineAsync(Guid libraryId, Guid catalogEntryId,
        [FromQuery] long expectedRevision,
        [FromHeader(Name = "Idempotency-Key"), Required] string? idempotencyKey,
        HttpContext context, [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookCoverService service, CancellationToken cancellationToken) =>
        UploadSideAsync(libraryId, catalogEntryId, CoverSide.Spine, expectedRevision, idempotencyKey,
            context, antiforgery, actorAccessor, service, cancellationToken);

    private static async Task<IResult> UploadSideAsync(Guid libraryId, Guid catalogEntryId, CoverSide side,
        long expectedRevision,
        string? idempotencyKey,
        HttpContext context, IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        BookCoverService service, CancellationToken cancellationToken)
    {
        SetPrivateHeaders(context);
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null) return Problem(StatusCodes.Status401Unauthorized, "unauthorized");
        if (!await ValidateCsrfAsync(context, antiforgery)) return Problem(StatusCodes.Status400BadRequest, "csrf_invalid");
        if (!TryOperation(expectedRevision, idempotencyKey, out Guid operationId)) return Problem(StatusCodes.Status400BadRequest, "request_invalid");
        if (context.Request.ContentType is not ("image/jpeg" or "image/png")) return Problem(StatusCodes.Status415UnsupportedMediaType, "type_invalid");
        if (context.Request.ContentLength > CoverImageProcessor.MaximumInputBytes) return Failure(context, BookCoverStatus.TooLarge);
        BookCoverMutationResult result = await service.UploadAsync(actor.AccountId, libraryId, catalogEntryId, side,
            expectedRevision, operationId, context.Request.Body, cancellationToken);
        return result.Status == BookCoverStatus.Ok ? TypedResults.Ok(result.Cover) : Failure(context, result.Status);
    }

    private static Task<IResult> RemoveAsync(Guid libraryId, Guid catalogEntryId,
        [FromQuery] long expectedRevision,
        [FromHeader(Name = "Idempotency-Key"), Required] string? idempotencyKey,
        HttpContext context, [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookCoverService service, CancellationToken cancellationToken) =>
        RemoveSideAsync(libraryId, catalogEntryId, CoverSide.Front, expectedRevision, idempotencyKey,
            context, antiforgery, actorAccessor, service, cancellationToken);

    private static Task<IResult> RemoveSpineAsync(Guid libraryId, Guid catalogEntryId,
        [FromQuery] long expectedRevision,
        [FromHeader(Name = "Idempotency-Key"), Required] string? idempotencyKey,
        HttpContext context, [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookCoverService service, CancellationToken cancellationToken) =>
        RemoveSideAsync(libraryId, catalogEntryId, CoverSide.Spine, expectedRevision, idempotencyKey,
            context, antiforgery, actorAccessor, service, cancellationToken);

    private static async Task<IResult> RemoveSideAsync(Guid libraryId, Guid catalogEntryId, CoverSide side,
        long expectedRevision,
        string? idempotencyKey,
        HttpContext context, IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        BookCoverService service, CancellationToken cancellationToken)
    {
        SetPrivateHeaders(context);
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null) return Problem(StatusCodes.Status401Unauthorized, "unauthorized");
        if (!await ValidateCsrfAsync(context, antiforgery)) return Problem(StatusCodes.Status400BadRequest, "csrf_invalid");
        if (!TryOperation(expectedRevision, idempotencyKey, out Guid operationId)) return Problem(StatusCodes.Status400BadRequest, "request_invalid");
        BookCoverMutationResult result = await service.RemoveAsync(actor.AccountId, libraryId, catalogEntryId, side,
            expectedRevision, operationId, cancellationToken);
        return result.Status == BookCoverStatus.Ok ? TypedResults.Ok(result.Cover) : Failure(context, result.Status);
    }

    private static async Task<IResult> SetDesignAsync(Guid libraryId, Guid catalogEntryId,
        [FromQuery] long expectedRevision,
        [FromHeader(Name = "Idempotency-Key"), Required] string? idempotencyKey,
        [FromBody] SetBookCoverDesignRequest? request,
        HttpContext context, [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookCoverService service, CancellationToken cancellationToken)
    {
        SetPrivateHeaders(context);
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null) return Problem(StatusCodes.Status401Unauthorized, "unauthorized");
        if (!await ValidateCsrfAsync(context, antiforgery)) return Problem(StatusCodes.Status400BadRequest, "csrf_invalid");
        if (request is null || !TryOperation(expectedRevision, idempotencyKey, out Guid operationId))
            return Problem(StatusCodes.Status400BadRequest, "request_invalid");
        BookCoverMutationResult result = await service.SetDesignAsync(actor.AccountId, libraryId, catalogEntryId,
            expectedRevision, operationId, request.Design, cancellationToken);
        if (result.Status == BookCoverStatus.Invalid) return Problem(StatusCodes.Status400BadRequest, "design_invalid");
        return result.Status == BookCoverStatus.Ok ? TypedResults.Ok(result.Cover) : Failure(context, result.Status);
    }

    private static bool TryOperation(long revision, string? key, out Guid operationId) =>
        Guid.TryParseExact(key, "D", out operationId) && operationId != Guid.Empty && revision >= 0;

    private static void SetPrivateHeaders(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
    }

    private static IResult Failure(HttpContext context, BookCoverStatus status)
    {
        if (status is BookCoverStatus.Unavailable or BookCoverStatus.Busy) context.Response.Headers.RetryAfter = "2";
        return status switch
        {
            BookCoverStatus.NotFound => Problem(404, "not_found"),
            BookCoverStatus.Forbidden => Problem(403, "edit_forbidden"),
            BookCoverStatus.Conflict => Problem(409, "revision_conflict"),
            BookCoverStatus.TooLarge => Problem(413, "too_large"),
            BookCoverStatus.Busy => Problem(429, "busy"),
            BookCoverStatus.Invalid => Problem(422, "image_invalid"),
            _ => Problem(503, "unavailable"),
        };
    }

    private static IResult Problem(int status, string code) => Results.Problem(
        statusCode: status, title: "The book cover request could not be completed.",
        extensions: new Dictionary<string, object?> { ["code"] = "legivum.media.cover_" + code });

    private static async Task<bool> ValidateCsrfAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (BearerCredentialPolicy.CarriesBearerCredential(context.Request.Headers.Authorization)) return true;
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            return true;
        }
        catch (AntiforgeryValidationException) { return false; }
    }
}
