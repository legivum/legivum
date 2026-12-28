using System.Net;
using System.Net.Sockets;

namespace Legivum.BuildingBlocks.Security;

/// <summary>
/// Tells the addresses a device has inside a home from those of the internet: a
/// private IP address, a name without a dot, or a name under an ending that
/// public DNS never answers. A page from the internet cannot make a browser
/// send one of these as the address of the page itself.
/// </summary>
public static class HomeNetworkAddress
{
    private static readonly string[] HomeEndings =
        [".local", ".lan", ".home", ".home.arpa", ".internal"];

    public static bool Matches(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        if (IPAddress.TryParse(host.Trim('[', ']'), out IPAddress? address))
        {
            return IsPrivate(address);
        }

        return Uri.CheckHostName(host) == UriHostNameType.Dns &&
            (!host.Contains('.', StringComparison.Ordinal) ||
             HomeEndings.Any(ending => host.EndsWith(ending, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return address.IsIPv6UniqueLocal || address.IsIPv6LinkLocal;
        }

        byte[] bytes = address.GetAddressBytes();
        return bytes[0] == 10 ||
            (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
            (bytes[0] == 192 && bytes[1] == 168) ||
            // Shared address space, which private networks such as Tailscale use.
            (bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
    }
}
