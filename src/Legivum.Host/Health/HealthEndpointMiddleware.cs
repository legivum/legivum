using System.Text;

namespace Legivum.Host.Health;

internal static class HealthEndpointMiddleware
{
    private const string LivePath = "/health/live";
    private const string JsonContentType =
        "application/json; charset=utf-8";

    private static readonly byte[] HealthyBody =
        Encoding.UTF8.GetBytes("""{"status":"healthy"}""");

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
        if (!string.Equals(
            context.Request.Path.Value,
            LivePath,
            StringComparison.Ordinal))
        {
            await next(context);
            return;
        }

        SetNoCacheHeaders(context.Response);

        if (HttpMethods.IsGet(context.Request.Method) ||
            HttpMethods.IsHead(context.Request.Method))
        {
            await WriteHealthyAsync(context);
            return;
        }

        context.Response.StatusCode =
            StatusCodes.Status405MethodNotAllowed;
        context.Response.ContentLength = 0;
        context.Response.Headers.Allow = "GET, HEAD";
    }

    private static async Task WriteHealthyAsync(
        HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = JsonContentType;
        context.Response.ContentLength = HealthyBody.Length;

        if (HttpMethods.IsHead(context.Request.Method))
        {
            return;
        }

        await context.Response.Body.WriteAsync(
            HealthyBody,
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
