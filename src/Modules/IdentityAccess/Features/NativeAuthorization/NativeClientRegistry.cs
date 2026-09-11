using OpenIddict.Abstractions;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// The single first-party Android client. Legivum is not a general purpose
// authorization server: there is no dynamic client registration and no second
// client, so the whole registration is a constant that the migrator can assert.
internal static class NativeClientRegistry
{
    internal const string ClientId = "legivum-android";
    internal const string DisplayName = "Legivum for Android";

    // RFC 8252 private-use URI scheme, reverse-domain qualified, matched
    // exactly. Verified HTTPS App Links are separate future hardening.
    internal const string RedirectUri = "io.github.legivum.mobile:/oauth2redirect";

    // One narrow, domain-named resource scope. No openid, profile or email
    // scope is registered: the native client reads and writes the Legivum API
    // and receives no identity token.
    internal const string ApiScope = "legivum.api";
    internal const string ApiResource = "legivum-api";

    // offline_access is the standard OAuth marker that asks for a refresh
    // token; it grants no additional data access.
    internal static readonly string[] GrantableScopes =
    [
        ApiScope,
        OpenIddictConstants.Scopes.OfflineAccess,
    ];

    internal const string DeviceLabel = "Android";

    internal static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan AuthorizationCodeLifetime = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(30);

    // A rotated refresh token is dead the instant it is replaced. Choosing zero
    // explicitly rather than inheriting a default means a replayed token is
    // always a compromise signal and never a tolerated retry.
    internal static readonly TimeSpan RefreshTokenReuseLeeway = TimeSpan.Zero;

    // Exactly the endpoints, grants, response type and scope the Android client
    // needs. Implicit, password, client-credentials and device flows are absent
    // on purpose, and so is every endpoint the client does not call.
    internal static readonly string[] Permissions =
    [
        OpenIddictConstants.Permissions.Endpoints.Authorization,
        OpenIddictConstants.Permissions.Endpoints.Revocation,
        OpenIddictConstants.Permissions.Endpoints.Token,
        OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
        OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
        OpenIddictConstants.Permissions.ResponseTypes.Code,
        OpenIddictConstants.Permissions.Prefixes.Scope + ApiScope,
    ];

    internal static readonly string[] Requirements =
    [
        OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange,
    ];

    internal static OpenIddictApplicationDescriptor CreateDescriptor()
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ApplicationType = OpenIddictConstants.ApplicationTypes.Native,
            ClientId = ClientId,
            // A public client holds no secret: PKCE is the proof of possession.
            ClientSecret = null,
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ConsentType = OpenIddictConstants.ConsentTypes.Implicit,
            DisplayName = DisplayName,
        };
        descriptor.RedirectUris.Add(new Uri(RedirectUri, UriKind.Absolute));
        foreach (string permission in Permissions)
        {
            descriptor.Permissions.Add(permission);
        }
        foreach (string requirement in Requirements)
        {
            descriptor.Requirements.Add(requirement);
        }
        return descriptor;
    }
}
