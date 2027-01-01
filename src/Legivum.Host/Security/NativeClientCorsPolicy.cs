using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Host.Security;

// The Capacitor shell serves the bundled web assets from a fixed local origin
// and calls the remote instance cross-origin. That is the only cross-origin
// caller Legivum grants, and it is granted the narrowest useful policy:
//
//  * exactly one origin, matched in full — no wildcard, no port range, no LAN
//    or subdomain pattern;
//  * no credentials, so the browser never attaches or accepts the session
//    cookie across the boundary and the grant cannot be turned into a CSRF or
//    cookie-exfiltration path;
//  * only the bearer API surface. The OAuth protocol endpoints are driven by
//    the native AppAuth client, never by browser script, so they are outside
//    the policy entirely.
//
// Of the answers it may read two headers more than any page: where something new
// is, and the server's time, as a phone's clock can be fast.
internal static class NativeClientCorsPolicy
{
    internal const string Name = "legivum-native-bearer";
    internal const string BundledClientOrigin = "https://localhost";
    internal const string ProtectedApiPrefix = "/api/v1";

    internal static IServiceCollection AddNativeClientCors(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddCors(options => options.AddPolicy(Name, policy => policy
            .WithOrigins(BundledClientOrigin)
            .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
            .WithHeaders("Authorization", "Content-Type", "Idempotency-Key")
            .WithExposedHeaders("Date", "Location")
            .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));
        return services;
    }
}
