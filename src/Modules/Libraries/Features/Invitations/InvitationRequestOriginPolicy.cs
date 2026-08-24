using Legivum.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace Legivum.Modules.Libraries.Features.Invitations;

internal sealed class InvitationRequestOriginPolicy(IConfiguration configuration)
{
    private readonly string _canonicalOrigin =
        CanonicalOriginPolicy.Resolve(configuration)
            .GetLeftPart(UriPartial.Authority);

    internal bool IsSameOrigin(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        StringValues origins = request.Headers.Origin;
        if (origins.Count != 1 ||
            !string.Equals(origins[0], _canonicalOrigin, StringComparison.Ordinal))
        {
            return false;
        }

        StringValues fetchSites = request.Headers["Sec-Fetch-Site"];
        return fetchSites.Count == 0 ||
            (fetchSites.Count == 1 &&
             string.Equals(fetchSites[0], "same-origin", StringComparison.Ordinal));
    }
}
