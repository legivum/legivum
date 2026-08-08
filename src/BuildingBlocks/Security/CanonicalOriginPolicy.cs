using Microsoft.Extensions.Configuration;

namespace Legivum.BuildingBlocks.Security;

public static class CanonicalOriginPolicy
{
    public const string ConfigurationKey = "LEGIVUM_ORIGIN";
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
            !IsAllowedScheme(origin))
        {
            throw new InvalidOperationException("The canonical origin is invalid.");
        }

        return origin;
    }

    private static bool IsAllowedScheme(Uri origin) =>
        string.Equals(origin.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
        (string.Equals(origin.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && origin.IsLoopback);
}
