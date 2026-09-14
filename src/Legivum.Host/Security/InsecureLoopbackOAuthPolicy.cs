using System.Net;
using Microsoft.Extensions.Configuration;

namespace Legivum.Host.Security;

internal static class InsecureLoopbackOAuthPolicy
{
    internal const string ConfigurationKey = "LEGIVUM_ALLOW_INSECURE_LOOPBACK_OAUTH";

    internal static bool Resolve(IConfiguration configuration, Uri canonicalOrigin)
    {
        if (!configuration.GetValue<bool>(ConfigurationKey))
        {
            return false;
        }

        if (canonicalOrigin.Scheme != Uri.UriSchemeHttp || !IsLoopback(canonicalOrigin.Host))
        {
            throw new InvalidOperationException(
                "Insecure OAuth transport can only be enabled for a loopback HTTP origin.");
        }
        return true;
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(host, out IPAddress? address) && IPAddress.IsLoopback(address));
}
