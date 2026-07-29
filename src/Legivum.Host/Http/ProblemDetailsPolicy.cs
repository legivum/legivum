using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;

namespace Legivum.Host.Http;

internal static class ProblemDetailsPolicy
{
    private const string CodeExtension = "code";
    private const string TraceIdExtension = "traceId";

    internal static void Customize(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        var status = problem.Status ?? context.HttpContext.Response.StatusCode;

        problem.Status = status;
        problem.Instance ??= context.HttpContext.Request.Path;
        problem.Extensions.TryAdd(CodeExtension, GetCode(status));
        problem.Extensions.TryAdd(
            TraceIdExtension,
            Activity.Current?.Id ?? context.HttpContext.TraceIdentifier);

        if (status >= StatusCodes.Status500InternalServerError)
        {
            problem.Detail = null;
            problem.Extensions.Remove("exception");
        }
    }

    private static string GetCode(int statusCode) =>
        statusCode switch
        {
            StatusCodes.Status404NotFound => "legivum.http.not_found",
            StatusCodes.Status500InternalServerError => "legivum.system.unexpected",
            _ => $"legivum.http.status_{statusCode}",
        };
}
