using System.Buffers.Binary;
using System.Security.Cryptography;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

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
internal sealed partial class TokenProtectionKeyStore(
    LegivumDbContext database,
    IDataProtectionProvider dataProtectionProvider,
    IKeyManager keyManager,
    TimeProvider timeProvider,
    ILogger<TokenProtectionKeyStore> logger)
{
    internal const string SigningPurpose = "Legivum.IdentityAccess.OAuth.SigningKey.v1";
    internal const string EncryptionPurpose = "Legivum.IdentityAccess.OAuth.EncryptionKey.v1";

    internal async Task<TokenProtectionKeyMaterial> EnsureAsync(
        CancellationToken cancellationToken)
    {
        TokenProtectionKeySet? stored = await FindAsync(cancellationToken);
        if (stored is null)
        {
            return await CreateAsync(replaced: null, cancellationToken);
        }

        try
        {
            return Unprotect(stored);
        }
        catch (CryptographicException) when (IsKeyGone(stored.ProtectedSigningKey))
        {
            // The database came here without its key ring: a backup restored on
            // another computer, or a lost volume. Nothing can open the envelope
            // again, and what was issued under it stopped working with it.
            // Failing here would shut phones and assistants out for good.
            return await CreateAsync(stored, cancellationToken);
        }
    }

    // Data Protection keeps the ring in memory, so a key file that was put back
    // a moment ago can be missing there. This reads the files again. A key that
    // is there, files that cannot be read and an envelope without a readable
    // key name all leave the stored set alone: the next start may open it.
    private bool IsKeyGone(byte[] envelope)
    {
        const uint DataProtectionMagic = 0x09F0C9F0;
        const int HeaderLength = sizeof(uint) + 16;
        if (envelope.Length < HeaderLength ||
            BinaryPrimitives.ReadUInt32BigEndian(envelope) != DataProtectionMagic)
        {
            return false;
        }
        var keyId = new Guid(envelope.AsSpan(sizeof(uint), 16));
        return keyManager.GetAllKeys().All(key => key.KeyId != keyId);
    }

    private async Task<TokenProtectionKeyMaterial> CreateAsync(
        TokenProtectionKeySet? replaced,
        CancellationToken cancellationToken)
    {
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] signingMaterial = signingKey.ExportPkcs8PrivateKey();
        byte[] encryptionMaterial =
            RandomNumberGenerator.GetBytes(TokenProtectionKeySet.EncryptionKeyLength);
        DateTimeOffset now = timeProvider.GetUtcNow();
        try
        {
            // Sealed before anything is removed: a key ring that cannot be
            // written leaves the stored key set as it is.
            var created = TokenProtectionKeySet.Create(
                Protector(SigningPurpose).Protect(signingMaterial),
                Protector(EncryptionPurpose).Protect(encryptionMaterial),
                now);
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            if (replaced is not null)
            {
                await RemoveAsync(replaced, now, cancellationToken);
            }
            database.Add(created);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            if (replaced is not null)
            {
                KeySetReplaced(logger);
            }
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

    // Access keys are hashed with this key set, and the tokens of phones and
    // connected assistants are sealed by the key ring that is gone. All are dead
    // already; ending them says so where their owner looks. Browser sessions do
    // not depend on the ring and go on.
    private async Task RemoveAsync(
        TokenProtectionKeySet replaced,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // Only the row that was read: another instance may have replaced it.
        int removed = await database.Set<TokenProtectionKeySet>()
            .Where(keySet =>
                keySet.Id == replaced.Id &&
                keySet.ProtectedSigningKey == replaced.ProtectedSigningKey)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed == 0)
        {
            return;
        }
        // The clock of another computer may be behind the stored times.
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE identity.access_keys SET revoked_at = GREATEST({now}, created_at, last_used_at) WHERE revoked_at IS NULL",
            cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE identity.assistant_connections SET revoked_at = GREATEST({now}, created_at, activated_at, last_used_at) WHERE revoked_at IS NULL",
            cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE identity.web_sessions SET revoked_at = GREATEST({now}, created_at, last_seen_at) WHERE revoked_at IS NULL AND token_version = {WebSession.NativeTokenVersion}",
            cancellationToken);
        database.Add(SecurityAuditEvent.SignInKeysReplaced(now));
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

    [LoggerMessage(
        EventId = 2101,
        Level = LogLevel.Warning,
        Message = "The sign-in keys could not be opened with this key ring, so new ones were made. " +
            "Phones sign in again; assistants need a new key or a new connection.")]
    private static partial void KeySetReplaced(ILogger logger);
}

// SigningKeyPkcs8 is an ECDSA P-256 private key in PKCS#8 form; EncryptionKey
// is raw symmetric key material.
internal sealed record TokenProtectionKeyMaterial(
    byte[] SigningKeyPkcs8,
    byte[] EncryptionKey);
