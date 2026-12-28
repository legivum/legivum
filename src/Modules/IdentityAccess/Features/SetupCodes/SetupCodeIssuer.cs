using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Legivum.Modules.IdentityAccess.Features.SetupLink;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.SetupCodes;

internal sealed class SetupCodeIssuer(LegivumDbContext database, TimeProvider timeProvider)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>
    /// Makes sure that the file holds a code that works.
    /// </summary>
    /// <returns>False once the first account exists and no code is needed.</returns>
    internal async Task<bool> RefreshAsync(SetupCodeFile file, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database
            .BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlRawAsync(
            "SELECT id FROM identity.instance_setup WHERE id = 1 FOR UPDATE",
            cancellationToken);
        InstanceSetup setup = await database.Set<InstanceSetup>()
            .SingleAsync(
                candidate => candidate.Id == InstanceSetup.SingletonId,
                cancellationToken);
        if (setup.Status != SetupStatus.Pending ||
            await database.Set<Account>().AnyAsync(
                account => account.IsInstanceAdmin,
                cancellationToken))
        {
            return false;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string? current = await file.ReadCodeAsync(cancellationToken);
        bool codeWorks = current is not null &&
            SetupCode.TryHash(current, out byte[]? currentHash) &&
            setup.CanConsume(SetupCode.CredentialVersion, currentHash, now);
        // A link somebody just made in a terminal stays usable until it expires.
        if (codeWorks || setup.HasLiveCredential(SetupLinkIssuer.CredentialVersion, now))
        {
            return true;
        }

        string code = SetupCode.Create();
        if (!SetupCode.TryHash(code, out byte[]? hash))
        {
            throw new InvalidOperationException("The new setup code is not well formed.");
        }

        // The file first: if it cannot be written, the old state stays. If only
        // the commit fails, the next round sees that the code does not work.
        await file.WriteAsync(code, cancellationToken);
        bool rotated = setup.Generation > 0;
        setup.RotateCredential(hash, SetupCode.CredentialVersion, now.Add(Lifetime));
        database.Add(SecurityAuditEvent.SetupLinkIssued(rotated, now));
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
