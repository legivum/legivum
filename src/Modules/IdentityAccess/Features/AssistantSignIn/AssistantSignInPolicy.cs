using Legivum.BuildingBlocks.Security;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.Extensions.Configuration;
using OpenIddict.Abstractions;

namespace Legivum.Modules.IdentityAccess.Features.AssistantSignIn;

// Whether assistants on the web can sign in here, and the two identifiers they
// have to agree on. Both come from the operator's configured origin, never from
// a request header, and only an HTTPS origin qualifies: codes and tokens travel
// over the open internet.
internal sealed class AssistantSignInPolicy(IConfiguration configuration)
{
    internal static readonly TimeSpan RefreshTokenIdleLifetime = TimeSpan.FromDays(30);

    // offline_access is the standard marker for a refresh token; it opens no
    // further data.
    internal static readonly string[] GrantableScopes =
        [.. AssistantPermissions.All, OpenIddictConstants.Scopes.OfflineAccess];

    private readonly Uri origin = CanonicalOriginPolicy.Resolve(configuration);

    internal bool IsEnabled => origin.Scheme == Uri.UriSchemeHttps;

    // Without a trailing slash, everywhere: clients compare it as text.
    internal string Issuer => origin.GetLeftPart(UriPartial.Authority);

    internal string Resource => Issuer + AssistantEndpoint.Path;

    internal string ResourceMetadataAddress =>
        $"{Issuer}{ResourceMetadataPath}{AssistantEndpoint.Path}";

    internal const string ResourceMetadataPath = "/.well-known/oauth-protected-resource";
    internal const string ServerMetadataPath = "/.well-known/oauth-authorization-server";

    internal static bool IsAssistantClient(string? clientId) =>
        clientId is not null && clientId.StartsWith("https://", StringComparison.Ordinal);
}
