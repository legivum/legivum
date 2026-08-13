using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;

namespace Legivum.Modules.Libraries.Features.Listing;

internal static class DescendingCursorTokenCodec
{
    private const byte Version = 1;
    private const int PayloadLength = 25;
    private const int ChecksumLength = 8;
    private const int EncodedLength = PayloadLength + ChecksumLength;

    internal static string Encode(DateTimeOffset positionAt, Guid id)
    {
        if (positionAt.Offset != TimeSpan.Zero || id == Guid.Empty)
        {
            throw new ArgumentException("Cursor position is invalid.");
        }

        Span<byte> bytes = stackalloc byte[EncodedLength];
        bytes[0] = Version;
        BinaryPrimitives.WriteInt64BigEndian(
            bytes[1..9],
            positionAt.UtcDateTime.Ticks);
        id.TryWriteBytes(bytes[9..PayloadLength]);
        WriteChecksum(bytes[..PayloadLength], bytes[PayloadLength..]);
        return WebEncoders.Base64UrlEncode(bytes);
    }

    internal static bool TryDecode(
        string? encoded,
        out DateTimeOffset positionAt,
        out Guid id)
    {
        positionAt = default;
        id = Guid.Empty;
        if (string.IsNullOrEmpty(encoded))
        {
            return false;
        }

        try
        {
            byte[] bytes = WebEncoders.Base64UrlDecode(encoded);
            if (bytes.Length != EncodedLength ||
                bytes[0] != Version ||
                !string.Equals(
                    WebEncoders.Base64UrlEncode(bytes),
                    encoded,
                    StringComparison.Ordinal))
            {
                return false;
            }

            Span<byte> expectedChecksum = stackalloc byte[ChecksumLength];
            WriteChecksum(bytes.AsSpan(0, PayloadLength), expectedChecksum);
            if (!CryptographicOperations.FixedTimeEquals(
                expectedChecksum,
                bytes.AsSpan(PayloadLength, ChecksumLength)))
            {
                return false;
            }

            long ticks = BinaryPrimitives.ReadInt64BigEndian(
                bytes.AsSpan(1, sizeof(long)));
            positionAt = new DateTimeOffset(ticks, TimeSpan.Zero);
            id = new Guid(bytes.AsSpan(9, 16));
            return id != Guid.Empty;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static void WriteChecksum(
        ReadOnlySpan<byte> payload,
        Span<byte> destination)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(payload, digest);
        digest[..ChecksumLength].CopyTo(destination);
        CryptographicOperations.ZeroMemory(digest);
    }
}
