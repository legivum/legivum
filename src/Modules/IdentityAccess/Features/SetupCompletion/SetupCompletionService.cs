using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Features.Sessions;
using Legivum.Modules.IdentityAccess.Features.SetupCodes;
using Legivum.Modules.IdentityAccess.Features.SetupLink;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.SetupCompletion;

internal sealed class SetupCompletionService(
    LegivumDbContext database,
    IPasswordHasher<Account> passwordHasher,
    SetupCompletionAbuseGuard abuseGuard,
    TimeProvider timeProvider)
{
    private const int MinimumPasswordLength = 12;
    private const int MaximumPasswordLength = 128;

    internal async Task<SetupCompletionResult> CompleteAsync(
        string credential,
        string username,
        string password,
        string clientPartition,
        CancellationToken cancellationToken)
    {
        using SetupCompletionAttemptLease permit = abuseGuard.Acquire(clientPartition);
        if (!permit.IsAcquired)
        {
            return SetupCompletionResult.RateLimited;
        }

        if (!TryParseCredential(credential, out short credentialVersion, out byte[]? setupHash) ||
            password is null ||
            password.Length is < MinimumPasswordLength or > MaximumPasswordLength)
        {
            return SetupCompletionResult.Invalid;
        }

        try
        {
            await using var transaction = await database.Database
                .BeginTransactionAsync(cancellationToken);
            await database.Database.ExecuteSqlRawAsync(
                "SELECT id FROM identity.instance_setup WHERE id = 1 FOR UPDATE",
                cancellationToken);

            InstanceSetup? setup = await database.Set<InstanceSetup>()
                .SingleOrDefaultAsync(
                    candidate => candidate.Id == InstanceSetup.SingletonId,
                    cancellationToken);
            DateTimeOffset now = timeProvider.GetUtcNow();
            bool administratorExists = await database.Set<Account>()
                .AnyAsync(account => account.IsInstanceAdmin, cancellationToken);
            if (setup is null ||
                administratorExists ||
                !setup.CanConsume(credentialVersion, setupHash, now))
            {
                return SetupCompletionResult.Invalid;
            }

            Account account;
            try
            {
                account = Account.CreateAdministrator(username, now);
            }
            catch (ArgumentException)
            {
                return SetupCompletionResult.Invalid;
            }

            string passwordHash = passwordHasher.HashPassword(account, password);
            LocalCredential localCredential = LocalCredential.Create(
                account.Id,
                passwordHash,
                now);
            IssuedSession issuedSession = SessionTokenIssuer.Issue(account.Id, account.SecurityStamp, now);
            setup.Complete(account.Id, now);
            database.AddRange(
                account,
                localCredential,
                issuedSession.Session,
                SecurityAuditEvent.SetupCompleted(account.Id, issuedSession.Session.Id, now));
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return SetupCompletionResult.Success(
                account.Id,
                account.Username,
                issuedSession.Token,
                issuedSession.Session.AbsoluteExpiresAt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(setupHash);
        }
    }

    private static bool TryParseCredential(
        string? credential,
        out short version,
        out byte[]? hash)
    {
        if (SetupCode.TryHashCredential(credential, out hash))
        {
            version = SetupCode.CredentialVersion;
            return true;
        }

        version = SetupLinkIssuer.CredentialVersion;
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

internal sealed record SetupCompletionResult(
    SetupCompletionStatus Status,
    Guid AccountId,
    string Username,
    string SessionToken,
    DateTimeOffset AbsoluteExpiresAt)
{
    internal static SetupCompletionResult Invalid { get; } = Empty(SetupCompletionStatus.Invalid);

    internal static SetupCompletionResult RateLimited { get; } = Empty(SetupCompletionStatus.RateLimited);

    internal static SetupCompletionResult Success(
        Guid accountId,
        string username,
        string sessionToken,
        DateTimeOffset absoluteExpiresAt) =>
        new(
            SetupCompletionStatus.Success,
            accountId,
            username,
            sessionToken,
            absoluteExpiresAt);

    private static SetupCompletionResult Empty(SetupCompletionStatus status) =>
        new(status, Guid.Empty, string.Empty, string.Empty, default);
}

internal enum SetupCompletionStatus
{
    Success,
    Invalid,
    RateLimited,
}
