using System.Net;
using Legivum.BuildingBlocks.Security;
using Microsoft.Extensions.Configuration;

namespace Legivum.Host.Security;

internal static class InsecureLoopbackOAuthPolicy
{
    internal const string ConfigurationKey = "LEGIVUM_ALLOW_INSECURE_LOOPBACK_OAUTH";

    internal static bool Resolve(IConfiguration configuration, Uri canonicalOrigin)
    {
        bool allowLoopback = configuration.GetValue<bool>(ConfigurationKey);
        bool allowExplicitHttp = configuration.GetValue<bool>(
            CanonicalOriginPolicy.InsecureHttpConfigurationKey);
        if (!allowLoopback && !allowExplicitHttp)
        {
            return false;
        }

        if (canonicalOrigin.Scheme != Uri.UriSchemeHttp ||
            (!allowExplicitHttp && !IsLoopback(canonicalOrigin.Host)) ||
            (allowExplicitHttp && !IsLoopback(canonicalOrigin.Host) &&
                !IsPrivateNetworkAddress(canonicalOrigin.Host)))
        {
            throw new InvalidOperationException(
                "Insecure OAuth transport is inconsistent with the canonical origin.");
        }
        return true;
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(host, out IPAddress? address) && IPAddress.IsLoopback(address));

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
