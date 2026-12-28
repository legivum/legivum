using System.Net;
using Legivum.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Legivum.Modules.Assistants.Features;

// Assistants are programs, not pages. A browser announces itself with an
// Origin header, and only this instance's own pages may use it here. Over
// plain HTTP the address must also be one the operator allowed: this computer,
// the configured private-network address, or any address of the home where the
// operator opened all of them. That refuses a foreign host name pointed at this
// server, and a key sent in the clear to any other address.
internal sealed class AssistantOriginPolicy(IConfiguration configuration)
{
    internal bool IsAllowed(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Uri ownOrigin = CanonicalOriginPolicy.ResolveForRequest(
            configuration,
            request.Host.Host,
            request.Host.Port);
        if (request.Headers.Origin.Count > 0 &&
            (request.Headers.Origin.Count != 1 ||
             !string.Equals(
                 request.Headers.Origin[0],
                 ownOrigin.GetLeftPart(UriPartial.Authority),
                 StringComparison.Ordinal)))
        {
            return false;
        }

        return ownOrigin.Scheme == Uri.UriSchemeHttps ||
            string.Equals(request.Host.Host, ownOrigin.Host, StringComparison.OrdinalIgnoreCase) ||
            IsLoopback(request.Host.Host);
    }

    private static bool IsLoopback(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(host.Trim('[', ']'), out IPAddress? address) && IPAddress.IsLoopback(address));
}
