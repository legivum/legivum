using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Legivum.Modules.IdentityAccess.Features.PasswordReset;
using Legivum.Modules.IdentityAccess.Features.SetupCodes;
using Legivum.Modules.IdentityAccess.Features.SetupCompletion;
using Legivum.Modules.IdentityAccess.Features.SetupState;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace Legivum.Modules.IdentityAccess.Endpoints;

public static class IdentityAccessEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapIdentityAccessEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/setup/status", GetSetupStatusAsync)
            .WithName("getSetupStatus")
            .WithSummary("Check whether first administrator setup is required")
            .WithDescription(
                "Returns whether the instance still needs its first administrator, and whether " +
                "it wrote a setup code into its data folder that can be typed instead of a link.")
            .WithTags("Identity")
            .Produces<SetupStatusResponse>()
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status500InternalServerError, "application/problem+json");
        endpoints.MapPost("/api/v1/setup/complete", CompleteSetupAsync)
            .WithName("completeInstanceSetup")
            .WithSummary("Complete first administrator setup")
            .WithDescription(
                "Consumes a one-time setup credential and creates the first administrator session.")
            .WithTags("Identity")
            .Produces<CompleteSetupResponse>()
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status500InternalServerError, "application/problem+json");
        endpoints.MapPost("/api/v1/password-reset/complete", CompletePasswordResetAsync)
            .WithName("completePasswordReset")
            .WithSummary("Set a new password with a reset link")
            .WithDescription(
                "Consumes a one-time reset credential issued from the server console, replaces " +
                "the account password and ends every session of the account.")
            .WithTags("Identity")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status500InternalServerError, "application/problem+json");
        endpoints.MapPost("/api/v1/auth/login", LoginAsync)
            .WithName("loginWithLocalCredentials")
            .WithSummary("Sign in with a local account")
            .WithTags("Identity")
            .Produces<AuthenticatedAccountResponse>()
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json");
        endpoints.MapGet("/api/v1/auth/me", GetCurrentAccountAsync)
            .WithName("getCurrentAccount")
            .WithSummary("Get the current authenticated account")
            .WithTags("Identity")
            .Produces<AuthenticatedAccountResponse>()
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json");
        endpoints.MapPost("/api/v1/auth/logout", LogoutAsync)
            .WithName("logoutCurrentSession")
            .WithSummary("Revoke the current browser session")
            .WithTags("Identity")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<IdentityAccessProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json");
        return endpoints;
    }

    private static async Task<Ok<SetupStatusResponse>> GetSetupStatusAsync(
        HttpContext context,
        [FromServices] SetupStatusService service,
        [FromServices] IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        bool setupRequired = await service.IsSetupRequiredAsync(cancellationToken);
        return TypedResults.Ok(new SetupStatusResponse(
            setupRequired,
            AcceptsCode: setupRequired && SetupCodeFile.PathFrom(configuration) is not null));
    }

    private static async Task<Results<Ok<CompleteSetupResponse>, ProblemHttpResult>> CompleteSetupAsync(
        CompleteSetupRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IdentityAccessCookiePolicy cookiePolicy,
        [FromServices] SetupCompletionService service,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        SetupCompletionResult result = await service.CompleteAsync(
            request.Credential,
            request.Username,
            request.Password,
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            cancellationToken);
        if (result.Status == SetupCompletionStatus.RateLimited)
        {
            context.Response.Headers.RetryAfter = "60";
            return Problem(
                StatusCodes.Status429TooManyRequests,
                "Too many setup attempts.",
                "legivum.identity.setup_rate_limited");
        }
        if (result.Status != SetupCompletionStatus.Success)
        {
            return TypedResults.Problem(
                title: "Setup could not be completed.",
                statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "legivum.identity.setup_invalid",
                });
        }

        AppendSessionCookie(context, cookiePolicy, result.SessionToken, result.AbsoluteExpiresAt);
        string csrfToken = IssueCsrfToken(context, antiforgery);
        return TypedResults.Ok(new CompleteSetupResponse(
            result.AccountId,
            result.Username,
            IsInstanceAdmin: true,
            csrfToken));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> CompletePasswordResetAsync(
        CompletePasswordResetRequest request,
        HttpContext context,
        [FromServices] PasswordResetService service,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        PasswordResetStatus status = await service.CompleteAsync(
            request.Credential,
            request.Password,
            cancellationToken);
        if (status == PasswordResetStatus.RateLimited)
        {
            context.Response.Headers.RetryAfter = "60";
            return Problem(
                StatusCodes.Status429TooManyRequests,
                "Too many password reset attempts.",
                "legivum.identity.password_reset_rate_limited");
        }
        if (status == PasswordResetStatus.InvalidPassword)
        {
            // Checked before the credential is looked up, so it reveals
            // nothing about the link.
            return Problem(
                StatusCodes.Status400BadRequest,
                "The new password must be 12 to 128 characters.",
                "legivum.identity.password_reset_password_invalid");
        }
        if (status != PasswordResetStatus.Success)
        {
            // Unknown, expired, replaced and used links are indistinguishable.
            return Problem(
                StatusCodes.Status400BadRequest,
                "The password could not be reset.",
                "legivum.identity.password_reset_invalid");
        }

        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<AuthenticatedAccountResponse>, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IdentityAccessCookiePolicy cookiePolicy,
        [FromServices] LoginService service,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        LoginResult result = await service.LoginAsync(
            request.Username,
            request.Password,
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            cancellationToken);
        if (result.Status == LoginStatus.RateLimited)
        {
            context.Response.Headers.RetryAfter = "60";
            return Problem(
                StatusCodes.Status429TooManyRequests,
                "Too many sign-in attempts.",
                "legivum.identity.login_rate_limited");
        }
        if (result.Status != LoginStatus.Success)
        {
            return UnauthorizedProblem();
        }

        AppendSessionCookie(context, cookiePolicy, result.SessionToken, result.SessionExpiresAt);
        string csrfToken = IssueCsrfToken(context, antiforgery);
        return TypedResults.Ok(new AuthenticatedAccountResponse(
            result.AccountId,
            result.Username,
            result.IsInstanceAdmin,
            csrfToken));
    }

    private static async Task<Results<Ok<AuthenticatedAccountResponse>, ProblemHttpResult>> GetCurrentAccountAsync(
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] HttpContextAuthenticatedRequestActorAccessor actorAccessor,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        AuthenticatedSession? session = await actorAccessor.GetCurrentSessionAsync(cancellationToken);
        if (session is null)
        {
            return UnauthorizedProblem();
        }

        string csrfToken = BearerCredentialPolicy.CarriesBearerCredential(context.Request.Headers.Authorization)
            ? string.Empty
            : IssueCsrfToken(context, antiforgery);
        return TypedResults.Ok(new AuthenticatedAccountResponse(
            session.AccountId,
            session.Username,
            session.IsInstanceAdmin,
            csrfToken));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> LogoutAsync(
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] IdentityAccessCookiePolicy cookiePolicy,
        [FromServices] SessionService service,
        CancellationToken cancellationToken)
    {
        SetNoStore(context);
        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "The request could not be validated.",
                "legivum.identity.csrf_invalid");
        }

        AuthenticatedSession? session = await AuthenticateAsync(
            context,
            service,
            touch: false,
            cancellationToken);
        if (session is null)
        {
            DeleteSessionCookie(context, cookiePolicy);
            return TypedResults.NoContent();
        }

        await service.RevokeAsync(
            session.AccountId,
            session.SessionId,
            cancellationToken);
        DeleteSessionCookie(context, cookiePolicy);
        context.Response.Cookies.Delete(
            IdentityAccessDefaults.AntiforgeryCookieName,
            new CookieOptions
            {
                Secure = cookiePolicy.ShouldSecure(context.Request.IsHttps),
                SameSite = SameSiteMode.Strict,
                Path = "/",
            });
        return TypedResults.NoContent();
    }

    private static Task<AuthenticatedSession?> AuthenticateAsync(
        HttpContext context,
        SessionService service,
        bool touch,
        CancellationToken cancellationToken)
    {
        context.Request.Cookies.TryGetValue(
            IdentityAccessDefaults.SessionCookieName,
            out string? token);
        return service.AuthenticateAsync(token, touch, cancellationToken);
    }

    private static void AppendSessionCookie(
        HttpContext context,
        IdentityAccessCookiePolicy cookiePolicy,
        string token,
        DateTimeOffset expiresAt)
    {
        context.Response.Cookies.Append(
            IdentityAccessDefaults.SessionCookieName,
            token,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = cookiePolicy.ShouldSecure(context.Request.IsHttps),
                SameSite = SameSiteMode.Strict,
                Path = "/",
                Expires = expiresAt,
            });
    }

    private static void DeleteSessionCookie(
        HttpContext context,
        IdentityAccessCookiePolicy cookiePolicy)
    {
        context.Response.Cookies.Delete(
            IdentityAccessDefaults.SessionCookieName,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = cookiePolicy.ShouldSecure(context.Request.IsHttps),
                SameSite = SameSiteMode.Strict,
                Path = "/",
            });
    }

    private static string IssueCsrfToken(HttpContext context, IAntiforgery antiforgery) =>
        antiforgery.GetAndStoreTokens(context).RequestToken ??
            throw new InvalidOperationException("An antiforgery token could not be issued.");

    private static void SetNoStore(HttpContext context) =>
        context.Response.Headers.CacheControl = "no-store";

    private static ProblemHttpResult UnauthorizedProblem() =>
        Problem(
            StatusCodes.Status401Unauthorized,
            "Authentication is required.",
            "legivum.identity.unauthorized");

    private static ProblemHttpResult Problem(int status, string title, string code) =>
        TypedResults.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
            });
}

internal sealed record IdentityAccessCookiePolicy(bool ForceSecure)
{
    internal bool ShouldSecure(bool requestIsHttps) => ForceSecure || requestIsHttps;
}

internal sealed class IdentityAccessProblemDetails : ProblemDetails
{
    public required string Code { get; init; }

    public required string TraceId { get; init; }
}
