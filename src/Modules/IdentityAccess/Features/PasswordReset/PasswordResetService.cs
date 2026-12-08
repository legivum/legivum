using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Features.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using PasswordResetEntity = Legivum.Modules.IdentityAccess.Domain.PasswordReset;

namespace Legivum.Modules.IdentityAccess.Features.PasswordReset;

// Consumes a reset credential: sets the new password, ends every browser and
// device session of the account, and deletes the credential, all in one
// transaction. The reader signs in again with the new password.
internal sealed class PasswordResetService(
    LegivumDbContext database,
    IPasswordHasher<Account> passwordHasher,
    PasswordResetAbuseGuard abuseGuard,
    TimeProvider timeProvider)
{
    private const int MinimumPasswordLength = 12;
    private const int MaximumPasswordLength = 128;

    internal async Task<PasswordResetStatus> CompleteAsync(
        string credential,
        string password,
        string clientPartition,
        CancellationToken cancellationToken)
    {
        using PasswordResetAttemptLease permit = abuseGuard.Acquire(clientPartition);
        if (!permit.IsAcquired)
        {
            return PasswordResetStatus.RateLimited;
        }

        if (!TryParseCredential(credential, out byte[]? resetHash) ||
            password is null ||
            password.Length is < MinimumPasswordLength or > MaximumPasswordLength)
        {
            return PasswordResetStatus.Invalid;
        }

        try
        {
            await using var transaction = await database.Database
                .BeginTransactionAsync(cancellationToken);
            DateTimeOffset now = timeProvider.GetUtcNow();
            PasswordResetEntity? reset = await database.Set<PasswordResetEntity>()
                .FromSqlRaw(
                    "SELECT * FROM identity.password_resets WHERE credential_hash = {0} FOR UPDATE",
                    resetHash)
                .SingleOrDefaultAsync(cancellationToken);
            if (reset is null ||
                !reset.CanConsume(PasswordResetLinkIssuer.CredentialVersion, resetHash, now))
            {
                return PasswordResetStatus.Invalid;
            }

            Account? account = await database.Set<Account>()
                .SingleOrDefaultAsync(
                    candidate => candidate.Id == reset.AccountId &&
                        candidate.Status == AccountStatus.Active,
                    cancellationToken);
            LocalCredential? localCredential = await database.Set<LocalCredential>()
                .SingleOrDefaultAsync(
                    candidate => candidate.AccountId == reset.AccountId,
                    cancellationToken);
            if (account is null || localCredential is null)
            {
                return PasswordResetStatus.Invalid;
            }

            localCredential.ReplacePassword(
                passwordHasher.HashPassword(account, password),
                now);
            account.RotateSecurityStamp(now);

            // Web and native device sessions share this table; every request
            // re-checks it, so revoking here ends all existing access at once.
            List<WebSession> sessions = await database.Set<WebSession>()
                .Where(session =>
                    session.AccountId == account.Id &&
                    session.RevokedAt == null)
                .ToListAsync(cancellationToken);
            int revoked = sessions.Count(session => session.Revoke(now));

            database.Remove(reset);
            database.Add(SecurityAuditEvent.PasswordResetCompleted(
                account.Id,
                revoked,
                now));
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return PasswordResetStatus.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(resetHash);
        }
    }

    private static bool TryParseCredential(string? credential, out byte[]? hash)
    {
        hash = null;
        const string prefix = "v1.";
        if (credential is null || !credential.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            byte[] secret = WebEncoders.Base64UrlDecode(credential[prefix.Length..]);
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
}

internal enum PasswordResetStatus
{
    Success,
    Invalid,
    RateLimited,
}

// Attempts share one budget per client, independent of the credential, so a
// guessed credential cannot be tried at login-attempt speed.
internal sealed class PasswordResetAbuseGuard(TimeProvider timeProvider) : IDisposable
{
    private static readonly byte[] ResetSubjectDigest =
        SHA256.HashData("password-reset-completion"u8);
    private readonly LoginAbuseGuard _budget = new(timeProvider);

    internal PasswordResetAttemptLease Acquire(string clientPartition) =>
        new(_budget.Acquire(ResetSubjectDigest, clientPartition));

    public void Dispose() => _budget.Dispose();
}

internal sealed class PasswordResetAttemptLease(LoginAttemptLease lease) : IDisposable
{
    internal bool IsAcquired => lease.IsAcquired;

    public void Dispose() => lease.Dispose();
}
