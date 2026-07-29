using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Legivum.Host.Observability;

internal sealed partial class SafeExceptionHandler(
    ILogger<SafeExceptionHandler> logger,
    IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    private const string UnexpectedErrorCode =
        "legivum.system.unexpected";

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception _,
        CancellationToken cancellationToken)
    {
        const int statusCode =
            StatusCodes.Status500InternalServerError;
        string traceId =
            Activity.Current?.Id ?? httpContext.TraceIdentifier;

        LogUnexpectedRequest(
            logger,
            statusCode,
            UnexpectedErrorCode,
            traceId);

        httpContext.Response.StatusCode = statusCode;
        return await problemDetailsService.TryWriteAsync(
            new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = new ProblemDetails
                {
                    Status = statusCode,
                },
            });
    }

    [LoggerMessage(
        EventId = 5000,
        EventName = "UnexpectedRequest",
        Level = LogLevel.Error,
        Message = "Request failed with status {StatusCode}, error code {ErrorCode}, and trace {TraceId}.")]
    private static partial void LogUnexpectedRequest(
        ILogger logger,
        int statusCode,
        string errorCode,
        string traceId);
}
