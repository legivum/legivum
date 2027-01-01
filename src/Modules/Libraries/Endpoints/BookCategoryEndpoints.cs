using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Features.Categories;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Libraries.Endpoints;

internal static class BookCategoryEndpoints
{
    private const string Categories = "/api/v1/libraries/{libraryId:guid}/categories";

    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        Describe(endpoints.MapGet(Categories, ListAsync), "listLibraryCategories", "List the categories of a library")
            .WithDescription("Returns every category with its parent and its number of books, by name. Every member may see them.")
            .Produces<LibraryCategoryListResponse>();
        DescribeChange(endpoints.MapPost(Categories, CreateAsync), "createLibraryCategory", "Create a category")
            .WithDescription("Without books at first, at the top or under another one. Refused when a category of the library has the name, or below the fourth level.")
            .Produces<LibraryCategoryResponse>(StatusCodes.Status201Created)
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        DescribeChange(endpoints.MapPut(Categories + "/{categoryId:guid}", ChangeCategoryAsync), "changeLibraryCategory", "Change a category")
            .WithDescription("Sets its name and the common subject it stands for, if any, and with parent the category it lies under. Its books and the categories below it stay in it. Refused when another category of the library has the name, when it would lie under itself, or below the fourth level.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        DescribeChange(endpoints.MapDelete(Categories + "/{categoryId:guid}", RemoveAsync), "removeLibraryCategory", "Remove a category")
            .WithDescription("Its books stay in the library, and the categories below it move one level up. Succeeds when there is no such category.")
            .Produces(StatusCodes.Status204NoContent);
        DescribeChange(endpoints.MapPost(Categories + "/change-books", ChangeBooksAsync), "changeBookCategories", "Change the categories of several books")
            .WithDescription("Gives categories to at most 100 books, or takes them away. Repeating the request changes nothing more.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
        const string book = "/api/v1/libraries/{libraryId:guid}/catalog-entries/{catalogEntryId:guid}/categories";
        Describe(endpoints.MapGet(book, ReadBookAsync), "getBookCategories", "Get the categories of a book")
            .Produces<BookCategoryListResponse>();
        DescribeChange(endpoints.MapPut(book, SetForBookAsync), "setBookCategories", "Set the categories of a book")
            .WithDescription("Replaces all of them, at most 10. A name the library lacks becomes a new category; case and accents do not matter.")
            .Produces<BookCategoryListResponse>()
            .Produces<LibrariesProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json");
    }

    private static RouteHandlerBuilder Describe(RouteHandlerBuilder builder, string name, string summary) =>
        builder
            .WithName(name)
            .WithSummary(summary)
            .WithTags("Libraries", "Catalog")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");

    private static RouteHandlerBuilder DescribeChange(RouteHandlerBuilder builder, string name, string summary) =>
        Describe(builder, name, summary)
            .Produces<LibrariesProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<LibrariesProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json");

    private static Task<IResult> ListAsync(
        Guid libraryId,
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        BookCategoryService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, null, actorAccessor,
            accountId => service.ListAsync(accountId, libraryId, cancellationToken), cancellationToken);

    private static Task<IResult> ReadBookAsync(
        Guid libraryId,
        Guid catalogEntryId,
        HttpContext context,
        IAuthenticatedRequestActorAccessor actorAccessor,
        BookCategoryService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, null, actorAccessor,
            accountId => service.ReadBookAsync(accountId, libraryId, catalogEntryId, cancellationToken), cancellationToken);

    private static Task<IResult> SetForBookAsync(
        Guid libraryId,
        Guid catalogEntryId,
        SetBookCategoriesRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        BookCategoryService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.SetForBookAsync(accountId, libraryId, catalogEntryId, request, cancellationToken), cancellationToken);

    private static Task<IResult> ChangeBooksAsync(
        Guid libraryId,
        ChangeBookCategoriesRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        BookCategoryService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.ChangeForBooksAsync(accountId, libraryId, request, cancellationToken), cancellationToken);

    private static Task<IResult> CreateAsync(
        Guid libraryId,
        CreateLibraryCategoryRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        BookCategoryService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.CreateAsync(accountId, libraryId, request, cancellationToken), cancellationToken);

    private static Task<IResult> ChangeCategoryAsync(
        Guid libraryId,
        Guid categoryId,
        ChangeLibraryCategoryRequest request,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        BookCategoryService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.ChangeCategoryAsync(accountId, libraryId, categoryId, request, cancellationToken), cancellationToken);

    private static Task<IResult> RemoveAsync(
        Guid libraryId,
        Guid categoryId,
        HttpContext context,
        IAntiforgery antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        BookCategoryService service,
        CancellationToken cancellationToken) =>
        RunAsync(context, antiforgery, actorAccessor,
            accountId => service.RemoveAsync(accountId, libraryId, categoryId, cancellationToken), cancellationToken);

    // Requests that change something bring the antiforgery service.
    private static async Task<IResult> RunAsync(
        HttpContext context,
        IAntiforgery? antiforgery,
        IAuthenticatedRequestActorAccessor actorAccessor,
        Func<Guid, Task<BookCategoryResult>> run,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (antiforgery is not null &&
            !await LibrariesEndpointRouteBuilderExtensions.ValidateCsrfAsync(context, antiforgery))
        {
            return Problem(StatusCodes.Status400BadRequest, "The request could not be validated.", "legivum.libraries.csrf_invalid");
        }
        AuthenticatedRequestActor? actor = await actorAccessor.GetCurrentAsync(cancellationToken);
        if (actor is null)
        {
            return Problem(StatusCodes.Status401Unauthorized, "Authentication is required.", "legivum.identity.unauthorized");
        }
        return await run(actor.AccountId) switch
        {
            { Library: LibraryCategoryListResponse library } => TypedResults.Ok(library),
            { Book: BookCategoryListResponse book } => TypedResults.Ok(book),
            { Created: LibraryCategoryResponse created } => TypedResults.Json(created, statusCode: StatusCodes.Status201Created),
            { Status: BookCategoryStatus.Ok } => TypedResults.NoContent(),
            { Status: BookCategoryStatus.Invalid } => Problem(
                StatusCodes.Status400BadRequest, "The categories are invalid.", "legivum.libraries.categories_invalid"),
            { Status: BookCategoryStatus.NotFound } => Problem(
                StatusCodes.Status404NotFound, "The library, book or category was not found.", "legivum.libraries.category_not_found"),
            { Status: BookCategoryStatus.Forbidden } => Problem(
                StatusCodes.Status403Forbidden, "The library role cannot edit book metadata.", "legivum.libraries.book_edit_forbidden"),
            { Status: BookCategoryStatus.NameTaken } => Problem(
                StatusCodes.Status409Conflict, "Another category has this name.", "legivum.libraries.category_name_taken"),
            { Status: BookCategoryStatus.TooMany } => Problem(
                StatusCodes.Status409Conflict, "A book has at most 10 categories and a library 200.", "legivum.libraries.too_many_categories"),
            { Status: BookCategoryStatus.UnderItself } => Problem(
                StatusCodes.Status409Conflict, "A category cannot lie under itself.", "legivum.libraries.category_under_itself"),
            { Status: BookCategoryStatus.TooDeep } => Problem(
                StatusCodes.Status409Conflict, "Categories have at most 4 levels.", "legivum.libraries.category_too_deep"),
            _ => throw new InvalidOperationException("The category result is invalid."),
        };
    }

    private static ProblemHttpResult Problem(int status, string title, string code) =>
        TypedResults.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
