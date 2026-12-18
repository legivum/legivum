using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.Authentication;

internal sealed class SessionService(
    LegivumDbContext database,
    TimeProvider timeProvider)
{
    private const short TokenVersion = 1;
    private static readonly TimeSpan IdleLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(5);

    internal async Task<AuthenticatedSession?> AuthenticateAsync(
        string? token,
        bool touch,
        CancellationToken cancellationToken)
    {
        if (!TryHashToken(token, out byte[]? tokenHash))
        {
            return null;
        }

        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            SessionRecord? record = await (
                from session in database.Set<WebSession>()
                join account in database.Set<Account>()
                    on session.AccountId equals account.Id
                where session.TokenVersion == TokenVersion &&
                    session.TokenHash == tokenHash &&
                    session.RevokedAt == null &&
                    session.IdleExpiresAt > now &&
                    session.AbsoluteExpiresAt > now &&
                    session.SecurityStamp == account.SecurityStamp &&
                    account.Status == AccountStatus.Active
                select new SessionRecord(session, account))
                .SingleOrDefaultAsync(cancellationToken);
            if (record is null)
            {
                return null;
            }

            if (touch &&
                now - record.Session.LastSeenAt >= TouchInterval &&
                record.Session.Touch(now, IdleLifetime))
            {
                await database.SaveChangesAsync(cancellationToken);
            }

            return new AuthenticatedSession(
                record.Account.Id,
                record.Account.Username,
                record.Account.IsInstanceAdmin,
                record.Session.Id,
                record.Session.SecurityStamp);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(tokenHash);
        }
    }

    internal async Task<bool> RevokeAsync(
        Guid accountId,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        WebSession? session = await database.Set<WebSession>()
            .SingleOrDefaultAsync(
                candidate => candidate.Id == sessionId &&
                    candidate.AccountId == accountId &&
                    candidate.RevokedAt == null,
                cancellationToken);
        if (session is null)
        {
            return false;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!session.Revoke(now))
        {
            return false;
        }
        database.Add(SecurityAuditEvent.LogoutSucceeded(accountId, sessionId, now));
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static bool TryHashToken(string? token, out byte[]? hash)
    {
        hash = null;
        const string prefix = "v1.";
        if (token is null || !token.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            byte[] secret = WebEncoders.Base64UrlDecode(token[prefix.Length..]);
            if (secret.Length != 32)
            {
                CryptographicOperations.ZeroMemory(secret);
                return false;
            }
            hash = SHA256.HashData(secret);
            CryptographicOperations.ZeroMemory(secret);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed record SessionRecord(WebSession Session, Account Account);
}

internal sealed record AuthenticatedSession(
    Guid AccountId,
    string Username,
    bool IsInstanceAdmin,
    Guid SessionId,
    Guid SecurityStamp);
