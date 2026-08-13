using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.Catalog.Endpoints;

public static class CatalogEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/catalog/editions", SearchSharedEditionsAsync)
            .WithName("searchSharedCatalogEditions")
            .WithSummary("Search shared catalog editions")
            .WithDescription(
                "Returns bounded shared bibliographic metadata without library or copy presence.")
            .WithTags("Catalog")
            .Produces<SharedCatalogEditionSearchResponse>()
            .Produces<CatalogProblemDetails>(
                StatusCodes.Status400BadRequest,
                "application/problem+json")
            .Produces<CatalogProblemDetails>(
                StatusCodes.Status401Unauthorized,
                "application/problem+json");
        return endpoints;
    }

    private static async Task<IResult> SearchSharedEditionsAsync(
        [FromQuery] string? query,
        [FromQuery] int? limit,
        HttpContext context,
        [FromServices] IAuthenticatedRequestActorAccessor actorAccessor,
        [FromServices] ISharedCatalogEditionSearchReader reader,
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

        SharedCatalogEditionSearchQuery search;
        try
        {
            search = SharedCatalogEditionSearchQuery.Create(
                query,
                limit ?? SharedCatalogEditionSearchQuery.DefaultLimit);
        }
        catch (ArgumentException)
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The shared catalog search is invalid.",
                "legivum.catalog.search_invalid");
        }

        IReadOnlyList<SharedCatalogEditionSearchItem> items =
            await reader.SearchAsync(search, cancellationToken);
        return TypedResults.Ok(new SharedCatalogEditionSearchResponse(items));
    }

    private static ProblemHttpResult Problem(
        int status,
        string title,
        string code) =>
        TypedResults.Problem(
            statusCode: status,
            title: title,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
            });
}

public sealed class CatalogProblemDetails : ProblemDetails
{
    public required string Code { get; init; }
    public required string TraceId { get; init; }
}
