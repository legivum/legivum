using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;

namespace Legivum.Modules.Libraries.Features.Invitations;

internal static class InvitationCredentialCodec
{
    private const short CurrentVersion = 1;
    private const int EntropyLength = 32;
    private const int CredentialLength = 46;
    private const string Prefix = "v1.";

    internal static IssuedInvitationCredential Issue()
    {
        byte[] entropy = RandomNumberGenerator.GetBytes(EntropyLength);
        try
        {
            string credential = Prefix + WebEncoders.Base64UrlEncode(entropy);
            byte[] hash = SHA256.HashData(entropy);
            return new IssuedInvitationCredential(
                CurrentVersion,
                credential,
                hash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(entropy);
        }
    }

    internal static bool TryHash(
        string? credential,
        out short version,
        out byte[] hash)
    {
        version = 0;
        hash = [];
        if (credential is null ||
            credential.Length != CredentialLength ||
            !credential.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        byte[] entropy;
        try
        {
            entropy = WebEncoders.Base64UrlDecode(credential[Prefix.Length..]);
        }
        catch (FormatException)
        {
            return false;
        }

        try
        {
            if (entropy.Length != EntropyLength ||
                !string.Equals(
                    Prefix + WebEncoders.Base64UrlEncode(entropy),
                    credential,
                    StringComparison.Ordinal))
            {
                return false;
            }

            version = CurrentVersion;
            hash = SHA256.HashData(entropy);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(entropy);
        }
    }
}

internal sealed record IssuedInvitationCredential(
    short Version,
    string Credential,
    byte[] Hash);
