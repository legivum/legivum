using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.Extensions.Configuration;

namespace Legivum.Management;

internal static class CanonicalOrigin
{
    private const string ConfigurationKey = "LEGIVUM_ORIGIN";

    internal static Uri Resolve(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string? value = configuration[ConfigurationKey];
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

    internal static string CreateSetupLink(
        Uri origin,
        SetupLinkCredential credential)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(credential);
        var setupUri = new UriBuilder(new Uri(origin, "setup"))
        {
            Fragment = $"token=v{credential.Version}.{credential.Token}",
        };
        return setupUri.Uri.AbsoluteUri;
    }

    private static bool IsAllowedScheme(Uri origin) =>
        string.Equals(origin.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
        (string.Equals(origin.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && origin.IsLoopback);
}
