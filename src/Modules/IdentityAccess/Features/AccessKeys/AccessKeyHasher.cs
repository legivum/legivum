using System.Security.Cryptography;
using System.Text;
using Legivum.Modules.IdentityAccess.Features.NativeAuthorization;
using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Modules.IdentityAccess.Features.AccessKeys;

// Keys the stored hash with instance secret material that is not readable from
// the database alone: the token protection key set is sealed by the Data
// Protection key ring, which lives on its own volume. HKDF gives this purpose a
// key of its own, so it shares nothing usable with the token format.
internal sealed class AccessKeyHasher(IServiceScopeFactory scopeFactory) : IDisposable
{
    private static readonly byte[] DerivationLabel =
        Encoding.UTF8.GetBytes("Legivum.IdentityAccess.AccessKey.Hmac.v1");

    private readonly SemaphoreSlim gate = new(1, 1);
    private byte[]? hashKey;

    internal async Task<byte[]> HashAsync(
        string publicId,
        byte[] secret,
        CancellationToken cancellationToken)
    {
        byte[] key = hashKey ?? await LoadAsync(cancellationToken);
        // The public id is part of the hash, so a stored hash cannot be moved
        // to another record.
        byte[] message = [.. Encoding.ASCII.GetBytes(publicId), .. secret];
        try
        {
            return HMACSHA256.HashData(key, message);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(message);
        }
    }

    public void Dispose() => gate.Dispose();

    private async Task<byte[]> LoadAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (hashKey is not null)
            {
                return hashKey;
            }

            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            TokenProtectionKeyMaterial material = await scope.ServiceProvider
                .GetRequiredService<TokenProtectionKeyStore>()
                .EnsureAsync(cancellationToken);
            CryptographicOperations.ZeroMemory(material.SigningKeyPkcs8);
            hashKey = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                material.EncryptionKey,
                outputLength: 32,
                salt: null,
                info: DerivationLabel);
            CryptographicOperations.ZeroMemory(material.EncryptionKey);
            return hashKey;
        }
        finally
        {
            gate.Release();
        }
    }
}
