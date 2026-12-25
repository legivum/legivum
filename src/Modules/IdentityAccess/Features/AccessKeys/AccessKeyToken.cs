using System.Security.Cryptography;

namespace Legivum.Modules.IdentityAccess.Features.AccessKeys;

// legivum_key_<16 hex public id>_<64 hex secret>. The fixed shape lets secret
// scanners recognise a leaked key, and lets the server refuse anything else
// before it asks the database.
internal static class AccessKeyToken
{
    internal const string Prefix = "legivum_key_";
    private const int PublicIdBytes = 8;
    private const int SecretBytes = 32;
    private const int PublicIdLength = PublicIdBytes * 2;
    private const int TokenLength = 12 + PublicIdLength + 1 + (SecretBytes * 2);

    internal static (string Token, string PublicId, byte[] Secret) Generate()
    {
        string publicId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(PublicIdBytes));
        byte[] secret = RandomNumberGenerator.GetBytes(SecretBytes);
        return (
            $"{Prefix}{publicId}_{Convert.ToHexStringLower(secret)}",
            publicId,
            secret);
    }

    internal static bool TryParse(string? token, out string publicId, out byte[] secret)
    {
        publicId = string.Empty;
        secret = [];
        if (token is null ||
            token.Length != TokenLength ||
            !token.StartsWith(Prefix, StringComparison.Ordinal) ||
            token[Prefix.Length + PublicIdLength] != '_')
        {
            return false;
        }

        string id = token.Substring(Prefix.Length, PublicIdLength);
        string encodedSecret = token[(Prefix.Length + PublicIdLength + 1)..];
        if (!IsLowerHex(id) || !IsLowerHex(encodedSecret))
        {
            return false;
        }

        publicId = id;
        secret = Convert.FromHexString(encodedSecret);
        return true;
    }

    private static bool IsLowerHex(string value) =>
        value.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}
