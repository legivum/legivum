using System.Text;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Legivum.Host.Health;

internal static class HealthEndpointMiddleware
{
    private const string LivePath = "/health/live";
    private const string ReadyPath = "/health/ready";
    private const string ReadyTag = "ready";
    private const string JsonContentType =
        "application/json; charset=utf-8";

    private static readonly byte[] HealthyBody =
        Encoding.UTF8.GetBytes("""{"status":"healthy"}""");

    private static readonly byte[] UnhealthyBody =
        Encoding.UTF8.GetBytes("""{"status":"unhealthy"}""");

    internal static IApplicationBuilder UseLegivumHealthEndpoints(
        this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(HandleAsync);
    }

    private static async Task HandleAsync(
        HttpContext context,
        RequestDelegate next)
    {
        bool isLive = string.Equals(
            context.Request.Path.Value,
            LivePath,
            StringComparison.Ordinal);
        bool isReady = string.Equals(
            context.Request.Path.Value,
            ReadyPath,
            StringComparison.Ordinal);

        if (!isLive && !isReady)
        {
            await next(context);
            return;
        }

        SetNoCacheHeaders(context.Response);

        if (HttpMethods.IsGet(context.Request.Method) ||
            HttpMethods.IsHead(context.Request.Method))
        {
            bool healthy = isLive || await IsReadyAsync(context);
            await WriteStatusAsync(context, healthy);
            return;
        }

        context.Response.StatusCode =
            StatusCodes.Status405MethodNotAllowed;
        context.Response.ContentLength = 0;
        context.Response.Headers.Allow = "GET, HEAD";
    }

    private static async Task<bool> IsReadyAsync(
        HttpContext context)
    {
        var healthChecks = context.RequestServices
            .GetRequiredService<HealthCheckService>();
        var report = await healthChecks.CheckHealthAsync(
            registration => registration.Tags.Contains(
                ReadyTag,
                StringComparer.Ordinal),
            context.RequestAborted);

        return report.Status == HealthStatus.Healthy;
    }

    private static async Task WriteStatusAsync(
        HttpContext context,
        bool healthy)
    {
        byte[] body = healthy
            ? HealthyBody
            : UnhealthyBody;
        context.Response.StatusCode = healthy
            ? StatusCodes.Status200OK
            : StatusCodes.Status503ServiceUnavailable;
        context.Response.ContentType = JsonContentType;
        context.Response.ContentLength = body.Length;

        if (HttpMethods.IsHead(context.Request.Method))
        {
            return;
        }

        await context.Response.Body.WriteAsync(
            body,
            context.RequestAborted);
    }

    private static void SetNoCacheHeaders(
        HttpResponse response)
    {
        response.Headers.CacheControl = "no-store, no-cache";
        response.Headers.Pragma = "no-cache";
        response.Headers.Expires =
            "Thu, 01 Jan 1970 00:00:00 GMT";
    }
}
