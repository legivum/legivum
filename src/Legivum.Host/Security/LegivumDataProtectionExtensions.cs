using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Host.Security;

// Persists the ASP.NET Core Data Protection key ring to a fixed runtime path
// under a stable application name. The key ring protects antiforgery tokens and
// other Data-Protection payloads; it does NOT protect the opaque, server-issued
// web session token, whose validity is bound to its database record. The runtime
// image pre-creates the directory owned by UID 1654 and Compose mounts a
// persistent named volume there, so the keys survive container replacement and
// restarts.
//
// The path is fixed on purpose and is deliberately NOT read from configuration:
// no environment variable, command-line argument, or appsettings entry can
// redirect the key ring away from the mounted named volume. Tests that need a
// writable temporary directory redirect the persistence target through an
// explicit composition seam that runtime configuration cannot reach — the Host
// build's `configureForTests` hook or a WebApplicationFactory test-services
// registration — which re-runs `PersistKeysToFileSystem` after this default and
// therefore wins. Production has no such seam.
internal static class LegivumDataProtectionExtensions
{
    internal const string ApplicationName = "Legivum";
    internal const string KeyRingPath =
        "/var/lib/legivum/data-protection-keys";

    internal static IServiceCollection AddLegivumDataProtection(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services
            .AddDataProtection()
            .SetApplicationName(ApplicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(KeyRingPath));

        return services;
    }
}
