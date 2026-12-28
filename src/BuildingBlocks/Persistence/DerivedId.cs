using System.Security.Cryptography;
using System.Text.Json;

namespace Legivum.BuildingBlocks.Persistence;

/// <summary>
/// An ID made from what it stands for, so that doing the same thing again
/// meets the first record instead of making another one.
/// </summary>
public static class DerivedId
{
    public static Guid From(string purpose, params object[] parts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        ArgumentNullException.ThrowIfNull(parts);
        // JSON keeps the parts apart: ("a", "bc") is not ("ab", "c").
        byte[] hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes<object[]>([purpose, .. parts]));
        Span<byte> id = hash.AsSpan(0, 16);
        // Version 8 of RFC 9562: the content is the application's own.
        id[6] = (byte)(id[6] & 0x0F | 0x80);
        id[8] = (byte)(id[8] & 0x3F | 0x80);
        return new Guid(id, bigEndian: true);
    }
}
