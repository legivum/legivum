using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Features.AccessKeys;
using Legivum.Modules.IdentityAccess.Features.AssistantSignIn;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using OpenIddict.Validation.AspNetCore;

namespace Legivum.Modules.IdentityAccess.Endpoints;

// The two credentials an assistant can hold: a personal key, or a token from
// signing in. Their shapes do not overlap, so each goes to one verifier only.
internal sealed class HttpContextAssistantAuthenticator(
    IHttpContextAccessor httpContextAccessor,
    AccessKeyAuthenticator keys,
    AssistantConnectionService connections,
    AssistantSignInPolicy policy) : IAssistantAuthenticator
{
    public string? ResourceMetadataAddress =>
        policy.IsEnabled ? policy.ResourceMetadataAddress : null;

    public async Task<AssistantActor?> AuthenticateAsync(
        string credential,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (credential.StartsWith(AccessKeyToken.Prefix, StringComparison.Ordinal))
        {
            return await keys.AuthenticateAsync(credential, cancellationToken);
        }
        if (!policy.IsEnabled || httpContextAccessor.HttpContext is not { } context)
        {
            return null;
        }

        AuthenticateResult result = await context.AuthenticateAsync(
            OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        return result.Principal is { } principal
            ? await connections.AuthenticateAsync(principal, cancellationToken)
            : null;
    }
}
