using System.Security.Cryptography;
using System.Text;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Features.Sessions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.Authentication;

internal sealed class LoginService(
    LegivumDbContext database,
    IPasswordHasher<Account> passwordHasher,
    PasswordVerificationSentinel sentinel,
    LoginAbuseGuard abuseGuard,
    TimeProvider timeProvider)
{
    private const int MaximumPasswordLength = 128;

    internal async Task<LoginResult> LoginAsync(
        string? username,
        string? password,
        string clientPartition,
        CancellationToken cancellationToken)
    {
        bool usernameIsValid = Account.TryNormalizeUsername(
            username,
            out _,
            out string normalizedUsername);
        byte[] subjectDigest = SHA256.HashData(
            Encoding.UTF8.GetBytes(usernameIsValid ? normalizedUsername : "<invalid>"));
        try
        {
            using LoginAttemptLease permit = abuseGuard.Acquire(subjectDigest, clientPartition);
            if (!permit.IsAcquired)
            {
                return LoginResult.RateLimited;
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            LoginRecord? record = usernameIsValid
                ? await (
                    from account in database.Set<Account>()
                    join credential in database.Set<LocalCredential>()
                        on account.Id equals credential.AccountId
                    where account.NormalizedUsername == normalizedUsername &&
                        account.Status == AccountStatus.Active
                    select new LoginRecord(account, credential))
                    .SingleOrDefaultAsync(cancellationToken)
                : null;

            string candidatePassword = password is { Length: <= MaximumPasswordLength }
                ? password
                : "<invalid>";
            PasswordVerificationResult verification = passwordHasher.VerifyHashedPassword(
                record?.Account!,
                record?.Credential.PasswordHash ?? sentinel.Hash,
                candidatePassword);
            if (record is null || verification == PasswordVerificationResult.Failed)
            {
                database.Add(SecurityAuditEvent.LoginFailed(subjectDigest, now));
                await database.SaveChangesAsync(cancellationToken);
                return LoginResult.Unauthorized;
            }

            if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            {
                // Only over the hash that was verified: a password reset that
                // committed meanwhile wins, instead of the old password being
                // written back in its upgraded form.
                string verifiedHash = record.Credential.PasswordHash;
                string upgradedHash = passwordHasher.HashPassword(record.Account, candidatePassword);
                await database.Set<LocalCredential>()
                    .Where(credential =>
                        credential.AccountId == record.Account.Id &&
                        credential.PasswordHash == verifiedHash &&
                        credential.UpdatedAt <= now)
                    .ExecuteUpdateAsync(
                        update => update
                            .SetProperty(credential => credential.PasswordHash, upgradedHash)
                            .SetProperty(credential => credential.HashAlgorithm, LocalCredential.CurrentHashAlgorithm)
                            .SetProperty(credential => credential.HashVersion, LocalCredential.CurrentHashVersion)
                            .SetProperty(credential => credential.UpdatedAt, now),
                        cancellationToken);
            }

            // The stamp was read with the credential in one statement, so a
            // password reset that commits after this point still ends the session.
            IssuedSession issuedSession = SessionTokenIssuer.Issue(
                record.Account.Id,
                record.Account.SecurityStamp,
                now);
            database.AddRange(
                issuedSession.Session,
                SecurityAuditEvent.LoginSucceeded(
                    record.Account.Id,
                    issuedSession.Session.Id,
                    now));
            await database.SaveChangesAsync(cancellationToken);
            return LoginResult.Success(
                record.Account.Id,
                record.Account.Username,
                record.Account.IsInstanceAdmin,
                issuedSession.Token,
                issuedSession.Session.AbsoluteExpiresAt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(subjectDigest);
        }
    }

    private sealed record LoginRecord(Account Account, LocalCredential Credential);
}

internal sealed record LoginResult(
    LoginStatus Status,
    Guid AccountId,
    string Username,
    bool IsInstanceAdmin,
    string SessionToken,
    DateTimeOffset SessionExpiresAt)
{
    internal static LoginResult Unauthorized { get; } = Empty(LoginStatus.Unauthorized);

    internal static LoginResult RateLimited { get; } = Empty(LoginStatus.RateLimited);

    internal static LoginResult Success(
        Guid accountId,
        string username,
        bool isInstanceAdmin,
        string sessionToken,
        DateTimeOffset sessionExpiresAt) =>
        new(
            LoginStatus.Success,
            accountId,
            username,
            isInstanceAdmin,
            sessionToken,
            sessionExpiresAt);

    private static LoginResult Empty(LoginStatus status) =>
        new(status, Guid.Empty, string.Empty, false, string.Empty, default);
}

internal enum LoginStatus
{
    Success,
    Unauthorized,
    RateLimited,
}
