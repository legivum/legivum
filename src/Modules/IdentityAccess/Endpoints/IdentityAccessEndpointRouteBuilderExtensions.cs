using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.SetupCompletion;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Legivum.Modules.IdentityAccess.Endpoints;

public static class IdentityAccessEndpointRouteBuilderExtensions
{
    private const string SessionCookieName = "legivum_session";

    public static IEndpointRouteBuilder MapIdentityAccessEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/v1/setup/complete", CompleteSetupAsync)
            .WithName("completeInstanceSetup")
            .WithSummary("Complete first administrator setup")
            .WithDescription(
                "Consumes a one-time setup credential and creates the first administrator session.")
            .WithTags("Identity")
            .Produces<CompleteSetupResponse>()
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status500InternalServerError, "application/problem+json");
        return endpoints;
    }

    private static async Task<Results<Ok<CompleteSetupResponse>, ProblemHttpResult>> CompleteSetupAsync(
        CompleteSetupRequest request,
        HttpContext context,
        [FromServices] SetupCompletionService service,
        CancellationToken cancellationToken)
    {
        SetupCompletionResult? result = await service.CompleteAsync(
            request.Credential,
            request.Username,
            request.Password,
            cancellationToken);
        if (result is null)
        {
            return TypedResults.Problem(
                title: "Setup could not be completed.",
                statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "legivum.identity.setup_invalid",
                });
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Response.Cookies.Append(
            SessionCookieName,
            $"v1.{result.SessionToken}",
            new CookieOptions
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                Expires = result.AbsoluteExpiresAt,
            });
        return TypedResults.Ok(new CompleteSetupResponse(
            result.AccountId,
            result.Username,
            IsInstanceAdmin: true));
    }
}

internal sealed class IdentityAccessProblemDetails : ProblemDetails
{
    public required string Code { get; init; }

    public required string TraceId { get; init; }
}
