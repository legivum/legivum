using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Host.Security;

// Persists the ASP.NET Core Data Protection key ring to a fixed runtime path
// under a stable application name. The key ring protects antiforgery tokens and
// any other protected payloads; if it is lost, every issued cookie and token is
// invalidated. The runtime image pre-creates the directory owned by UID 1654 and
// Compose mounts a persistent named volume there, so the keys survive container
// replacement and restarts. The path is configurable only so tests can redirect
// it to a writable temporary directory.
internal static class LegivumDataProtectionExtensions
{
    internal const string ApplicationName = "Legivum";
    internal const string DefaultKeyRingPath =
        "/var/lib/legivum/data-protection-keys";
    internal const string KeyRingPathConfigurationKey =
        "Legivum:DataProtection:KeyRingPath";

    internal static IServiceCollection AddLegivumDataProtection(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        string? configuredPath = configuration[KeyRingPathConfigurationKey];
        string keyRingPath = string.IsNullOrWhiteSpace(configuredPath)
            ? DefaultKeyRingPath
            : configuredPath;

        services
            .AddDataProtection()
            .SetApplicationName(ApplicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(keyRingPath));

        return services;
    }
}
