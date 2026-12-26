using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.AccessKeys;

internal sealed class AccessKeyService(
    LegivumDbContext database,
    PasswordConfirmation passwordConfirmation,
    AccessKeyHasher hasher,
    TimeProvider timeProvider)
{
    internal const int MaximumActiveKeys = 20;
    private const int MaximumListedKeys = 50;
    private static readonly int[] AllowedLifetimesInDays = [7, 30, 90, 365];

    internal async Task<IReadOnlyList<AccessKeyResponse>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        List<ListedKey> keys = await (
            from key in database.Set<AccessKey>().AsNoTracking()
            join account in database.Set<Account>().AsNoTracking()
                on key.AccountId equals account.Id
            where key.AccountId == accountId
            let active = key.RevokedAt == null &&
                key.SecurityStamp == account.SecurityStamp &&
                key.ExpiresAt > now
            // Working keys come first, so ended ones can never push a key that
            // still opens the library off the list.
            orderby active descending, key.CreatedAt descending, key.Id descending
            select new ListedKey(key, account.SecurityStamp))
            .Take(MaximumListedKeys)
            .ToListAsync(cancellationToken);
        return [.. keys.Select(item => ToResponse(item.Key, item.SecurityStamp, now))];
    }

    internal async Task<AccessKeyCreation> CreateAsync(
        AuthenticatedSession session,
        CreateAccessKeyRequest request,
        string clientPartition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        if (!AccessKey.TryNormalizeName(request.Name, out string name) ||
            !AssistantPermissions.TryNormalize(request.Permissions, out IReadOnlyList<string> permissions) ||
            !AllowedLifetimesInDays.Contains(request.ExpiresInDays))
        {
            return AccessKeyCreation.Failed(AccessKeyCreationStatus.Invalid);
        }

        // A key outlives the session that makes it, so an unattended or stolen
        // session alone must not be enough.
        PasswordConfirmationResult confirmed = await passwordConfirmation.ConfirmAsync(
            session,
            request.Password,
            clientPartition,
            cancellationToken);
        if (confirmed != PasswordConfirmationResult.Confirmed)
        {
            return AccessKeyCreation.Failed(
                confirmed == PasswordConfirmationResult.RateLimited
                    ? AccessKeyCreationStatus.RateLimited
                    : AccessKeyCreationStatus.WrongPassword);
        }

        (string publicId, byte[] secret) = AccessKeyToken.Generate();
        byte[] secretHash = await hasher.HashAsync(publicId, secret, cancellationToken);
        string token = AccessKeyToken.Format(
            publicId,
            secret,
            await hasher.SealAsync(publicId, secret, cancellationToken));
        CryptographicOperations.ZeroMemory(secret);

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Serializes key creation of one account, so the limit holds.
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM identity.accounts WHERE id = {session.AccountId} FOR UPDATE",
            cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        int active = await database.Set<AccessKey>().CountAsync(
            key => key.AccountId == session.AccountId &&
                key.RevokedAt == null &&
                key.SecurityStamp == session.SecurityStamp &&
                key.ExpiresAt > now,
            cancellationToken);
        if (active >= MaximumActiveKeys)
        {
            return AccessKeyCreation.Failed(AccessKeyCreationStatus.LimitReached);
        }

        // The stamp comes from the session: a password reset that races this
        // request leaves a key that is already dead.
        AccessKey key = AccessKey.Create(
            session.AccountId,
            session.SecurityStamp,
            publicId,
            secretHash,
            name,
            permissions,
            now,
            now.AddDays(request.ExpiresInDays));
        database.Add(key);
        database.Add(SecurityAuditEvent.AccessKeyCreated(
            session.AccountId,
            session.SessionId,
            key.Id,
            key.Permissions,
            now));
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new AccessKeyCreation(
            AccessKeyCreationStatus.Created,
            new CreatedAccessKeyResponse(ToResponse(key, session.SecurityStamp, now), token));
    }

    internal async Task<bool> RevokeAsync(
        AuthenticatedSession session,
        Guid keyId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        DateTimeOffset now = timeProvider.GetUtcNow();
        AccessKey? key = await database.Set<AccessKey>().SingleOrDefaultAsync(
            candidate => candidate.Id == keyId && candidate.AccountId == session.AccountId,
            cancellationToken);
        if (key is null)
        {
            return false;
        }
        if (key.Revoke(now))
        {
            database.Add(SecurityAuditEvent.AccessKeyRevoked(
                session.AccountId,
                session.SessionId,
                key.Id,
                key.Permissions,
                now));
            await database.SaveChangesAsync(cancellationToken);
        }

        // Revoking a key twice leaves it revoked; a retry is not an error.
        return true;
    }

    private static AccessKeyResponse ToResponse(
        AccessKey key,
        Guid accountSecurityStamp,
        DateTimeOffset now) =>
        new(
            key.Id,
            key.Name,
            $"{AccessKeyToken.Prefix}{key.PublicId[..6]}…",
            key.Permissions,
            key.RevokedAt is not null || key.SecurityStamp != accountSecurityStamp
                ? "Revoked"
                : key.ExpiresAt <= now ? "Expired" : "Active",
            key.CreatedAt,
            key.ExpiresAt,
            key.LastUsedAt);

    private sealed record ListedKey(AccessKey Key, Guid SecurityStamp);
}

internal enum AccessKeyCreationStatus
{
    Created,
    Invalid,
    WrongPassword,
    RateLimited,
    LimitReached,
}

internal sealed record AccessKeyCreation(
    AccessKeyCreationStatus Status,
    CreatedAccessKeyResponse? Created)
{
    internal static AccessKeyCreation Failed(AccessKeyCreationStatus status) => new(status, null);
}
