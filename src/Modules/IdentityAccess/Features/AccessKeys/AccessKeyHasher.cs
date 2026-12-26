using System.Security.Cryptography;
using System.Text;
using Legivum.Modules.IdentityAccess.Features.NativeAuthorization;
using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Modules.IdentityAccess.Features.AccessKeys;

// Keys the stored hash with instance secret material that is not readable from
// the database alone: the token protection key set is sealed by the Data
// Protection key ring, which lives on its own volume. HKDF gives each purpose a
// key of its own: the seal inside a key says nothing about its stored hash.
internal sealed class AccessKeyHasher(IServiceScopeFactory scopeFactory) : IDisposable
{
    private static readonly byte[] HashLabel =
        Encoding.UTF8.GetBytes("Legivum.IdentityAccess.AccessKey.Hmac.v1");
    private static readonly byte[] SealLabel =
        Encoding.UTF8.GetBytes("Legivum.IdentityAccess.AccessKey.Seal.v1");

    private readonly SemaphoreSlim gate = new(1, 1);
    private DerivedKeys? keys;

    internal async Task<byte[]> HashAsync(
        string publicId,
        byte[] secret,
        CancellationToken cancellationToken)
    {
        DerivedKeys derived = keys ?? await LoadAsync(cancellationToken);
        return Authenticate(derived.Hash, publicId, secret);
    }

    internal async Task<byte[]> SealAsync(
        string publicId,
        byte[] secret,
        CancellationToken cancellationToken)
    {
        DerivedKeys derived = keys ?? await LoadAsync(cancellationToken);
        return Authenticate(derived.Seal, publicId, secret)[..AccessKeyToken.SealBytes];
    }

    public void Dispose() => gate.Dispose();

    private static byte[] Authenticate(byte[] key, string publicId, byte[] secret)
    {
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

    private async Task<DerivedKeys> LoadAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (keys is not null)
            {
                return keys;
            }

            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            TokenProtectionKeyMaterial material = await scope.ServiceProvider
                .GetRequiredService<TokenProtectionKeyStore>()
                .EnsureAsync(cancellationToken);
            CryptographicOperations.ZeroMemory(material.SigningKeyPkcs8);
            keys = new DerivedKeys(
                Derive(material.EncryptionKey, HashLabel),
                Derive(material.EncryptionKey, SealLabel));
            CryptographicOperations.ZeroMemory(material.EncryptionKey);
            return keys;
        }
        finally
        {
            gate.Release();
        }
    }

    private static byte[] Derive(byte[] material, byte[] label) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, material, outputLength: 32, salt: null, info: label);

    private sealed record DerivedKeys(byte[] Hash, byte[] Seal);
}
