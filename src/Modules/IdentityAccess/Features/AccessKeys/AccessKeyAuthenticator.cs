using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.AccessKeys;

internal sealed class AccessKeyAuthenticator(
    LegivumDbContext database,
    AccessKeyHasher hasher,
    TimeProvider timeProvider)
{
    private static readonly TimeSpan LastUsedPrecision = TimeSpan.FromMinutes(1);

    internal async Task<string?> RecognizeAsync(
        string credential,
        CancellationToken cancellationToken)
    {
        if (!AccessKeyToken.TryParse(credential, out string publicId, out byte[] secret, out byte[] seal))
        {
            return null;
        }

        byte[] expected = await hasher.SealAsync(publicId, secret, cancellationToken);
        CryptographicOperations.ZeroMemory(secret);
        return CryptographicOperations.FixedTimeEquals(expected, seal) ? $"key:{publicId}" : null;
    }

    internal async Task<AssistantActor?> AuthenticateAsync(
        string credential,
        CancellationToken cancellationToken)
    {
        if (!AccessKeyToken.TryParse(credential, out string publicId, out byte[] secret, out _))
        {
            return null;
        }

        byte[] presentedHash = await hasher.HashAsync(publicId, secret, cancellationToken);
        CryptographicOperations.ZeroMemory(secret);
        DateTimeOffset now = timeProvider.GetUtcNow();
        // Every condition is read now; nothing about a key is cached, so a
        // revoked key or a closed account stops at the next call.
        KeyRow? row = await (
            from key in database.Set<AccessKey>().AsNoTracking()
            join account in database.Set<Account>().AsNoTracking()
                on key.AccountId equals account.Id
            where key.PublicId == publicId &&
                key.HashVersion == AccessKey.CurrentHashVersion &&
                key.RevokedAt == null &&
                key.ExpiresAt > now &&
                key.SecurityStamp == account.SecurityStamp &&
                account.Status == AccountStatus.Active
            select new KeyRow(key.Id, key.AccountId, key.SecretHash, key.Permissions, key.LastUsedAt))
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null ||
            !CryptographicOperations.FixedTimeEquals(row.SecretHash, presentedHash))
        {
            return null;
        }

        await RecordUseAsync(row, now, cancellationToken);
        return new AssistantActor(
            row.AccountId,
            AssistantCredentialKind.AccessKey,
            row.Id,
            row.Permissions);
    }

    private async Task RecordUseAsync(
        KeyRow row,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (row.LastUsedAt is DateTimeOffset lastUsed && now - lastUsed < LastUsedPrecision)
        {
            return;
        }

        int updated = await database.Set<AccessKey>()
            .Where(key => key.Id == row.Id && key.LastUsedAt == row.LastUsedAt && key.CreatedAt <= now)
            .ExecuteUpdateAsync(
                update => update.SetProperty(key => key.LastUsedAt, now),
                cancellationToken);
        // One audit entry for each day of use. Only the caller that moved the
        // timestamp writes it, so parallel calls do not repeat it.
        if (updated == 1 && row.LastUsedAt?.UtcDateTime.Date != now.UtcDateTime.Date)
        {
            database.Add(SecurityAuditEvent.AccessKeyUsed(row.AccountId, row.Id, row.Permissions, now));
            await database.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed record KeyRow(
        Guid Id,
        Guid AccountId,
        byte[] SecretHash,
        string[] Permissions,
        DateTimeOffset? LastUsedAt);
}
