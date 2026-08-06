using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.SetupCompletion;

internal sealed class SetupCompletionService(
    LegivumDbContext database,
    IPasswordHasher<Account> passwordHasher,
    TimeProvider timeProvider)
{
    private const short CredentialVersion = 1;
    private const short SessionTokenVersion = 1;
    private const int MinimumPasswordLength = 12;
    private const int MaximumPasswordLength = 128;
    private static readonly TimeSpan SessionIdleLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan SessionAbsoluteLifetime = TimeSpan.FromDays(90);

    internal async Task<SetupCompletionResult?> CompleteAsync(
        string credential,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        if (!TryParseCredential(credential, out byte[]? setupHash) ||
            password is null ||
            password.Length is < MinimumPasswordLength or > MaximumPasswordLength)
        {
            return null;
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
                !setup.CanConsume(CredentialVersion, setupHash, now))
            {
                return null;
            }

            Account account;
            try
            {
                account = Account.CreateAdministrator(username, now);
            }
            catch (ArgumentException)
            {
                return null;
            }

            string passwordHash = passwordHasher.HashPassword(account, password);
            LocalCredential localCredential = LocalCredential.Create(
                account.Id,
                passwordHash,
                now);
            byte[] sessionSecret = RandomNumberGenerator.GetBytes(32);
            try
            {
                string sessionToken = WebEncoders.Base64UrlEncode(sessionSecret);
                byte[] sessionHash = SHA256.HashData(sessionSecret);
                WebSession session = WebSession.Create(
                    account.Id,
                    sessionHash,
                    SessionTokenVersion,
                    now,
                    now.Add(SessionIdleLifetime),
                    now.Add(SessionAbsoluteLifetime));
                setup.Complete(account.Id, now);
                database.AddRange(
                    account,
                    localCredential,
                    session,
                    SecurityAuditEvent.SetupCompleted(account.Id, session.Id, now));
                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new SetupCompletionResult(
                    account.Id,
                    account.Username,
                    sessionToken,
                    session.AbsoluteExpiresAt);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(sessionSecret);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(setupHash);
        }
    }

    private static bool TryParseCredential(
        string? credential,
        out byte[]? hash)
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

internal sealed record SetupCompletionResult(
    Guid AccountId,
    string Username,
    string SessionToken,
    DateTimeOffset AbsoluteExpiresAt);
