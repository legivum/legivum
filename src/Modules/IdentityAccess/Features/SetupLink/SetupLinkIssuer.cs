using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.SetupLink;

internal sealed class SetupLinkIssuer(
    LegivumDbContext database,
    TimeProvider timeProvider) : ISetupLinkIssuer
{
    internal const short CredentialVersion = 1;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public async Task<SetupLinkCredential> IssueAsync(
        CancellationToken cancellationToken)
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
        bool administratorExists = await database.Set<Account>()
            .AnyAsync(account => account.IsInstanceAdmin, cancellationToken);
        if (setup is null || setup.Status != SetupStatus.Pending || administratorExists)
        {
            throw new SetupLinkUnavailableException();
        }

        byte[] secret = RandomNumberGenerator.GetBytes(32);
        try
        {
            string token = WebEncoders.Base64UrlEncode(secret);
            byte[] hash = SHA256.HashData(secret);
            DateTimeOffset now = timeProvider.GetUtcNow();
            DateTimeOffset expiresAt = now.Add(Lifetime);
            bool rotated = setup.Generation > 0;
            setup.RotateCredential(hash, CredentialVersion, expiresAt);
            database.Add(SecurityAuditEvent.SetupLinkIssued(rotated, now));
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SetupLinkCredential(
                CredentialVersion,
                token,
                expiresAt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }
}
