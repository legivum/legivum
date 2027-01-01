using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Legivum.Modules.Assistants.Endpoints;

internal static class ProgramProblems
{
    internal const string ContentType = "application/problem+json";

    internal static ProblemHttpResult Create(int status, string title, string code) =>
        TypedResults.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = $"legivum.programs.{code}" });

    internal static Task WriteAsync(HttpContext context, int status, string title, string code) =>
        Create(status, title, code).ExecuteAsync(context);
}

internal sealed class ProgramProblemDetails : ProblemDetails
{
    public required string Code { get; init; }
    public required string TraceId { get; init; }
}
