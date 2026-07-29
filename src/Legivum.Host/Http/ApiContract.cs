using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Legivum.Host.Http;

internal static class ApiContract
{
    internal const string DocumentName = "v1";
    internal const string Name = "Legivum";
    internal const string Version = "v1";

    internal static void MapApiContract(this WebApplication app)
    {
        app.MapOpenApi("/openapi/{documentName}.json")
            .ExcludeFromDescription();

        app.MapGet("/api/v1", GetApiRoot)
            .WithName("getApiRoot")
            .WithSummary("Get API contract metadata")
            .WithDescription(
                "Returns the stable name and major version of the Legivum API.")
            .WithTags("System")
            .Produces<ApiRootResponse>()
            .Produces<ApiProblemDetails>(
                StatusCodes.Status500InternalServerError,
                "application/problem+json");
    }

    private static Ok<ApiRootResponse> GetApiRoot() =>
        TypedResults.Ok(new ApiRootResponse(Name, Version));
}

internal sealed record ApiRootResponse(string Name, string ApiVersion);

internal sealed class ApiProblemDetails : ProblemDetails
{
    public required string Code { get; init; }

    public required string TraceId { get; init; }
}
