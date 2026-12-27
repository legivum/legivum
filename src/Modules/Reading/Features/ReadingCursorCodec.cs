using System.Buffers.Binary;

namespace Legivum.Modules.Reading.Features;

internal readonly record struct ReadingCursor(DateTimeOffset At, Guid Id);

internal static class ReadingCursorCodec
{
    private const int TokenByteCount = sizeof(long) + 16;

    internal static string Encode(ReadingCursor cursor)
    {
        Span<byte> bytes = stackalloc byte[TokenByteCount];
        BinaryPrimitives.WriteInt64BigEndian(bytes, cursor.At.UtcTicks);
        cursor.Id.TryWriteBytes(bytes[sizeof(long)..], bigEndian: true, out _);
        return Convert.ToBase64String(bytes);
    }

    // A list that puts open readings first also has to know which part it is in.
    // A cursor without the mark, as older versions gave, is among the ended ones.
    private const string OpenMark = "open.";

    internal static string EncodeOpenFirst(bool isOpen, ReadingCursor cursor) =>
        (isOpen ? OpenMark : string.Empty) + Encode(cursor);

    internal static bool TryDecodeOpenFirst(string? encoded, out bool isOpen, out ReadingCursor cursor)
    {
        isOpen = encoded?.StartsWith(OpenMark, StringComparison.Ordinal) == true;
        return TryDecode(isOpen ? encoded![OpenMark.Length..] : encoded, out cursor);
    }

    internal static bool TryDecode(string? encoded, out ReadingCursor cursor)
    {
        cursor = default;
        if (encoded is null)
        {
            return true;
        }

        Span<byte> bytes = stackalloc byte[TokenByteCount];
        if (!Convert.TryFromBase64String(encoded, bytes, out int written) ||
            written != TokenByteCount)
        {
            return false;
        }

        long ticks = BinaryPrimitives.ReadInt64BigEndian(bytes);
        if (ticks < DateTimeOffset.MinValue.UtcTicks ||
            ticks > DateTimeOffset.MaxValue.UtcTicks)
        {
            return false;
        }

        var readingId = new Guid(bytes[sizeof(long)..], bigEndian: true);
        if (readingId == Guid.Empty)
        {
            return false;
        }

        cursor = new ReadingCursor(new DateTimeOffset(ticks, TimeSpan.Zero), readingId);
        return true;
    }
}
