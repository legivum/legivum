using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// A fresh self-hosted deployment must be able to sign in from Android with no
// administrative step beyond running the one-shot migrator. This provisioner is
// therefore idempotent: it creates the registration when it is missing and
// rewrites it back onto the allowlist when it has drifted.
internal sealed partial class NativeClientProvisioner(
    IOpenIddictApplicationManager applications,
    IOpenIddictScopeManager scopes,
    ILogger<NativeClientProvisioner> logger)
{
    internal async Task EnsureAsync(CancellationToken cancellationToken)
    {
        await EnsureScopeAsync(cancellationToken);

        object? existing = await applications.FindByClientIdAsync(
            NativeClientRegistry.ClientId,
            cancellationToken);
        OpenIddictApplicationDescriptor descriptor = NativeClientRegistry.CreateDescriptor();
        if (existing is null)
        {
            await applications.CreateAsync(descriptor, cancellationToken);
            NativeClientRegistered(NativeClientRegistry.ClientId);
            return;
        }

        // UpdateAsync replaces the stored descriptor wholesale, so a widened
        // permission set, an extra redirect URI or an injected client secret is
        // removed rather than merged.
        await applications.UpdateAsync(existing, descriptor, cancellationToken);
        NativeClientReconciled(NativeClientRegistry.ClientId);
    }

    private async Task EnsureScopeAsync(CancellationToken cancellationToken)
    {
        var descriptor = new OpenIddictScopeDescriptor
        {
            Name = NativeClientRegistry.ApiScope,
            DisplayName = "Legivum library API",
        };
        descriptor.Resources.Add(NativeClientRegistry.ApiResource);

        object? existing = await scopes.FindByNameAsync(
            NativeClientRegistry.ApiScope,
            cancellationToken);
        if (existing is null)
        {
            await scopes.CreateAsync(descriptor, cancellationToken);
            return;
        }

        await scopes.UpdateAsync(existing, descriptor, cancellationToken);
    }

    [LoggerMessage(
        EventId = 4201,
        Level = LogLevel.Information,
        Message = "Registered the native OAuth client {ClientId}.")]
    private partial void NativeClientRegistered(string clientId);

    [LoggerMessage(
        EventId = 4202,
        Level = LogLevel.Information,
        Message = "Reconciled the native OAuth client {ClientId} with its allowlist.")]
    private partial void NativeClientReconciled(string clientId);
}
