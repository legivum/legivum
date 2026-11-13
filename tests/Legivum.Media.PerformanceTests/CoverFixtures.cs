using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Legivum.Modules.Media.Features.Covers;
using SkiaSharp;

namespace Legivum.Media.PerformanceTests;

internal static class CoverFixtures
{
    internal static byte[] SmallPng() => Image(2, 2, SKEncodedImageFormat.Png, entropy: false);

    internal static IEnumerable<(string Name, byte[] Bytes, bool Accepted)> Create()
    {
        yield return ("max-pixel-entropy-png", Image(4000, 4000, SKEncodedImageFormat.Png, entropy: true), true);
        byte[] jpeg = Image(4000, 4000, SKEncodedImageFormat.Jpeg, entropy: true);
        yield return ("max-byte-pixel-entropy-jpeg", PadJpeg(jpeg), true);
        yield return ("pixel-bomb-png", Image(4001, 4000, SKEncodedImageFormat.Png, entropy: false), false);
        yield return ("truncated-max-byte-jpeg", PadJpeg(jpeg)[..^2], false);
    }

    private static byte[] Image(int width, int height, SKEncodedImageFormat format, bool entropy)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        Span<uint> pixels = MemoryMarshal.Cast<byte, uint>(bitmap.GetPixelSpan());
        uint random = 0x12345678;
        for (int index = 0; index < pixels.Length; index++)
        {
            random ^= random << 13;
            random ^= random >> 17;
            random ^= random << 5;
            // PNG has random four-level grayscale (two bits of entropy/pixel),
            // JPEG full RGB noise. Both exercise maximum decoded allocation.
            uint color = format == SKEncodedImageFormat.Png
                ? ((random & 3) * 85) * 0x010101
                : random & 0xffffff;
            pixels[index] = 0xff000000 | (entropy ? color : 0x24493e);
        }
        using SKData data = bitmap.Encode(format, 50);
        return data.ToArray();
    }

    private static byte[] PadJpeg(byte[] jpeg)
    {
        int padding = CoverImageProcessor.MaximumInputBytes - jpeg.Length;
        if (padding < 4) throw new InvalidOperationException("JPEG fixture exceeds the input budget.");
        var result = new byte[CoverImageProcessor.MaximumInputBytes];
        jpeg.AsSpan(0, 2).CopyTo(result);
        int position = 2;
        while (padding > 0)
        {
            int length = Math.Min(padding, 65_537);
            if (padding - length is > 0 and < 4) length -= 4;
            result[position] = 0xff;
            result[position + 1] = 0xef; // Valid private APP15 metadata, stripped by re-encoding.
            BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(position + 2), (ushort)(length - 2));
            position += length;
            padding -= length;
        }
        jpeg.AsSpan(2).CopyTo(result.AsSpan(position));
        return result;
    }
}
