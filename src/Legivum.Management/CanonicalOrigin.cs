using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.Extensions.Configuration;

namespace Legivum.Management;

internal static class CanonicalOrigin
{
    internal static Uri Resolve(IConfiguration configuration) =>
        CanonicalOriginPolicy.Resolve(configuration);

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

    // The credential travels in the fragment, which browsers never send to the
    // server or write to access logs.
    internal static string CreatePasswordResetLink(
        Uri origin,
        PasswordResetLinkCredential credential)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(credential);
        var resetUri = new UriBuilder(new Uri(origin, "reset-password"))
        {
            Fragment = $"token=v{credential.Version}.{credential.Token}",
        };
        return resetUri.Uri.AbsoluteUri;
    }
}
