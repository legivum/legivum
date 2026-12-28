using Legivum.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace Legivum.Modules.Libraries.Features.Invitations;

internal sealed class InvitationRequestOriginPolicy(IConfiguration configuration)
{
    internal bool IsSameOrigin(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string ownOrigin = CanonicalOriginPolicy
            .ResolveForRequest(configuration, request.Host.Host, request.Host.Port)
            .GetLeftPart(UriPartial.Authority);
        StringValues origins = request.Headers.Origin;
        if (origins.Count != 1 ||
            !string.Equals(origins[0], ownOrigin, StringComparison.Ordinal))
        {
            return false;
        }

        StringValues fetchSites = request.Headers["Sec-Fetch-Site"];
        return fetchSites.Count == 0 ||
            (fetchSites.Count == 1 &&
             string.Equals(fetchSites[0], "same-origin", StringComparison.Ordinal));
    }
}
