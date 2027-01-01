using System.Security.Cryptography;
using Legivum.Modules.IdentityAccess.Contracts;

namespace Legivum.Modules.IdentityAccess.Features.AccessKeys;

// legivum_key_<16 hex public id>_<64 hex secret>_<16 hex seal>. The fixed shape
// lets secret scanners recognise a leaked key. The seal is a keyed checksum over
// the rest: it opens nothing, but only this server can make one, so an invented
// key is refused without asking the database.
internal static class AccessKeyToken
{
    internal const string Prefix = AccessKeyCredential.Prefix;
    internal const int SealBytes = 8;
    private const int PublicIdBytes = 8;
    private const int SecretBytes = 32;
    private const int PublicIdLength = PublicIdBytes * 2;
    private const int SecretStart = 12 + PublicIdLength + 1;
    private const int SealStart = SecretStart + (SecretBytes * 2) + 1;
    private const int TokenLength = SealStart + (SealBytes * 2);

    internal static (string PublicId, byte[] Secret) Generate() => (
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(PublicIdBytes)),
        RandomNumberGenerator.GetBytes(SecretBytes));

    internal static string Format(string publicId, byte[] secret, byte[] seal) =>
        $"{Prefix}{publicId}_{Convert.ToHexStringLower(secret)}_{Convert.ToHexStringLower(seal)}";

    internal static bool TryParse(
        string? token,
        out string publicId,
        out byte[] secret,
        out byte[] seal)
    {
        publicId = string.Empty;
        secret = [];
        seal = [];
        if (token is null ||
            token.Length != TokenLength ||
            !token.StartsWith(Prefix, StringComparison.Ordinal) ||
            token[SecretStart - 1] != '_' ||
            token[SealStart - 1] != '_')
        {
            return false;
        }

        string id = token[Prefix.Length..(SecretStart - 1)];
        string encodedSecret = token[SecretStart..(SealStart - 1)];
        string encodedSeal = token[SealStart..];
        if (!IsLowerHex(id) || !IsLowerHex(encodedSecret) || !IsLowerHex(encodedSeal))
        {
            return false;
        }

        publicId = id;
        secret = Convert.FromHexString(encodedSecret);
        seal = Convert.FromHexString(encodedSeal);
        return true;
    }

    private static bool IsLowerHex(string value) =>
        value.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}
