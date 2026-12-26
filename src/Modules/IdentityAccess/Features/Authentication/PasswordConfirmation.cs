using System.Security.Cryptography;
using System.Text;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.Authentication;

// Asks a signed-in account for its password again before it hands out access
// that lasts longer than the session. Attempts are limited like a sign-in.
internal sealed class PasswordConfirmation(
    LegivumDbContext database,
    IPasswordHasher<Account> passwordHasher,
    LoginAbuseGuard abuseGuard,
    TimeProvider timeProvider)
{
    private const int MaximumPasswordLength = 128;

    internal async Task<PasswordConfirmationResult> ConfirmAsync(
        AuthenticatedSession session,
        string? password,
        string clientPartition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        byte[] subject = SHA256.HashData(
            Encoding.UTF8.GetBytes($"password-confirmation:{session.AccountId}"));
        using LoginAttemptLease permit = abuseGuard.Acquire(subject, clientPartition);
        if (!permit.IsAcquired)
        {
            return PasswordConfirmationResult.RateLimited;
        }

        var record = await (
            from account in database.Set<Account>().AsNoTracking()
            join credential in database.Set<LocalCredential>().AsNoTracking()
                on account.Id equals credential.AccountId
            where account.Id == session.AccountId && account.Status == AccountStatus.Active
            select new { Account = account, credential.PasswordHash })
            .SingleOrDefaultAsync(cancellationToken);
        if (record is not null &&
            password is { Length: > 0 and <= MaximumPasswordLength } &&
            passwordHasher.VerifyHashedPassword(record.Account, record.PasswordHash, password) !=
                PasswordVerificationResult.Failed)
        {
            return PasswordConfirmationResult.Confirmed;
        }

        database.Add(SecurityAuditEvent.PasswordConfirmationFailed(
            session.AccountId,
            session.SessionId,
            timeProvider.GetUtcNow()));
        await database.SaveChangesAsync(cancellationToken);
        return PasswordConfirmationResult.Wrong;
    }
}

internal enum PasswordConfirmationResult
{
    Confirmed,
    Wrong,
    RateLimited,
}
