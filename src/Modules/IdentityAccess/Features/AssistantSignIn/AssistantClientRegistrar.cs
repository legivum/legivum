using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Legivum.Modules.IdentityAccess.Features.AssistantSignIn;

// Hands a checked metadata document to OpenIddict as an ordinary registration,
// so the framework's own rules decide on redirect addresses, PKCE, grants,
// scopes and resources. The registration allows exactly what an assistant
// needs; nothing in the document can widen it.
internal sealed class AssistantClientRegistrar(
    LegivumDbContext database,
    IOpenIddictApplicationManager applications,
    AssistantSignInPolicy policy)
{
    internal async Task EnsureAsync(ClientMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        OpenIddictApplicationDescriptor wanted = CreateDescriptor(metadata);
        object? existing = await applications.FindByClientIdAsync(metadata.ClientId, cancellationToken);
        if (existing is null)
        {
            try
            {
                await applications.CreateAsync(wanted, cancellationToken);
            }
            catch (DbUpdateException)
            {
                // A parallel request registered the same client first.
                database.ChangeTracker.Clear();
            }
            return;
        }

        var stored = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(stored, existing, cancellationToken);
        if (stored.ApplicationType == wanted.ApplicationType &&
            stored.DisplayName == wanted.DisplayName &&
            stored.ClientSecret is null &&
            stored.RedirectUris.SetEquals(wanted.RedirectUris) &&
            stored.Permissions.SetEquals(wanted.Permissions) &&
            stored.Requirements.SetEquals(wanted.Requirements))
        {
            return;
        }

        try
        {
            await applications.UpdateAsync(existing, wanted, cancellationToken);
        }
        catch (OpenIddictExceptions.ConcurrencyException)
        {
            database.ChangeTracker.Clear();
        }
    }

    private OpenIddictApplicationDescriptor CreateDescriptor(ClientMetadata metadata)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            // Native lets a loopback address use any port (RFC 8252 7.3).
            ApplicationType = metadata.IsNative
                ? OpenIddictConstants.ApplicationTypes.Native
                : OpenIddictConstants.ApplicationTypes.Web,
            ClientId = metadata.ClientId,
            ClientSecret = null,
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            DisplayName = metadata.Name,
        };
        descriptor.RedirectUris.UnionWith(metadata.RedirectUris);
        descriptor.Permissions.UnionWith(
        [
            OpenIddictConstants.Permissions.Endpoints.Authorization,
            OpenIddictConstants.Permissions.Endpoints.Revocation,
            OpenIddictConstants.Permissions.Endpoints.Token,
            OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
            OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
            OpenIddictConstants.Permissions.ResponseTypes.Code,
            OpenIddictConstants.Permissions.Prefixes.Resource + policy.Resource,
            .. AssistantPermissions.All.Select(permission =>
                OpenIddictConstants.Permissions.Prefixes.Scope + permission),
        ]);
        descriptor.Requirements.Add(
            OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange);
        return descriptor;
    }
}
