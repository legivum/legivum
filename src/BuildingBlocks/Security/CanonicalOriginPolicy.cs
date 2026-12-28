using System.Net;
using Microsoft.Extensions.Configuration;

namespace Legivum.BuildingBlocks.Security;

public static class CanonicalOriginPolicy
{
    public const string ConfigurationKey = "LEGIVUM_ORIGIN";
    public const string InsecureHttpConfigurationKey = "LEGIVUM_ALLOW_INSECURE_HTTP";
    public const string HomeAddressesConfigurationKey = "LEGIVUM_HOME_ADDRESSES";
    public const string DefaultOrigin = "http://127.0.0.1:8080";

    public static Uri Resolve(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string? configured = configuration[ConfigurationKey];
        string value = configured ?? DefaultOrigin;
        if (string.IsNullOrWhiteSpace(value) || value != value.Trim())
        {
            throw new InvalidOperationException("The canonical origin is invalid.");
        }
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? origin) ||
            !string.IsNullOrEmpty(origin.UserInfo) ||
            !string.IsNullOrEmpty(origin.Query) ||
            !string.IsNullOrEmpty(origin.Fragment) ||
            origin.AbsolutePath != "/" ||
            origin.Port <= 0 ||
            !IsAllowedScheme(origin, IsEnabled(configuration[InsecureHttpConfigurationKey])))
        {
            throw new InvalidOperationException("The canonical origin is invalid.");
        }

        return origin;
    }

    /// <summary>
    /// The origin a request may call its own. It is the configured one, except
    /// where a home server opens Legivum under whatever address it has in the
    /// home: then it is the address the browser used, if that is one of a home.
    /// </summary>
    public static Uri ResolveForRequest(
        IConfiguration configuration,
        string? host,
        int? port)
    {
        Uri canonical = Resolve(configuration);
        if (canonical.Scheme == Uri.UriSchemeHttps ||
            !IsEnabled(configuration[InsecureHttpConfigurationKey]) ||
            !IsEnabled(configuration[HomeAddressesConfigurationKey]) ||
            !HomeNetworkAddress.Matches(host))
        {
            return canonical;
        }

        return new UriBuilder(Uri.UriSchemeHttp, host, port ?? 80).Uri;
    }

    private static bool IsAllowedScheme(Uri origin, bool allowInsecureHttp) =>
        string.Equals(origin.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
        (string.Equals(origin.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            (origin.IsLoopback || (allowInsecureHttp && IsPrivateNetworkAddress(origin.Host))));

    private static bool IsEnabled(string? value) =>
        bool.TryParse(value, out bool enabled) && enabled;

    private static bool IsPrivateNetworkAddress(string host)
    {
        if (!IPAddress.TryParse(host, out IPAddress? address) ||
            address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return false;
        }

        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 10 ||
            (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
            (bytes[0] == 192 && bytes[1] == 168);
    }
}
