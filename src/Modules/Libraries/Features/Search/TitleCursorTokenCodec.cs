using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Legivum.Modules.Libraries.Features.Search;

// Keyset position for title order: the folded title of the last row and its
// copy id, with a short checksum so a mangled cursor is rejected rather than
// silently restarting the walk.
internal static class TitleCursorTokenCodec
{
    private const byte Version = 2;
    private const int IdLength = 16;
    private const int ChecksumLength = 8;
    private const int MaximumTitleBytes = 2_000;

    internal static string Encode(string titleKey, Guid id)
    {
        ArgumentNullException.ThrowIfNull(titleKey);
        byte[] title = Encoding.UTF8.GetBytes(titleKey);
        if (id == Guid.Empty || title.Length > MaximumTitleBytes)
        {
            throw new ArgumentException("Cursor position is invalid.");
        }
        byte[] bytes = new byte[1 + IdLength + title.Length + ChecksumLength];
        bytes[0] = Version;
        id.TryWriteBytes(bytes.AsSpan(1, IdLength));
        title.CopyTo(bytes, 1 + IdLength);
        WriteChecksum(bytes.AsSpan(0, bytes.Length - ChecksumLength), bytes.AsSpan(bytes.Length - ChecksumLength));
        return WebEncoders.Base64UrlEncode(bytes);
    }

    internal static bool TryDecode(string? encoded, out string titleKey, out Guid id)
    {
        titleKey = string.Empty;
        id = Guid.Empty;
        if (string.IsNullOrEmpty(encoded) || encoded.Length > 4 * MaximumTitleBytes)
        {
            return false;
        }
        try
        {
            byte[] bytes = WebEncoders.Base64UrlDecode(encoded);
            if (bytes.Length < 1 + IdLength + ChecksumLength ||
                bytes[0] != Version ||
                !string.Equals(WebEncoders.Base64UrlEncode(bytes), encoded, StringComparison.Ordinal))
            {
                return false;
            }
            int payloadLength = bytes.Length - ChecksumLength;
            Span<byte> expected = stackalloc byte[ChecksumLength];
            WriteChecksum(bytes.AsSpan(0, payloadLength), expected);
            if (!CryptographicOperations.FixedTimeEquals(expected, bytes.AsSpan(payloadLength)))
            {
                return false;
            }
            id = new Guid(bytes.AsSpan(1, IdLength));
            titleKey = new UTF8Encoding(false, throwOnInvalidBytes: true)
                .GetString(bytes, 1 + IdLength, payloadLength - 1 - IdLength);
            return id != Guid.Empty;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static void WriteChecksum(ReadOnlySpan<byte> payload, Span<byte> destination)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(payload, digest);
        digest[..ChecksumLength].CopyTo(destination);
    }
}
