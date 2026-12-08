using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// Every native grant is backed by a session record, so a bearer request carries
// the same actor shape as a cookie request and the security audit trail keeps
// one session identity per device. Revoking the record ends the device session
// even while an unexpired access token is still in flight.
internal sealed class NativeGrantSessionStore(
    LegivumDbContext database,
    TimeProvider timeProvider)
{
    // The stamp comes from the web session that authorized the grant, so a
    // password reset racing the authorization still ends the new device.
    internal async Task<Guid> CreateAsync(
        Guid accountId,
        Guid securityStamp,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        WebSession session = WebSession.CreateForNativeGrant(
            accountId,
            securityStamp,
            NativeClientRegistry.DeviceLabel,
            now,
            now.Add(NativeClientRegistry.RefreshTokenLifetime));
        database.Add(session);
        database.Add(SecurityAuditEvent.NativeAuthorizationGranted(
            accountId,
            session.Id,
            now));
        await database.SaveChangesAsync(cancellationToken);
        return session.Id;
    }

    internal async Task<NativeGrantSession?> FindActiveAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        return await (
            from session in database.Set<WebSession>().AsNoTracking()
            join account in database.Set<Account>().AsNoTracking()
                on session.AccountId equals account.Id
            where session.Id == sessionId &&
                session.TokenVersion == WebSession.NativeTokenVersion &&
                session.RevokedAt == null &&
                session.AbsoluteExpiresAt > now &&
                session.SecurityStamp == account.SecurityStamp &&
                account.Status == AccountStatus.Active
            select new NativeGrantSession(
                account.Id,
                session.Id,
                account.IsInstanceAdmin,
                account.Username,
                session.SecurityStamp))
            .SingleOrDefaultAsync(cancellationToken);
    }

    internal async Task RevokeAsync(
        Guid sessionId,
        string reason,
        CancellationToken cancellationToken)
    {
        WebSession? session = await database.Set<WebSession>()
            .SingleOrDefaultAsync(
                candidate => candidate.Id == sessionId &&
                    candidate.TokenVersion == WebSession.NativeTokenVersion &&
                    candidate.RevokedAt == null,
                cancellationToken);
        if (session is null)
        {
            return;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!session.Revoke(now))
        {
            return;
        }

        database.Add(SecurityAuditEvent.NativeGrantRevoked(
            session.AccountId,
            session.Id,
            reason,
            now));
        await database.SaveChangesAsync(cancellationToken);
    }
}

internal sealed record NativeGrantSession(
    Guid AccountId,
    Guid SessionId,
    bool IsInstanceAdmin,
    string Username,
    Guid SecurityStamp);
