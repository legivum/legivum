using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Legivum.Modules.IdentityAccess.Features.SetupCodes;

/// <summary>
/// A setup credential a person can read from one screen and type on another:
/// four groups of five characters, without the ones that look alike. It holds
/// 99 random bits; guessing is limited by the same budget as signing in.
/// </summary>
internal static class SetupCode
{
    internal const short CredentialVersion = 2;
    internal const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
    private const string CredentialPrefix = "v2.";
    private const int GroupLength = 5;
    private const int Length = 4 * GroupLength;
    private static readonly SearchValues<char> Allowed = SearchValues.Create(Alphabet);

    internal static string Create()
    {
        string characters = RandomNumberGenerator.GetString(Alphabet, Length);
        return string.Join('-', characters.Chunk(GroupLength).Select(group => new string(group)));
    }

    internal static bool TryHashCredential(
        string? credential,
        [NotNullWhen(true)] out byte[]? hash)
    {
        hash = null;
        return credential is not null &&
            credential.StartsWith(CredentialPrefix, StringComparison.Ordinal) &&
            TryHash(credential[CredentialPrefix.Length..], out hash);
    }

    internal static bool TryHash(string code, [NotNullWhen(true)] out byte[]? hash)
    {
        hash = null;
        string characters = code
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        if (characters.Length != Length || characters.AsSpan().ContainsAnyExcept(Allowed))
        {
            return false;
        }

        hash = SHA256.HashData(Encoding.ASCII.GetBytes(characters));
        return true;
    }
}
