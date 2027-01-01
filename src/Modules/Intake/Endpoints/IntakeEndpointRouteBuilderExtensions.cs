using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Intake.Endpoints;

public static class IntakeEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapIntakeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/intake/isbn/{isbn}", LookupIsbnAsync)
            .WithName("lookupIntakeIsbn")
            .WithSummary("Look up an ISBN for book intake")
            .WithDescription(
                "Returns an editable candidate from the local shared catalog or Open Library without writing catalog data.")
            .WithTags("Intake")
            .Produces<IsbnIntakeLookupResponse>()
            .Produces<IntakeProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<IntakeProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapGet("/api/v1/intake/books", SearchBooksAsync)
            .WithName("searchIntakeBooks")
            .WithSummary("Find books by words from their cover")
            .WithDescription(
                "Returns possible matches, best first, from the shared catalog and the configured book sources. Misread letters are tolerated and nothing is written. The status is Found, NotFound when every source answered without a match, or Unavailable when nothing was found but a source did not answer.")
            .WithTags("Intake")
            .Produces<BookTextSearchResponse>()
            .Produces<IntakeProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<IntakeProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        BookImportEndpoints.Map(endpoints);
        LibraryTakeBackEndpoints.Map(endpoints);
        return endpoints;
    }

    private static async Task<IResult> SearchBooksAsync(
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] BookTextSearchService search,
        CancellationToken cancellationToken,
        [FromQuery(Name = "text")] string text = "")
    {
        context.Response.Headers.CacheControl = "no-store";
        if (await actorAccessor.GetCurrentAsync(cancellationToken) is null)
        {
            return Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }
        if (string.IsNullOrWhiteSpace(text) || text.Length > BookText.MaximumInputLength)
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The search text is invalid.",
                "legivum.intake.text_invalid");
        }
        return TypedResults.Ok(await search.SearchAsync(text, cancellationToken));
    }

    private static async Task<IResult> LookupIsbnAsync(
        string isbn,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] IsbnIntakeLookupService lookup,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (await actorAccessor.GetCurrentAsync(cancellationToken) is null)
        {
            return Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                "legivum.identity.unauthorized");
        }
        if (!CatalogIsbnValidator.TryCanonicalize(isbn, out string canonicalIsbn))
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The ISBN is invalid.",
                "legivum.intake.isbn_invalid");
        }

        return TypedResults.Ok(await lookup.LookupAsync(
            canonicalIsbn,
            cancellationToken));
    }

    internal static ProblemHttpResult Problem(int status, string title, string code) =>
        TypedResults.Problem(
            statusCode: status,
            title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}

public sealed class IntakeProblemDetails : ProblemDetails
{
    public required string Code { get; init; }
    public required string TraceId { get; init; }
}
