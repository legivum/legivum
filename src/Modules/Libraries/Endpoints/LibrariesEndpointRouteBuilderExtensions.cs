using System.ComponentModel.DataAnnotations;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Books;
using Legivum.Modules.Libraries.Features.Creation;
using Legivum.Modules.Libraries.Features.Listing;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Libraries.Endpoints;

public static class LibrariesEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapLibrariesEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/v1/libraries", CreateLibraryAsync)
            .WithName("createLibrary")
            .WithSummary("Create a library")
            .WithDescription(
                "Creates a private library and assigns its creator as owner.")
            .WithTags("Libraries")
            .Produces<LibraryResponse>(StatusCodes.Status201Created)
            .Produces<LibraryResponse>(StatusCodes.Status200OK)
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status400BadRequest,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status401Unauthorized,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status409Conflict,
                "application/problem+json");
        endpoints.MapGet("/api/v1/libraries", ListLibrariesAsync)
            .WithName("listLibraries")
            .WithSummary("List accessible libraries")
            .WithDescription(
                "Returns only libraries for which the current account has a membership.")
            .WithTags("Libraries")
            .Produces<LibraryListResponse>()
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status400BadRequest,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status401Unauthorized,
                "application/problem+json");
        endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/books", AddBookAsync)
            .WithName("addLibraryBook")
            .WithSummary("Add a book copy to a library")
            .WithDescription(
                "Atomically creates manual catalog metadata and one active copy.")
            .WithTags("Libraries", "Catalog")
            .Produces<BookCopyResponse>(StatusCodes.Status201Created)
            .Produces<BookCopyResponse>(StatusCodes.Status200OK)
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status400BadRequest,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status401Unauthorized,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status403Forbidden,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status404NotFound,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status409Conflict,
                "application/problem+json");
        endpoints.MapPost(
                "/api/v1/libraries/{libraryId:guid}/catalog-entries/{catalogEntryId:guid}/promote",
                PromoteCatalogEntryAsync)
            .WithName("promoteLibraryCatalogEntry")
            .WithSummary("Promote a library catalog entry")
            .WithDescription(
                "Promotes local catalog metadata to the shared catalog without changing the source binding.")
            .WithTags("Libraries", "Catalog")
            .Produces<CatalogPromotionResponse>(StatusCodes.Status201Created)
            .Produces<CatalogPromotionResponse>(StatusCodes.Status200OK)
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status400BadRequest,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status401Unauthorized,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status403Forbidden,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status404NotFound,
                "application/problem+json");
        endpoints.MapPost(
                "/api/v1/libraries/{libraryId:guid}/books/from-shared",
                ReuseSharedBookAsync)
            .WithName("reuseSharedLibraryBook")
            .WithSummary("Add a copy from the shared catalog")
            .WithDescription(
                "Atomically reuses a shared edition binding and creates one active copy.")
            .WithTags("Libraries", "Catalog")
            .Produces<BookCopyResponse>(StatusCodes.Status201Created)
            .Produces<BookCopyResponse>(StatusCodes.Status200OK)
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status400BadRequest,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status401Unauthorized,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status403Forbidden,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status404NotFound,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status409Conflict,
                "application/problem+json");
        endpoints.MapGet("/api/v1/libraries/{libraryId:guid}/books", ListBooksAsync)
            .WithName("listLibraryBooks")
            .WithSummary("List books in a library")
            .WithDescription(
                "Returns a bounded cursor page for a library membership.")
            .WithTags("Libraries", "Catalog")
            .Produces<BookListResponse>()
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status400BadRequest,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status401Unauthorized,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status403Forbidden,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status404NotFound,
                "application/problem+json");
        return endpoints;
    }

    private static async Task<IResult> PromoteCatalogEntryAsync(
        Guid libraryId,
        Guid catalogEntryId,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] PromoteLibraryCatalogEntryService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        if (libraryId == Guid.Empty || catalogEntryId == Guid.Empty)
        {
            return InvalidBookRequestProblem();
        }

        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        PromoteLibraryCatalogEntryResult result = await service.PromoteAsync(
            actor,
            libraryId,
            catalogEntryId,
            cancellationToken);
        return result.Status switch
        {
            PromoteLibraryCatalogEntryStatus.Promoted => Results.Json(
                result.Response,
                statusCode: StatusCodes.Status201Created),
            PromoteLibraryCatalogEntryStatus.Replayed => TypedResults.Ok(result.Response),
            PromoteLibraryCatalogEntryStatus.NotFound => Problem(
                StatusCodes.Status404NotFound,
                "The catalog entry was not found.",
                "legivum.catalog.entry_not_found"),
            PromoteLibraryCatalogEntryStatus.Forbidden => Problem(
                StatusCodes.Status403Forbidden,
                "Catalog promotion is not allowed.",
                "legivum.catalog.promotion_forbidden"),
            _ => throw new InvalidOperationException("The catalog promotion result is invalid."),
        };
    }

    private static async Task<IResult> ReuseSharedBookAsync(
        Guid libraryId,
        ReuseSharedBookRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required] string? idempotencyKey,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] ReuseSharedLibraryBookService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        if (libraryId == Guid.Empty ||
            request.SharedEditionId == Guid.Empty ||
            !TryReadRequestId(context, idempotencyKey, out Guid requestId))
        {
            return InvalidBookRequestProblem();
        }

        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        ReuseSharedLibraryBookResult result = await service.AddAsync(
            actor,
            libraryId,
            requestId,
            request.SharedEditionId,
            request.CopyMedium,
            cancellationToken);
        return result.Status switch
        {
            ReuseSharedLibraryBookStatus.Created => Results.Json(
                result.Book,
                statusCode: StatusCodes.Status201Created),
            ReuseSharedLibraryBookStatus.Replayed => TypedResults.Ok(result.Book),
            ReuseSharedLibraryBookStatus.Conflict => Problem(
                StatusCodes.Status409Conflict,
                "The idempotency key was already used with different input.",
                "legivum.libraries.idempotency_conflict"),
            ReuseSharedLibraryBookStatus.Invalid => InvalidBookRequestProblem(),
            ReuseSharedLibraryBookStatus.NotFound => Problem(
                StatusCodes.Status404NotFound,
                "The library was not found.",
                "legivum.libraries.not_found"),
            ReuseSharedLibraryBookStatus.Forbidden => Problem(
                StatusCodes.Status403Forbidden,
                "The library role cannot add books.",
                "legivum.libraries.book_add_forbidden"),
            ReuseSharedLibraryBookStatus.SharedEditionNotFound => Problem(
                StatusCodes.Status404NotFound,
                "The shared edition was not found.",
                "legivum.catalog.shared_edition_not_found"),
            _ => throw new InvalidOperationException("The shared book result is invalid."),
        };
    }

    private static async Task<IResult> ListBooksAsync(
        Guid libraryId,
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] ListLibraryBooksService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }

        int boundedLimit = limit ?? 20;
        if (libraryId == Guid.Empty || boundedLimit is < 1 or > 50)
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The book list limit is invalid.",
                "legivum.libraries.book_limit_invalid");
        }

        BookCursor? position = null;
        if (cursor is not null)
        {
            if (!BookCursorCodec.TryDecode(cursor, out BookCursor decoded))
            {
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "The book list cursor is invalid.",
                    "legivum.libraries.book_cursor_invalid");
            }
            position = decoded;
        }

        ListLibraryBooksResult result = await service.ListAsync(
            actor.AccountId,
            libraryId,
            boundedLimit,
            position,
            cancellationToken);
        return result.Status switch
        {
            ListLibraryBooksStatus.Found => TypedResults.Ok(result.Response),
            ListLibraryBooksStatus.NotFound => Problem(
                StatusCodes.Status404NotFound,
                "The library was not found.",
                "legivum.libraries.not_found"),
            ListLibraryBooksStatus.Forbidden => Problem(
                StatusCodes.Status403Forbidden,
                "The library role cannot list books.",
                "legivum.libraries.book_list_forbidden"),
            _ => throw new InvalidOperationException(
                "The book list result is invalid."),
        };
    }

    private static async Task<IResult> AddBookAsync(
        Guid libraryId,
        AddBookRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required]
        string? idempotencyKey,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] AddLibraryBookService service,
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
                "The request could not be validated.",
                "legivum.libraries.csrf_invalid");
        }

        if (libraryId == Guid.Empty ||
            !TryReadRequestId(context, idempotencyKey, out Guid requestId))
        {
            return InvalidBookRequestProblem();
        }

        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }

        ManualBookDraft draft;
        try
        {
            draft = ManualBookDraft.Create(libraryId, request);
        }
        catch (ArgumentException)
        {
            return InvalidBookRequestProblem();
        }

        AddLibraryBookResult result = await service.AddAsync(
            actor,
            libraryId,
            requestId,
            draft,
            cancellationToken);
        return result.Status switch
        {
            AddLibraryBookStatus.Created => Results.Json(
                result.Book,
                statusCode: StatusCodes.Status201Created),
            AddLibraryBookStatus.Replayed => TypedResults.Ok(result.Book),
            AddLibraryBookStatus.Conflict => Problem(
                StatusCodes.Status409Conflict,
                "The idempotency key was already used with different input.",
                "legivum.libraries.idempotency_conflict"),
            AddLibraryBookStatus.NotFound => Problem(
                StatusCodes.Status404NotFound,
                "The library was not found.",
                "legivum.libraries.not_found"),
            AddLibraryBookStatus.Forbidden => Problem(
                StatusCodes.Status403Forbidden,
                "The library role cannot add books.",
                "legivum.libraries.book_add_forbidden"),
            _ => throw new InvalidOperationException(
                "The book creation result is invalid."),
        };
    }

    private static async Task<IResult> ListLibrariesAsync(
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] ListLibrariesService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }

        int boundedLimit = limit ?? 20;
        if (boundedLimit is < 1 or > 50)
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The library list limit is invalid.",
                "legivum.libraries.limit_invalid");
        }

        LibraryCursor? position = null;
        if (cursor is not null)
        {
            if (!LibraryCursorCodec.TryDecode(cursor, out LibraryCursor decoded))
            {
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "The library list cursor is invalid.",
                    "legivum.libraries.cursor_invalid");
            }
            position = decoded;
        }

        LibraryListResponse response = await service.ListAsync(
            actor.AccountId,
            boundedLimit,
            position,
            cancellationToken);
        return TypedResults.Ok(response);
    }

    private static async Task<IResult> CreateLibraryAsync(
        CreateLibraryRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required]
        string? idempotencyKey,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] CreateLibraryService service,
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
                "The request could not be validated.",
                "legivum.libraries.csrf_invalid");
        }

        if (!TryReadRequestId(context, idempotencyKey, out Guid requestId))
        {
            return InvalidRequestProblem();
        }

        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }

        CreateLibraryResult result = await service.CreateAsync(
            actor,
            requestId,
            request.Name,
            request.Description,
            cancellationToken);
        return result.Status switch
        {
            CreateLibraryStatus.Created => Results.Json(
                result.Library,
                statusCode: StatusCodes.Status201Created),
            CreateLibraryStatus.Replayed => TypedResults.Ok(result.Library),
            CreateLibraryStatus.Conflict => Problem(
                StatusCodes.Status409Conflict,
                "The idempotency key was already used with different input.",
                "legivum.libraries.idempotency_conflict"),
            CreateLibraryStatus.Invalid => InvalidRequestProblem(),
            _ => throw new InvalidOperationException(
                "The library creation result is invalid."),
        };
    }

    private static bool TryReadRequestId(
        HttpContext context,
        string? boundValue,
        out Guid requestId)
    {
        requestId = Guid.Empty;
        Microsoft.Extensions.Primitives.StringValues values =
            context.Request.Headers["Idempotency-Key"];
        return boundValue is not null &&
            values.Count == 1 &&
            string.Equals(values[0], boundValue, StringComparison.Ordinal) &&
            Guid.TryParseExact(values[0], "D", out requestId) &&
            requestId != Guid.Empty;
    }

    private static ProblemHttpResult InvalidRequestProblem() =>
        Problem(
            StatusCodes.Status400BadRequest,
            "The library request is invalid.",
            "legivum.libraries.invalid_request");

    private static ProblemHttpResult InvalidBookRequestProblem() =>
        Problem(
            StatusCodes.Status400BadRequest,
            "The book request is invalid.",
            "legivum.libraries.book_invalid");

    private static async Task<bool> ValidateCsrfAsync(
        HttpContext context,
        IAntiforgery antiforgery)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    private static ProblemHttpResult InvalidCsrfProblem() =>
        Problem(
            StatusCodes.Status400BadRequest,
            "The request could not be validated.",
            "legivum.libraries.csrf_invalid");

    private static ProblemHttpResult UnauthorizedProblem() =>
        Problem(
            StatusCodes.Status401Unauthorized,
            "Authentication is required.",
            "legivum.identity.unauthorized");

    private static ProblemHttpResult Problem(
        int status,
        string title,
        string code) =>
        TypedResults.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
            });
}

internal sealed class LibrariesProblemDetails : ProblemDetails
{
    public required string Code { get; init; }

    public required string TraceId { get; init; }
}
