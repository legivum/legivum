using System.ComponentModel.DataAnnotations;
using Legivum.BuildingBlocks.Security;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Books;
using Legivum.Modules.Libraries.Features.Copies;
using Legivum.Modules.Libraries.Features.Creation;
using Legivum.Modules.Libraries.Features.Invitations;
using Legivum.Modules.Libraries.Features.Listing;
using Legivum.Modules.Libraries.Features.Locations;
using Legivum.Modules.Libraries.Features.Members;
using Legivum.Modules.Libraries.Features.Search;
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
            .WithMetadata(new AccessKeyOpening(AccessPermissions.BooksRead))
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
        endpoints.MapGet("/api/v1/libraries/{libraryId:guid}", GetLibraryAsync)
            .WithName("getLibrary")
            .WithSummary("Read one accessible library")
            .WithDescription(
                "Returns the library, the caller's role and its active book count. Libraries the account is not a member of are reported as not found.")
            .WithTags("Libraries")
            .Produces<LibraryListItemResponse>()
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status401Unauthorized,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status404NotFound,
                "application/problem+json");
        endpoints.MapGet("/api/v1/search/books", SearchBooksAsync)
            .WithName("searchAccessibleBooks")
            .WithSummary("Search accessible library books")
            .WithDescription(
                "Searches copies in all libraries accessible to the current account, or browses them when the query is empty. readingStatus accepts one status or several separated by commas; sort is newest (default) or title. The first page reports the total count. Bounded filters and cursor pagination.")
            .WithTags("Search", "Libraries", "Catalog")
            .Produces<BookSearchResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapGet("/api/v1/search/metadata-suggestions", SuggestMetadataAsync)
            .WithName("suggestAccessibleBookMetadata")
            .WithSummary("Suggest metadata from accessible libraries")
            .WithDescription(
                "Returns bounded author, translator or publisher suggestions from active copies in libraries visible to the account.")
            .WithTags("Libraries", "Catalog")
            .Produces<MetadataSuggestionResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapGet("/api/v1/libraries/{libraryId:guid}/publishers", ListPublishersAsync)
            .WithName("listLibraryPublishers")
            .WithSummary("List the publisher names of a library")
            .WithDescription(
                "Returns each spelling once with its number of books, for members who may edit books. Only the library's own records count; those of the shared catalog cannot be changed here. At most 1000 names.")
            .WithTags("Libraries", "Catalog")
            .Produces<LibraryNameListResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/publishers/rename", RenamePublishersAsync)
            .WithName("renameLibraryPublishers")
            .WithSummary("Give several publisher names one spelling")
            .WithDescription(
                "Gives every own record of the library with one of the names the new name. Repeating the request changes nothing more.")
            .WithTags("Libraries", "Catalog")
            .Produces<RenameLibraryNamesResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapGet("/api/v1/libraries/{libraryId:guid}/authors", ListAuthorsAsync)
            .WithName("listLibraryAuthors")
            .WithSummary("List the author names of a library")
            .WithDescription(
                "Returns each spelling once with its number of books, for members who may edit books. Only the library's own records count; those of the shared catalog cannot be changed here. At most 1000 names.")
            .WithTags("Libraries", "Catalog")
            .Produces<LibraryNameListResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/authors/rename", RenameAuthorsAsync)
            .WithName("renameLibraryAuthors")
            .WithSummary("Give several author names one spelling")
            .WithDescription(
                "Gives the new name to every author with one of the names in the library's own records. A book that credited the same person twice keeps one. Repeating the request changes nothing more.")
            .WithTags("Libraries", "Catalog")
            .Produces<RenameLibraryNamesResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapPost(
                "/api/v1/libraries/{libraryId:guid}/invitations",
                CreateInvitationAsync)
            .WithName("createLibraryInvitation")
            .WithSummary("Create a library invitation")
            .WithDescription(
                "Creates a seven-day, single-use invitation and returns its credential once.")
            .WithTags("Libraries")
            .Produces<CreateLibraryInvitationResponse>(StatusCodes.Status201Created)
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapGet(
                "/api/v1/libraries/{libraryId:guid}/invitations",
                ListInvitationsAsync)
            .WithName("listLibraryInvitations")
            .WithSummary("List pending library invitations")
            .WithDescription(
                "Returns a bounded pending invitation page without invitation credentials.")
            .WithTags("Libraries")
            .Produces<LibraryInvitationListResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapGet(
                "/api/v1/libraries/{libraryId:guid}/members",
                ListMembersAsync)
            .WithName("listLibraryMembers")
            .WithSummary("List library members")
            .WithDescription(
                "Returns a bounded member page to the library owner or an administrator.")
            .WithTags("Libraries")
            .Produces<LibraryMemberListResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapPatch(
                "/api/v1/libraries/{libraryId:guid}/members/{accountId:guid}",
                ChangeMemberRoleAsync)
            .WithName("changeLibraryMemberRole")
            .WithSummary("Change a library member role")
            .WithDescription(
                "Changes a non-owner member to Admin, Editor or Viewer.")
            .WithTags("Libraries")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapDelete(
                "/api/v1/libraries/{libraryId:guid}/members/{accountId:guid}",
                RemoveMemberAsync)
            .WithName("removeLibraryMember")
            .WithSummary("Remove a library member")
            .WithDescription("Removes a non-owner membership from the library.")
            .WithTags("Libraries")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapPost(
                "/api/v1/libraries/{libraryId:guid}/invitations/{invitationId:guid}/revoke",
                RevokeInvitationAsync)
            .WithName("revokeLibraryInvitation")
            .WithSummary("Revoke a pending library invitation")
            .WithTags("Libraries")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapPost("/api/v1/invitations/inspect", InspectInvitationAsync)
            .WithName("inspectLibraryInvitation")
            .WithSummary("Inspect a library invitation")
            .WithDescription("Returns bounded public metadata for a valid pending invitation.")
            .WithTags("Libraries")
            .Produces<InspectLibraryInvitationResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status415UnsupportedMediaType, "application/problem+json");
        endpoints.MapPost("/api/v1/invitations/accept", AcceptInvitationAsync)
            .WithName("acceptLibraryInvitation")
            .WithSummary("Accept a library invitation")
            .WithDescription(
                "Atomically consumes a valid invitation for the authenticated account.")
            .WithTags("Libraries")
            .Produces<AcceptLibraryInvitationResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json");
        endpoints.MapPost("/api/v1/invitations/accept-new", AcceptNewInvitationAsync)
            .WithName("acceptNewAccountLibraryInvitation")
            .WithSummary("Create an account from a library invitation")
            .WithDescription(
                "Atomically creates a non-administrator account, session and invited membership.")
            .WithTags("Libraries", "Identity")
            .Produces<AcceptNewLibraryInvitationResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status415UnsupportedMediaType, "application/problem+json");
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
        endpoints.MapGet("/api/v1/libraries/{libraryId:guid}/book-export", ExportBooksAsync)
            .WithName("exportLibraryBooks")
            .WithSummary("Read a library's books for a file")
            .WithDescription("Returns every copy, active and archived, with all its details in pages. For owners and admins.")
            .WithTags("Libraries")
            .Produces<BookExportResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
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
        endpoints.MapGet(
                "/api/v1/libraries/{libraryId:guid}/catalog-entries/{catalogEntryId:guid}",
                GetBookMetadataAsync)
            .WithName("getLibraryBookMetadata")
            .WithSummary("Get local book metadata")
            .WithDescription(
                "Returns editable metadata only for a library-local catalog entry.")
            .WithTags("Libraries", "Catalog")
            .Produces<BookMetadataResponse>()
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status401Unauthorized,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status403Forbidden,
                "application/problem+json")
            .Produces<LibrariesProblemDetails>(
                StatusCodes.Status404NotFound,
                "application/problem+json");
        endpoints.MapPut(
                "/api/v1/libraries/{libraryId:guid}/catalog-entries/{catalogEntryId:guid}",
                UpdateBookMetadataAsync)
            .WithName("updateLibraryBookMetadata")
            .WithSummary("Update local book metadata")
            .WithDescription(
                "Updates a library-local catalog entry using optimistic concurrency.")
            .WithTags("Libraries", "Catalog")
            .Produces<BookMetadataResponse>()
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
        BookCategoryEndpoints.Map(endpoints);
        endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/locations", CreateLocationAsync)
            .WithName("createLibraryLocation")
            .WithSummary("Create a library location")
            .WithTags("Libraries")
            .Produces<LocationResponse>(StatusCodes.Status201Created)
            .Produces<LocationResponse>(StatusCodes.Status200OK)
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapGet("/api/v1/libraries/{libraryId:guid}/locations", ListLocationsAsync)
            .WithName("listLibraryLocations")
            .WithSummary("List library locations")
            .WithTags("Libraries")
            .Produces<LocationListResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapGet("/api/v1/libraries/{libraryId:guid}/copies/{copyId:guid}", GetCopyAsync)
            .WithName("getLibraryCopy")
            .WithSummary("Get copy details")
            .WithTags("Libraries")
            .Produces<CopyDetailResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
        endpoints.MapPut("/api/v1/libraries/{libraryId:guid}/copies/{copyId:guid}", UpdateCopyAsync)
            .WithName("updateLibraryCopy")
            .WithSummary("Update copy details")
            .WithTags("Libraries")
            .Produces<CopyDetailResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/copies/{copyId:guid}/archive", ArchiveCopyAsync)
            .WithName("archiveLibraryCopy")
            .WithSummary("Archive a copy")
            .WithTags("Libraries")
            .Produces<CopyDetailResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        endpoints.MapPost("/api/v1/libraries/{libraryId:guid}/copies/{copyId:guid}/restore", RestoreCopyAsync)
            .WithName("restoreLibraryCopy")
            .WithSummary("Restore an archived copy")
            .WithTags("Libraries")
            .Produces<CopyDetailResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        return endpoints;
    }

    private static async Task<IResult> CreateLocationAsync(
        Guid libraryId,
        CreateLocationRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required] string? idempotencyKey,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LocationService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        if (libraryId == Guid.Empty ||
            !TryReadRequestId(context, idempotencyKey, out Guid requestId))
        {
            return LocationProblem(StatusCodes.Status400BadRequest, "location_invalid");
        }
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }
        CreateLocationResult result = await service.CreateAsync(
            actor,
            libraryId,
            requestId,
            request,
            cancellationToken);
        return result.Status switch
        {
            CreateLocationStatus.Created => Results.Json(result.Location, statusCode: StatusCodes.Status201Created),
            CreateLocationStatus.Replayed => TypedResults.Ok(result.Location),
            CreateLocationStatus.Invalid => LocationProblem(StatusCodes.Status400BadRequest, "location_invalid"),
            CreateLocationStatus.NotFound => LibraryNotFoundProblem(),
            CreateLocationStatus.ParentNotFound => LocationProblem(StatusCodes.Status404NotFound, "location_parent_not_found"),
            CreateLocationStatus.Forbidden => LocationProblem(StatusCodes.Status403Forbidden, "location_edit_forbidden"),
            CreateLocationStatus.Conflict => Problem(
                StatusCodes.Status409Conflict,
                "The idempotency key was already used with different input.",
                "legivum.libraries.idempotency_conflict"),
            _ => throw new InvalidOperationException("The location creation result is invalid."),
        };
    }

    private static async Task<IResult> ListLocationsAsync(
        Guid libraryId,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LocationService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }
        ListLocationsResult result = await service.ListAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        return result.Status == ListLocationsStatus.Found
            ? TypedResults.Ok(result.Response)
            : LibraryNotFoundProblem();
    }

    private static async Task<IResult> GetCopyAsync(
        Guid libraryId,
        Guid copyId,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] CopyManagementService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }
        CopyManagementResult result = await service.GetAsync(
            actor.AccountId,
            libraryId,
            copyId,
            cancellationToken);
        return result.Status == CopyManagementStatus.Found
            ? TypedResults.Ok(result.Copy)
            : CopyProblem(StatusCodes.Status404NotFound, "copy_not_found");
    }

    private static async Task<IResult> UpdateCopyAsync(
        Guid libraryId,
        Guid copyId,
        UpdateCopyRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] CopyManagementService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await TryGetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        if (actor is null)
        {
            return context.Response.StatusCode == StatusCodes.Status401Unauthorized
                ? UnauthorizedProblem()
                : InvalidCsrfProblem();
        }
        CopyManagementResult result = await service.UpdateAsync(
            actor,
            libraryId,
            copyId,
            request,
            cancellationToken);
        return MapCopyMutation(result);
    }

    private static async Task<IResult> ArchiveCopyAsync(
        Guid libraryId,
        Guid copyId,
        CopyLifecycleRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] CopyManagementService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await TryGetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        if (actor is null)
        {
            return context.Response.StatusCode == StatusCodes.Status401Unauthorized
                ? UnauthorizedProblem()
                : InvalidCsrfProblem();
        }
        return MapCopyMutation(await service.ArchiveAsync(
            actor,
            libraryId,
            copyId,
            request.ExpectedRevision,
            cancellationToken));
    }

    private static async Task<IResult> RestoreCopyAsync(
        Guid libraryId,
        Guid copyId,
        CopyLifecycleRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] CopyManagementService service,
        CancellationToken cancellationToken)
    {
        AuthenticatedRequestActor? actor = await TryGetMutationActorAsync(
            context,
            antiforgery,
            actorAccessor,
            cancellationToken);
        if (actor is null)
        {
            return context.Response.StatusCode == StatusCodes.Status401Unauthorized
                ? UnauthorizedProblem()
                : InvalidCsrfProblem();
        }
        return MapCopyMutation(await service.RestoreAsync(
            actor,
            libraryId,
            copyId,
            request.ExpectedRevision,
            cancellationToken));
    }

    private static async Task<AuthenticatedRequestActor?> TryGetMutationActorAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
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

    private static IResult MapCopyMutation(CopyManagementResult result) =>
        result.Status switch
        {
            CopyManagementStatus.Updated => TypedResults.Ok(result.Copy),
            CopyManagementStatus.Invalid => CopyProblem(StatusCodes.Status400BadRequest, "copy_invalid"),
            CopyManagementStatus.NotFound => CopyProblem(StatusCodes.Status404NotFound, "copy_not_found"),
            CopyManagementStatus.Forbidden => CopyProblem(StatusCodes.Status403Forbidden, "copy_edit_forbidden"),
            CopyManagementStatus.LocationNotFound => LocationProblem(StatusCodes.Status404NotFound, "location_not_found"),
            CopyManagementStatus.RevisionConflict => CopyProblem(StatusCodes.Status409Conflict, "copy_revision_conflict"),
            CopyManagementStatus.StateConflict => CopyProblem(StatusCodes.Status409Conflict, "copy_state_conflict"),
            _ => throw new InvalidOperationException("The copy mutation result is invalid."),
        };

    private static ProblemHttpResult CopyProblem(int status, string suffix) =>
        Problem(status, "The copy request could not be completed.", $"legivum.libraries.{suffix}");

    private static ProblemHttpResult LocationProblem(int status, string suffix) =>
        Problem(status, "The location request could not be completed.", $"legivum.libraries.{suffix}");

    private static ProblemHttpResult LibraryNotFoundProblem() =>
        Problem(
            StatusCodes.Status404NotFound,
            "The library was not found.",
            "legivum.libraries.not_found");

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
            request,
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
            ReuseSharedLibraryBookStatus.LocationNotFound => LocationProblem(
                StatusCodes.Status404NotFound,
                "location_not_found"),
            ReuseSharedLibraryBookStatus.LocationMediumConflict => LocationProblem(
                StatusCodes.Status400BadRequest,
                "location_medium_conflict"),
            _ => throw new InvalidOperationException("The shared book result is invalid."),
        };
    }

    private static async Task<IResult> ExportBooksAsync(
        Guid libraryId,
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookExportService service,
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
        BookExportResult result = await service.ReadAsync(
            actor.AccountId, libraryId, limit ?? 50, cursor, cancellationToken);
        return result.Status switch
        {
            BookExportStatus.Found => TypedResults.Ok(result.Page),
            BookExportStatus.Invalid => Problem(
                StatusCodes.Status400BadRequest,
                "The export request is invalid.",
                "legivum.libraries.export_invalid"),
            BookExportStatus.NotFound => Problem(
                StatusCodes.Status404NotFound,
                "The library was not found.",
                "legivum.libraries.not_found"),
            BookExportStatus.Forbidden => Problem(
                StatusCodes.Status403Forbidden,
                "The library role cannot export books.",
                "legivum.libraries.export_forbidden"),
            _ => throw new InvalidOperationException("The export result is invalid."),
        };
    }

    private static async Task<IResult> ListBooksAsync(
        Guid libraryId,
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        [FromQuery] string? state,
        [FromQuery] string? sort,
        [FromQuery] Guid? category,
        [FromQuery] bool? withoutCategory,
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

        BookListSort requestedSort = BookListSort.Newest;
        if (sort is not null &&
            (!Enum.TryParse(sort, ignoreCase: false, out requestedSort) ||
             !string.Equals(requestedSort.ToString(), sort, StringComparison.Ordinal)))
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The book order is invalid.",
                "legivum.libraries.book_sort_invalid");
        }

        BookCursor? position = null;
        Guid? afterCopyId = null;
        if (cursor is not null)
        {
            bool valid;
            if (requestedSort == BookListSort.Newest)
            {
                valid = BookCursorCodec.TryDecode(cursor, out BookCursor decoded);
                position = decoded;
            }
            else
            {
                // A cursor only continues the order it came from.
                valid = TitleCursorTokenCodec.TryDecode(cursor, out string order, out Guid copyId) &&
                    string.Equals(order, sort, StringComparison.Ordinal);
                afterCopyId = copyId;
            }
            if (!valid)
            {
                return Problem(
                    StatusCodes.Status400BadRequest,
                    "The book list cursor is invalid.",
                    "legivum.libraries.book_cursor_invalid");
            }
        }

        BookListState requestedState;
        if (state is null || string.Equals(
                state,
                nameof(BookListState.Active),
                StringComparison.OrdinalIgnoreCase))
        {
            requestedState = BookListState.Active;
        }
        else if (string.Equals(
                     state,
                     nameof(BookListState.Archived),
                     StringComparison.OrdinalIgnoreCase))
        {
            requestedState = BookListState.Archived;
        }
        else
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The book state filter is invalid.",
                "legivum.libraries.book_state_invalid");
        }

        if (category is not null && withoutCategory == true)
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "Give either a category or withoutCategory.",
                "legivum.libraries.book_category_invalid");
        }

        ListLibraryBooksResult result = requestedSort == BookListSort.Newest
            ? await service.ListAsync(
                actor.AccountId,
                libraryId,
                boundedLimit,
                position,
                requestedState,
                category,
                withoutCategory == true,
                cancellationToken)
            : await service.ListSortedAsync(
                actor.AccountId,
                libraryId,
                boundedLimit,
                afterCopyId,
                requestedState,
                category,
                withoutCategory == true,
                requestedSort,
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

    private static async Task<IResult> SearchBooksAsync(
        [FromQuery] string? query,
        [FromQuery] Guid? libraryId,
        [FromQuery] Guid? locationId,
        [FromQuery] string? state,
        [FromQuery] string? readingStatus,
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        [FromQuery] string? sort,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] AccessibleBookSearchService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        if (!BookSearchQuery.TryCreate(
                query,
                libraryId,
                locationId,
                state,
                readingStatus,
                limit,
                cursor,
                out BookSearchQuery? search,
                out BookSearchValidationError error,
                sort))
        {
            return error switch
            {
                BookSearchValidationError.Query => Problem(
                    StatusCodes.Status400BadRequest,
                    "The search query is invalid.",
                    "legivum.search.query_invalid"),
                BookSearchValidationError.Filter => Problem(
                    StatusCodes.Status400BadRequest,
                    "The search filter is invalid.",
                    "legivum.search.filter_invalid"),
                BookSearchValidationError.Limit => Problem(
                    StatusCodes.Status400BadRequest,
                    "The search limit is invalid.",
                    "legivum.search.limit_invalid"),
                BookSearchValidationError.Cursor => Problem(
                    StatusCodes.Status400BadRequest,
                    "The search cursor is invalid.",
                    "legivum.search.cursor_invalid"),
                _ => throw new InvalidOperationException("The search validation result is invalid."),
            };
        }

        return TypedResults.Ok(await service.SearchAsync(
            actor.AccountId,
            search!,
            cancellationToken));
    }

    private static async Task<IResult> SuggestMetadataAsync(
        [FromQuery] string? kind,
        [FromQuery] string? query,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] MetadataSuggestionService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }
        if (!MetadataSuggestionQuery.TryCreate(kind, query, out MetadataSuggestionQuery? suggestion))
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The metadata suggestion query is invalid.",
                "legivum.search.metadata_suggestion_invalid");
        }

        return TypedResults.Ok(await service.FindAsync(
            actor.AccountId,
            suggestion!,
            cancellationToken));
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
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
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
            AddLibraryBookStatus.LocationNotFound => LocationProblem(
                StatusCodes.Status404NotFound,
                "location_not_found"),
            AddLibraryBookStatus.LocationMediumConflict => LocationProblem(
                StatusCodes.Status400BadRequest,
                "location_medium_conflict"),
            _ => throw new InvalidOperationException(
                "The book creation result is invalid."),
        };
    }

    private static async Task<IResult> GetBookMetadataAsync(
        Guid libraryId,
        Guid catalogEntryId,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryBookMetadataService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        LibraryBookMetadataResult result = await service.GetAsync(
            actor.AccountId,
            libraryId,
            catalogEntryId,
            cancellationToken);
        return MapBookMetadataResult(result);
    }

    private static async Task<IResult> UpdateBookMetadataAsync(
        Guid libraryId,
        Guid catalogEntryId,
        UpdateBookMetadataRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryBookMetadataService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        LibraryBookMetadataResult result = await service.UpdateAsync(
            actor.AccountId,
            libraryId,
            catalogEntryId,
            request,
            cancellationToken);
        return MapBookMetadataResult(result);
    }

    private static IResult MapBookMetadataResult(LibraryBookMetadataResult result) =>
        result.Status switch
        {
            LibraryBookMetadataStatus.Found or LibraryBookMetadataStatus.Updated =>
                TypedResults.Ok(result.Metadata),
            LibraryBookMetadataStatus.Invalid => InvalidBookRequestProblem(),
            LibraryBookMetadataStatus.NotFound => Problem(
                StatusCodes.Status404NotFound,
                "The local catalog entry was not found.",
                "legivum.catalog.entry_not_found"),
            LibraryBookMetadataStatus.Forbidden => Problem(
                StatusCodes.Status403Forbidden,
                "The library role cannot edit book metadata.",
                "legivum.libraries.book_edit_forbidden"),
            LibraryBookMetadataStatus.RevisionConflict => Problem(
                StatusCodes.Status409Conflict,
                "The book metadata changed before this update was saved.",
                "legivum.catalog.metadata_revision_conflict"),
            _ => throw new InvalidOperationException(
                "The book metadata result is invalid."),
        };

    private static Task<IResult> ListPublishersAsync(
        Guid libraryId,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryNameService service,
        CancellationToken cancellationToken) =>
        ListNamesAsync(libraryId, CatalogNameKind.Publisher, context, actorAccessor, service, cancellationToken);

    private static Task<IResult> ListAuthorsAsync(
        Guid libraryId,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryNameService service,
        CancellationToken cancellationToken) =>
        ListNamesAsync(libraryId, CatalogNameKind.Author, context, actorAccessor, service, cancellationToken);

    private static async Task<IResult> ListNamesAsync(
        Guid libraryId,
        CatalogNameKind kind,
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        LibraryNameService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        return actor is null
            ? UnauthorizedProblem()
            : MapNameResult(
                kind,
                await service.ListAsync(actor.AccountId, libraryId, kind, cancellationToken));
    }

    private static Task<IResult> RenamePublishersAsync(
        Guid libraryId,
        RenameLibraryNamesRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryNameService service,
        CancellationToken cancellationToken) =>
        RenameNamesAsync(
            libraryId,
            CatalogNameKind.Publisher,
            request,
            context,
            antiforgery,
            actorAccessor,
            service,
            cancellationToken);

    private static Task<IResult> RenameAuthorsAsync(
        Guid libraryId,
        RenameLibraryNamesRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryNameService service,
        CancellationToken cancellationToken) =>
        RenameNamesAsync(
            libraryId,
            CatalogNameKind.Author,
            request,
            context,
            antiforgery,
            actorAccessor,
            service,
            cancellationToken);

    private static async Task<IResult> RenameNamesAsync(
        Guid libraryId,
        CatalogNameKind kind,
        RenameLibraryNamesRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        LibraryNameService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        return actor is null
            ? UnauthorizedProblem()
            : MapNameResult(
                kind,
                await service.RenameAsync(actor.AccountId, libraryId, kind, request, cancellationToken));
    }

    private static IResult MapNameResult(CatalogNameKind kind, LibraryNameResult result) =>
        result switch
        {
            { List: LibraryNameListResponse list } => TypedResults.Ok(list),
            { Renamed: RenameLibraryNamesResponse renamed } => TypedResults.Ok(renamed),
            { Status: LibraryNameStatus.Invalid } => Problem(
                StatusCodes.Status400BadRequest,
                kind == CatalogNameKind.Author
                    ? "The author names are invalid."
                    : "The publisher names are invalid.",
                kind == CatalogNameKind.Author
                    ? "legivum.libraries.author_names_invalid"
                    : "legivum.libraries.publisher_names_invalid"),
            { Status: LibraryNameStatus.NotFound } => Problem(
                StatusCodes.Status404NotFound,
                "The library was not found.",
                "legivum.libraries.not_found"),
            { Status: LibraryNameStatus.Forbidden } => Problem(
                StatusCodes.Status403Forbidden,
                "The library role cannot edit book metadata.",
                "legivum.libraries.book_edit_forbidden"),
            _ => throw new InvalidOperationException("The name result is invalid."),
        };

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

    private static async Task<IResult> GetLibraryAsync(
        Guid libraryId,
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

        LibraryListItemResponse? library = await service.GetAsync(
            actor.AccountId,
            libraryId,
            cancellationToken);
        return library is null
            ? Problem(
                StatusCodes.Status404NotFound,
                "The library was not found.",
                "legivum.libraries.not_found")
            : TypedResults.Ok(library);
    }

    private static async Task<IResult> CreateInvitationAsync(
        Guid libraryId,
        CreateLibraryInvitationRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required]
        string? idempotencyKey,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryInvitationManagementService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        if (libraryId == Guid.Empty ||
            !TryReadRequestId(context, idempotencyKey, out Guid requestId))
        {
            return InvitationProblem(
                StatusCodes.Status400BadRequest,
                "invitation_invalid");
        }

        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        CreateInvitationResult result = await service.CreateAsync(
            actor,
            libraryId,
            requestId,
            request.Role,
            cancellationToken);
        return result.Status switch
        {
            CreateInvitationStatus.Created => Results.Json(
                result.Invitation,
                statusCode: StatusCodes.Status201Created),
            CreateInvitationStatus.Invalid => InvitationProblem(
                StatusCodes.Status400BadRequest,
                "invitation_invalid"),
            CreateInvitationStatus.NotFound => LibraryNotFoundProblem(),
            CreateInvitationStatus.Forbidden => InvitationProblem(
                StatusCodes.Status403Forbidden,
                "invitation_forbidden"),
            CreateInvitationStatus.CredentialAlreadyIssued => InvitationProblem(
                StatusCodes.Status409Conflict,
                "invitation_credential_already_issued"),
            CreateInvitationStatus.IdempotencyConflict => Problem(
                StatusCodes.Status409Conflict,
                "The idempotency key was already used with different input.",
                "legivum.libraries.idempotency_conflict"),
            _ => throw new InvalidOperationException(
                "The invitation creation result is invalid."),
        };
    }

    private static async Task<IResult> ListInvitationsAsync(
        Guid libraryId,
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryInvitationManagementService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        int boundedLimit = limit ?? 25;
        if (libraryId == Guid.Empty || boundedLimit is < 1 or > 50)
        {
            return InvitationProblem(
                StatusCodes.Status400BadRequest,
                "invitation_cursor_invalid");
        }
        InvitationCursor? position = null;
        if (cursor is not null)
        {
            if (cursor.Length > 512 ||
                !InvitationCursorCodec.TryDecode(cursor, out InvitationCursor decoded))
            {
                return InvitationProblem(
                    StatusCodes.Status400BadRequest,
                    "invitation_cursor_invalid");
            }
            position = decoded;
        }

        ListInvitationsResult result = await service.ListAsync(
            actor,
            libraryId,
            boundedLimit,
            position,
            cancellationToken);
        return result.Status switch
        {
            ListInvitationsStatus.Found => TypedResults.Ok(result.Response),
            ListInvitationsStatus.NotFound => LibraryNotFoundProblem(),
            ListInvitationsStatus.Forbidden => InvitationProblem(
                StatusCodes.Status403Forbidden,
                "invitation_forbidden"),
            _ => throw new InvalidOperationException(
                "The invitation list result is invalid."),
        };
    }

    private static async Task<IResult> RevokeInvitationAsync(
        Guid libraryId,
        Guid invitationId,
        RevokeLibraryInvitationRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryInvitationManagementService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        RevokeInvitationResult result = await service.RevokeAsync(
            actor,
            libraryId,
            invitationId,
            request.ExpectedRevision,
            cancellationToken);
        return result switch
        {
            RevokeInvitationResult.Revoked => TypedResults.NoContent(),
            RevokeInvitationResult.Invalid => InvitationProblem(
                StatusCodes.Status400BadRequest,
                "invitation_invalid"),
            RevokeInvitationResult.NotFound => InvitationProblem(
                StatusCodes.Status404NotFound,
                "invitation_not_found"),
            RevokeInvitationResult.Forbidden => InvitationProblem(
                StatusCodes.Status403Forbidden,
                "invitation_forbidden"),
            RevokeInvitationResult.RevisionConflict => InvitationProblem(
                StatusCodes.Status409Conflict,
                "invitation_revision_conflict"),
            RevokeInvitationResult.NotPending => InvitationProblem(
                StatusCodes.Status409Conflict,
                "invitation_not_pending"),
            _ => throw new InvalidOperationException(
                "The invitation revoke result is invalid."),
        };
    }

    private static async Task<IResult> ListMembersAsync(
        Guid libraryId,
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryMemberManagementService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        int boundedLimit = limit ?? 25;
        if (libraryId == Guid.Empty || boundedLimit is < 1 or > 50)
        {
            return MemberProblem(StatusCodes.Status400BadRequest, "cursor_invalid");
        }
        MemberCursor? position = null;
        if (cursor is not null)
        {
            if (cursor.Length > 512 || !MemberCursorCodec.TryDecode(cursor, out MemberCursor decoded))
            {
                return MemberProblem(StatusCodes.Status400BadRequest, "cursor_invalid");
            }
            position = decoded;
        }

        ListMembersResult result = await service.ListAsync(
            actor,
            libraryId,
            boundedLimit,
            position,
            cancellationToken);
        return result.Status switch
        {
            ListMembersStatus.Found => TypedResults.Ok(result.Response),
            ListMembersStatus.NotFound => LibraryNotFoundProblem(),
            ListMembersStatus.Forbidden => MemberProblem(
                StatusCodes.Status403Forbidden,
                "forbidden"),
            _ => throw new InvalidOperationException("The member list result is invalid."),
        };
    }

    private static async Task<IResult> ChangeMemberRoleAsync(
        Guid libraryId,
        Guid accountId,
        ChangeLibraryMemberRoleRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryMemberManagementService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        MemberMutationResult result = await service.ChangeRoleAsync(
            actor,
            libraryId,
            accountId,
            request.Role,
            cancellationToken);
        return MemberMutationResponse(result);
    }

    private static async Task<IResult> RemoveMemberAsync(
        Guid libraryId,
        Guid accountId,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryMemberManagementService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        MemberMutationResult result = await service.RemoveAsync(
            actor,
            libraryId,
            accountId,
            cancellationToken);
        return MemberMutationResponse(result);
    }

    private static IResult MemberMutationResponse(MemberMutationResult result) =>
        result switch
        {
            MemberMutationResult.Succeeded => TypedResults.NoContent(),
            MemberMutationResult.Invalid => MemberProblem(
                StatusCodes.Status400BadRequest,
                "invalid"),
            MemberMutationResult.NotFound => MemberProblem(
                StatusCodes.Status404NotFound,
                "not_found"),
            MemberMutationResult.Forbidden => MemberProblem(
                StatusCodes.Status403Forbidden,
                "forbidden"),
            MemberMutationResult.OwnerProtected => MemberProblem(
                StatusCodes.Status409Conflict,
                "owner_protected"),
            _ => throw new InvalidOperationException("The member mutation result is invalid."),
        };

    private static async Task<IResult> AcceptInvitationAsync(
        AcceptLibraryInvitationRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] LibraryInvitationAcceptanceService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
        }
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(
            cancellationToken);
        if (actor is null)
        {
            return UnauthorizedProblem();
        }

        AcceptInvitationResult result = await service.AcceptExistingAsync(
            actor,
            request.Credential,
            ReadClientPartition(context),
            cancellationToken);
        return result.Status switch
        {
            AcceptInvitationStatus.Accepted => TypedResults.Ok(result.Membership),
            AcceptInvitationStatus.Invalid => InvitationProblem(
                StatusCodes.Status400BadRequest,
                "invitation_invalid"),
            AcceptInvitationStatus.AlreadyMember => InvitationProblem(
                StatusCodes.Status409Conflict,
                "already_member"),
            AcceptInvitationStatus.RateLimited => InvitationRateLimited(
                context,
                result.RetryAfter),
            _ => throw new InvalidOperationException(
                "The invitation acceptance result is invalid."),
        };
    }

    private static async Task<IResult> AcceptNewInvitationAsync(
        AcceptNewLibraryInvitationRequest request,
        HttpContext context,
        [FromServices] InvitationRequestOriginPolicy originPolicy,
        [FromServices] LibraryInvitationAcceptanceService service,
        [FromServices] IWebSessionResponseWriter sessionResponseWriter,
        [FromServices] IAntiforgery antiforgery,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!originPolicy.IsSameOrigin(context.Request))
        {
            return InvitationProblem(
                StatusCodes.Status403Forbidden,
                "cross_site_request_denied");
        }

        AcceptNewInvitationResult result = await service.AcceptNewAsync(
            request.Credential,
            request.Username,
            request.Password,
            ReadClientPartition(context),
            cancellationToken);
        if (result.Status == AcceptNewInvitationStatus.Accepted)
        {
            string csrfToken = sessionResponseWriter.Write(
                new WebSessionResponseContext(context, antiforgery),
                result.SessionToken,
                result.SessionExpiresAt);
            return TypedResults.Ok(new AcceptNewLibraryInvitationResponse(
                result.AccountId,
                result.Username,
                IsInstanceAdmin: false,
                result.LibraryId,
                result.Role,
                csrfToken));
        }

        return result.Status switch
        {
            AcceptNewInvitationStatus.Invalid => InvitationProblem(
                StatusCodes.Status400BadRequest,
                "invitation_invalid"),
            AcceptNewInvitationStatus.UsernameUnavailable => Problem(
                StatusCodes.Status409Conflict,
                "The username is unavailable.",
                "legivum.identity.username_unavailable"),
            AcceptNewInvitationStatus.AccountCreationNotAllowed => InvitationProblem(
                StatusCodes.Status403Forbidden,
                "account_creation_not_allowed"),
            AcceptNewInvitationStatus.RateLimited => InvitationRateLimited(
                context,
                result.RetryAfter),
            _ => throw new InvalidOperationException(
                "The new-account invitation result is invalid."),
        };
    }

    private static async Task<IResult> InspectInvitationAsync(
        InspectLibraryInvitationRequest request,
        HttpContext context,
        [FromServices] LibraryInvitationAcceptanceService service,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        InspectInvitationResult result = await service.InspectAsync(
            request.Credential,
            ReadClientPartition(context),
            cancellationToken);
        return result.Status switch
        {
            InspectInvitationStatus.Valid => TypedResults.Ok(result.Invitation),
            InspectInvitationStatus.Invalid => InvitationProblem(
                StatusCodes.Status400BadRequest,
                "invitation_invalid"),
            InspectInvitationStatus.RateLimited => InvitationRateLimited(
                context,
                result.RetryAfter),
            _ => throw new InvalidOperationException(
                "The invitation inspection result is invalid."),
        };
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
        if (!await ValidateCsrfAsync(context, antiforgery))
        {
            return InvalidCsrfProblem();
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
            request.IsVisibleOnProfile,
            request.PhoneCopyId,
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

    private static string ReadClientPartition(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static ProblemHttpResult InvitationRateLimited(
        HttpContext context,
        TimeSpan retryAfter)
    {
        int seconds = Math.Clamp((int)Math.Ceiling(retryAfter.TotalSeconds), 1, 60);
        context.Response.Headers.RetryAfter = seconds.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        return InvitationProblem(
            StatusCodes.Status429TooManyRequests,
            "invitation_rate_limited");
    }

    private static ProblemHttpResult InvitationProblem(
        int status,
        string suffix) =>
        Problem(
            status,
            "The invitation request could not be completed.",
            $"legivum.libraries.{suffix}");

    private static ProblemHttpResult MemberProblem(int status, string suffix) =>
        Problem(
            status,
            "The library member request could not be completed.",
            $"legivum.libraries.member_{suffix}");

    internal static async Task<bool> ValidateCsrfAsync(
        HttpContext context,
        IAntiforgery antiforgery)
    {
        // A bearer-authenticated request cannot be a cross-site forgery: the
        // browser never attaches an Authorization header on its own, and the
        // narrow CORS policy refuses the preflight from any other origin. The
        // bearer token is the only credential such a request carries.
        if (BearerCredentialPolicy.CarriesBearerCredential(
            context.Request.Headers.Authorization))
        {
            return true;
        }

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

    private sealed class WebSessionResponseContext(
        HttpContext context,
        IAntiforgery antiforgery) : IWebSessionResponseContext
    {
        public bool IsHttps => context.Request.IsHttps;

        public string Issue(
            string cookieName,
            string sessionToken,
            WebSessionCookieInstruction instruction)
        {
            Microsoft.Extensions.Primitives.StringValues existingCookies =
                context.Response.Headers.SetCookie;
            try
            {
                string csrfToken = antiforgery.GetAndStoreTokens(context).RequestToken ??
                    throw new InvalidOperationException(
                        "An antiforgery token could not be issued.");
                context.Response.Cookies.Append(
                    cookieName,
                    sessionToken,
                    new CookieOptions
                    {
                        HttpOnly = instruction.HttpOnly,
                        Secure = instruction.Secure,
                        SameSite = instruction.SameSiteStrict
                            ? SameSiteMode.Strict
                            : SameSiteMode.Unspecified,
                        Path = instruction.Path,
                        Expires = instruction.ExpiresAt,
                    });
                return csrfToken;
            }
            catch
            {
                context.Response.Headers.SetCookie = existingCookies;
                throw;
            }
        }
    }
}

internal sealed class LibrariesProblemDetails : ProblemDetails
{
    public required string Code { get; init; }

    public required string TraceId { get; init; }
}
