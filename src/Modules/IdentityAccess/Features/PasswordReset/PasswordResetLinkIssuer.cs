using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using PasswordResetEntity = Legivum.Modules.IdentityAccess.Domain.PasswordReset;

namespace Legivum.Modules.IdentityAccess.Features.PasswordReset;

internal sealed class PasswordResetLinkIssuer(
    LegivumDbContext database,
    TimeProvider timeProvider) : IPasswordResetLinkIssuer
{
    internal const short CredentialVersion = 1;
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public async Task<PasswordResetLinkCredential> IssueAsync(
        string username,
        CancellationToken cancellationToken)
    {
        if (!Account.TryNormalizeUsername(username, out _, out string normalized))
        {
            throw new PasswordResetUnavailableException();
        }

        await using var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken);
        Account? account = await database.Set<Account>()
            .SingleOrDefaultAsync(
                candidate => candidate.NormalizedUsername == normalized &&
                    candidate.Status == AccountStatus.Active,
                cancellationToken);
        if (account is null)
        {
            throw new PasswordResetUnavailableException();
        }

        byte[] secret = RandomNumberGenerator.GetBytes(32);
        try
        {
            string token = WebEncoders.Base64UrlEncode(secret);
            byte[] hash = SHA256.HashData(secret);
            DateTimeOffset now = timeProvider.GetUtcNow();
            DateTimeOffset expiresAt = now.Add(Lifetime);
            PasswordResetEntity? existing = await database.Set<PasswordResetEntity>()
                .SingleOrDefaultAsync(
                    reset => reset.AccountId == account.Id,
                    cancellationToken);
            bool rotated = existing is not null;
            if (existing is null)
            {
                database.Add(PasswordResetEntity.Issue(
                    account.Id,
                    hash,
                    CredentialVersion,
                    now,
                    expiresAt));
            }
            else
            {
                existing.Rotate(hash, CredentialVersion, now, expiresAt);
            }
            database.Add(SecurityAuditEvent.PasswordResetLinkIssued(
                account.Id,
                rotated,
                now));
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new PasswordResetLinkCredential(
                CredentialVersion,
                token,
                account.Username,
                expiresAt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }
}

internal sealed class AccountListing(LegivumDbContext database) : IAccountListing
{
    public async Task<IReadOnlyList<AccountListingItem>> ListAsync(
        CancellationToken cancellationToken) =>
        await database.Set<Account>()
            .AsNoTracking()
            .OrderBy(account => account.CreatedAt)
            .ThenBy(account => account.NormalizedUsername)
            .Select(account => new AccountListingItem(
                account.Username,
                account.IsInstanceAdmin,
                account.Status == AccountStatus.Active,
                account.CreatedAt))
            .ToListAsync(cancellationToken);
}
