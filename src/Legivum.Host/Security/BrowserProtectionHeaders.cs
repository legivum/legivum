namespace Legivum.Host.Security;

// Tells browsers two things about every answer: no page of another site may
// show Legivum inside a frame, where it could trick a reader into clicking, and
// a file is only what its content type says. X-Frame-Options repeats the first
// for browsers that do not know frame-ancestors.
internal static class BrowserProtectionHeaders
{
    internal const string FramePolicy = "frame-ancestors 'none'";

    internal static IApplicationBuilder UseBrowserProtectionHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Use(static (context, next) =>
        {
            // At the last moment, because the exception handler clears the
            // headers that were set before the failure.
            context.Response.OnStarting(static state =>
            {
                IHeaderDictionary headers = ((HttpContext)state).Response.Headers;
                headers.ContentSecurityPolicy = FramePolicy;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                return Task.CompletedTask;
            }, context);
            return next(context);
        });
    }
}
