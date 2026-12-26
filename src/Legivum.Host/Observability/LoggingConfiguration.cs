using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Legivum.Host.Observability;

internal static class LoggingConfiguration
{
    private const string HostingDiagnosticsCategory =
        "Microsoft.AspNetCore.Hosting.Diagnostics";

    private const string ExceptionHandlerCategory =
        "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware";

    private const string EndpointMiddlewareCategory =
        "Microsoft.AspNetCore.Routing.EndpointMiddleware";

    private const string EfConnectionCategory =
        "Microsoft.EntityFrameworkCore.Database.Connection";

    // OpenIddict traces whole OAuth requests and responses at debug level,
    // which would put authorization codes, PKCE verifiers and access and
    // refresh tokens into the log pipeline. Legivum caps those categories so no
    // operator log level can turn that on; the security audit trail records the
    // same events without the credential values.
    private const string OpenIddictCategory = "OpenIddict";

    // The protocol library writes whole messages at trace level and tool
    // exceptions at error level; both can carry book data. The assistant module
    // logs each tool call by name and outcome instead.
    private const string ModelContextProtocolCategory = "ModelContextProtocol";

    internal static ILoggingBuilder AddLegivumLogging(
        this ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);

        logging.ClearProviders();
        logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
            options.JsonWriterOptions = new JsonWriterOptions
            {
                Indented = false,
            };
        });
        logging.AddFilter(HostingDiagnosticsCategory, LogLevel.None);
        logging.AddFilter(ExceptionHandlerCategory, LogLevel.None);
        logging.AddFilter(EndpointMiddlewareCategory, LogLevel.Warning);
        logging.AddFilter(EfConnectionCategory, LogLevel.None);
        logging.AddFilter(OpenIddictCategory, LogLevel.Warning);
        logging.AddFilter(ModelContextProtocolCategory, LogLevel.None);
        logging.Services.Configure<LoggerFactoryOptions>(options =>
        {
            options.ActivityTrackingOptions =
                ActivityTrackingOptions.TraceId |
                ActivityTrackingOptions.SpanId;
        });

        return logging;
    }
}
