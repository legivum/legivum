using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.IdentityAccess.Features.NativeAuthorization;

// Reads — and on first run creates — the instance's long-lived OAuth key set:
// an ECDSA P-256 signing key and a symmetric encryption key. The raw material
// exists only in memory and inside the Data Protection envelope; the database
// stores nothing in the clear.
//
// The key set is established by the host, because only the host is configured
// with the persistent key ring that can unprotect it again. A migrator running
// with a different Data Protection configuration would write material the host
// could never read.
internal sealed class TokenProtectionKeyStore(
    LegivumDbContext database,
    IDataProtectionProvider dataProtectionProvider,
    TimeProvider timeProvider)
{
    internal const string SigningPurpose = "Legivum.IdentityAccess.OAuth.SigningKey.v1";
    internal const string EncryptionPurpose = "Legivum.IdentityAccess.OAuth.EncryptionKey.v1";

    internal async Task<TokenProtectionKeyMaterial> EnsureAsync(
        CancellationToken cancellationToken)
    {
        TokenProtectionKeySet? stored = await FindAsync(cancellationToken);
        if (stored is not null)
        {
            return Unprotect(stored);
        }

        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] signingMaterial = signingKey.ExportPkcs8PrivateKey();
        byte[] encryptionMaterial =
            RandomNumberGenerator.GetBytes(TokenProtectionKeySet.EncryptionKeyLength);
        database.Add(TokenProtectionKeySet.Create(
            Protector(SigningPurpose).Protect(signingMaterial),
            Protector(EncryptionPurpose).Protect(encryptionMaterial),
            timeProvider.GetUtcNow()));
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return new TokenProtectionKeyMaterial(signingMaterial, encryptionMaterial);
        }
        catch (DbUpdateException)
        {
            // Another starting instance won the race for the singleton row.
            // Its key set is the instance's key set.
            CryptographicOperations.ZeroMemory(signingMaterial);
            CryptographicOperations.ZeroMemory(encryptionMaterial);
            database.ChangeTracker.Clear();
            TokenProtectionKeySet winner = await FindAsync(cancellationToken)
                ?? throw new InvalidOperationException(
                    "The instance token protection key set could not be established.");
            return Unprotect(winner);
        }
    }

    private Task<TokenProtectionKeySet?> FindAsync(CancellationToken cancellationToken) =>
        database.Set<TokenProtectionKeySet>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                keySet => keySet.Id == TokenProtectionKeySet.SingletonId,
                cancellationToken);

    private TokenProtectionKeyMaterial Unprotect(TokenProtectionKeySet stored) =>
        new(
            Protector(SigningPurpose).Unprotect(stored.ProtectedSigningKey),
            Protector(EncryptionPurpose).Unprotect(stored.ProtectedEncryptionKey));

    private IDataProtector Protector(string purpose) =>
        dataProtectionProvider.CreateProtector(purpose);
}

// SigningKeyPkcs8 is an ECDSA P-256 private key in PKCS#8 form; EncryptionKey
// is raw symmetric key material.
internal sealed record TokenProtectionKeyMaterial(
    byte[] SigningKeyPkcs8,
    byte[] EncryptionKey);
