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
        string? credential,
        string? password,
        CancellationToken cancellationToken)
    {
        // A malformed credential costs nothing and spends no budget.
        if (!TryParseCredential(credential, out byte[]? resetHash))
        {
            return PasswordResetStatus.Invalid;
        }

        try
        {
            if (password is null ||
                password.Length is < MinimumPasswordLength or > MaximumPasswordLength)
            {
                return PasswordResetStatus.InvalidPassword;
            }

            using PasswordResetAttemptLease permit = abuseGuard.Acquire(resetHash);
            if (!permit.IsAcquired)
            {
                return PasswordResetStatus.RateLimited;
            }

            await using var transaction = await database.Database
                .BeginTransactionAsync(cancellationToken);
            PasswordResetEntity? reset = await database.Set<PasswordResetEntity>()
                .FromSqlRaw(
                    "SELECT * FROM identity.password_resets WHERE credential_hash = {0} FOR UPDATE",
                    resetHash)
                .SingleOrDefaultAsync(cancellationToken);
            if (reset is null ||
                !reset.CanConsume(
                    PasswordResetLinkIssuer.CredentialVersion,
                    resetHash,
                    timeProvider.GetUtcNow()))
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

            string passwordHash = passwordHasher.HashPassword(account, password);
            // Read after the row lock and the slow hash, so no session touched
            // meanwhile is "seen" after the moment it is revoked.
            DateTimeOffset now = timeProvider.GetUtcNow();
            localCredential.ReplacePassword(passwordHash, now);
            // Sessions carry the stamp they were created under; rotating it ends
            // every one of them, including any created by a login that raced
            // this reset with the old password.
            account.RotateSecurityStamp(now);

            // Web and native device sessions share this table; every request
            // re-checks it, so revoking here ends all existing access at once.
            List<WebSession> sessions = await database.Set<WebSession>()
                .Where(session =>
                    session.AccountId == account.Id &&
                    session.RevokedAt == null)
                .ToListAsync(cancellationToken);
            int revoked = sessions.Count(session =>
                session.Revoke(session.LastSeenAt > now ? session.LastSeenAt : now));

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
    InvalidPassword,
    RateLimited,
}

// A reset credential carries 256 random bits, so guessing is not the risk;
// the budget bounds repeated attempts with one credential, and the shared
// concurrency limit bounds total work. It is not keyed by client address:
// behind a reverse proxy every client shares one, and a stranger could then
// keep the owner's valid link rate limited.
internal sealed class PasswordResetAbuseGuard(TimeProvider timeProvider) : IDisposable
{
    private const string Partition = "password-reset-completion";
    private readonly LoginAbuseGuard _budget = new(timeProvider);

    internal PasswordResetAttemptLease Acquire(ReadOnlySpan<byte> credentialHash) =>
        new(_budget.Acquire(credentialHash, Partition));

    public void Dispose() => _budget.Dispose();
}

internal sealed class PasswordResetAttemptLease(LoginAttemptLease lease) : IDisposable
{
    internal bool IsAcquired => lease.IsAcquired;

    public void Dispose() => lease.Dispose();
}
