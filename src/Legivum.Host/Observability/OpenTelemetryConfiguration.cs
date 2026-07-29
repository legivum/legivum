using Microsoft.Extensions.Configuration;

namespace Legivum.Host.Observability;

internal sealed record OpenTelemetryConfiguration(
    bool Enabled,
    Uri? Endpoint)
{
    private const string EnabledKey =
        "Observability:OpenTelemetry:Enabled";

    private const string EndpointKey =
        "OTEL_EXPORTER_OTLP_ENDPOINT";

    private const string MissingEndpointMessage =
        "OpenTelemetry OTLP endpoint is required when telemetry export is enabled.";

    private const string InvalidEndpointMessage =
        "OpenTelemetry OTLP endpoint must be an absolute HTTP or HTTPS URI without user information, query, or fragment.";

    internal static OpenTelemetryConfiguration From(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (!configuration.GetValue<bool>(EnabledKey))
        {
            return new OpenTelemetryConfiguration(false, null);
        }

        string? endpointValue = configuration[EndpointKey];
        if (string.IsNullOrWhiteSpace(endpointValue))
        {
            throw new InvalidOperationException(MissingEndpointMessage);
        }

        if (!TryCreateEndpoint(endpointValue, out var endpoint))
        {
            throw new InvalidOperationException(InvalidEndpointMessage);
        }

        return new OpenTelemetryConfiguration(true, endpoint);
    }

    private static bool TryCreateEndpoint(
        string value,
        out Uri? endpoint)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out endpoint))
        {
            return false;
        }

        bool supportedScheme =
            endpoint.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
            endpoint.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

        return supportedScheme &&
            !string.IsNullOrWhiteSpace(endpoint.Host) &&
            string.IsNullOrEmpty(endpoint.UserInfo) &&
            string.IsNullOrEmpty(endpoint.Query) &&
            string.IsNullOrEmpty(endpoint.Fragment);
    }
}
