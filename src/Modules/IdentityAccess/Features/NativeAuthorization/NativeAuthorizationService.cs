using System.Security.Claims;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// Turns an authenticated browser session at the authorization endpoint into the
// principal OpenIddict serialises into an authorization code, and turns a
// refresh-token principal back into a fresh one. All protocol validation —
// PKCE, redirect matching, permission and scope enforcement, code single-use
// and refresh rotation — is OpenIddict's; this type only decides *who* the
// grant belongs to and what the Legivum API needs to see.
internal sealed class NativeAuthorizationService(
    LegivumDbContext database,
    NativeGrantSessionStore sessions,
    TimeProvider timeProvider)
{
    // Carries the Legivum device session across the whole grant family. It is
    // destined for the access token so the API can resolve and revoke the
    // device without a second lookup table.
    internal const string SessionClaimType = "legivum:sid";

    internal async Task<ClaimsPrincipal> CreateGrantPrincipalAsync(
        Guid accountId,
        Guid securityStamp,
        IEnumerable<string> scopes,
        CancellationToken cancellationToken)
    {
        Guid sessionId = await sessions.CreateAsync(
            accountId,
            securityStamp,
            cancellationToken);
        return BuildPrincipal(accountId, sessionId, scopes);
    }

    internal static ClaimsPrincipal RenewGrantPrincipal(
        NativeGrantSession session,
        IEnumerable<string> scopes) =>
        BuildPrincipal(session.AccountId, session.SessionId, scopes);

    internal async Task RecordTokenIssuedAsync(
        Guid accountId,
        Guid sessionId,
        string reason,
        CancellationToken cancellationToken)
    {
        database.Add(SecurityAuditEvent.NativeTokenIssued(
            accountId,
            sessionId,
            reason,
            timeProvider.GetUtcNow()));
        await database.SaveChangesAsync(cancellationToken);
    }

    internal async Task<Guid?> FindActiveAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        bool active = await database.Set<Account>()
            .AsNoTracking()
            .AnyAsync(
                account => account.Id == accountId && account.Status == AccountStatus.Active,
                cancellationToken);
        return active ? accountId : null;
    }

    internal static Guid? ReadSessionId(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        string? value = principal.FindFirstValue(SessionClaimType);
        return Guid.TryParse(value, out Guid sessionId) ? sessionId : null;
    }

    internal static Guid? ReadAccountId(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        string? value = principal.FindFirstValue(OpenIddictConstants.Claims.Subject);
        return Guid.TryParse(value, out Guid accountId) ? accountId : null;
    }

    private static ClaimsPrincipal BuildPrincipal(
        Guid accountId,
        Guid sessionId,
        IEnumerable<string> scopes)
    {
        var identity = new ClaimsIdentity(
            authenticationType: OpenIddictConstants.TokenTypeHints.AccessToken,
            nameType: OpenIddictConstants.Claims.Subject,
            roleType: OpenIddictConstants.Claims.Role);
        identity.SetClaim(OpenIddictConstants.Claims.Subject, accountId.ToString());
        identity.SetClaim(SessionClaimType, sessionId.ToString());

        var principal = new ClaimsPrincipal(identity);
        // The grant is restricted to the one narrow API scope plus the standard
        // offline_access marker that makes OpenIddict issue a refresh token.
        // Nothing widens it here: an openid, profile or email scope asked for
        // by a client is dropped rather than granted.
        principal.SetScopes(scopes.Intersect(
            NativeClientRegistry.GrantableScopes,
            StringComparer.Ordinal));
        principal.SetResources(NativeClientRegistry.ApiResource);
        principal.SetDestinations(static claim => claim.Type switch
        {
            OpenIddictConstants.Claims.Subject or SessionClaimType =>
                [OpenIddictConstants.Destinations.AccessToken],
            _ => [],
        });
        return principal;
    }
}
