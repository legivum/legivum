using System.Buffers.Binary;
using SkiaSharp;

namespace Legivum.Modules.Media.Features.Covers;

internal sealed record EncodedCover(byte[] Bytes, int Width, int Height);

internal sealed class CoverImageProcessor : IDisposable
{
    internal const int MaximumInputBytes = 8 * 1024 * 1024;
    internal const int MaximumOutputBytes = 1024 * 1024;
    internal const int MaximumPixels = 16_000_000;
    private readonly SemaphoreSlim slots = new(2, 2);

    internal IDisposable? TryAcquire() => slots.Wait(0) ? new SlotLease(slots) : null;

    internal static EncodedCover? Encode(ReadOnlySpan<byte> input, CancellationToken cancellationToken)
    {
        if (input.Length is < 8 or > MaximumInputBytes || !HasCompleteContainer(input))
        {
            return null;
        }
        cancellationToken.ThrowIfCancellationRequested();
        using var data = SKData.CreateCopy(input);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png) ||
            codec.FrameCount > 1 || codec.Info.Width is < 1 or > 8192 || codec.Info.Height is < 1 or > 8192 ||
            (long)codec.Info.Width * codec.Info.Height > MaximumPixels)
        {
            return null;
        }
        using var source = new SKBitmap(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (codec.GetPixels(source.Info, source.GetPixels()) != SKCodecResult.Success)
        {
            return null;
        }
        // SKImage can share immutable pixels. A mutable bitmap forces another
        // full decoded raster copy, doubling peak memory for parallel uploads.
        source.SetImmutable();
        cancellationToken.ThrowIfCancellationRequested();
        bool swapped = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or
            SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int orientedWidth = swapped ? source.Height : source.Width;
        int orientedHeight = swapped ? source.Width : source.Height;
        double factor = Math.Min(1, 1600d / Math.Max(orientedWidth, orientedHeight));
        int width = Math.Max(1, (int)Math.Round(orientedWidth * factor));
        int height = Math.Max(1, (int)Math.Round(orientedHeight * factor));
        using var result = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(result))
        {
            canvas.Clear(SKColors.White);
            canvas.Scale((float)width / orientedWidth, (float)height / orientedHeight);
            ApplyOrientation(canvas, codec.EncodedOrigin, source.Width, source.Height);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, SKRect.Create(source.Width, source.Height), new SKSamplingOptions(SKFilterMode.Linear));
        }
        result.SetImmutable();
        using var outputImage = SKImage.FromBitmap(result);
        foreach (int quality in new[] { 85, 70, 55 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var encoded = outputImage.Encode(SKEncodedImageFormat.Jpeg, quality);
            if (encoded is not null && encoded.Size <= MaximumOutputBytes)
            {
                return new EncodedCover(encoded.ToArray(), width, height);
            }
        }
        return null;
    }

    private static void ApplyOrientation(SKCanvas canvas, SKEncodedOrigin origin, int width, int height)
    {
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Translate(width, 0); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: canvas.Translate(width, height); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft: canvas.Translate(0, height); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(height, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(height, width); canvas.RotateDegrees(90); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, width); canvas.RotateDegrees(-90); break;
        }
    }

    // Detect an actual end of the supported container, rather than trusting a
    // decoder that may accept a truncated image or ignore an appended payload.
    private static bool HasCompleteContainer(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        {
            int offset = 8;
            bool header = false;
            while (offset <= bytes.Length - 12)
            {
                uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);
                if (length > bytes.Length - offset - 12) return false;
                ReadOnlySpan<byte> kind = bytes.Slice(offset + 4, 4);
                if (!header)
                {
                    if (!kind.SequenceEqual("IHDR"u8) || length != 13) return false;
                    header = true;
                }
                else if (kind.SequenceEqual("IHDR"u8)) return false;
                if (kind.SequenceEqual("acTL"u8)) return false;
                offset += checked((int)length + 12);
                if (kind.SequenceEqual("IEND"u8)) return length == 0 && offset == bytes.Length;
            }
            return false;
        }
        if (bytes[0] != 0xff || bytes[1] != 0xd8) return false;
        int position = 2;
        bool scan = false;
        while (position < bytes.Length)
        {
            if (bytes[position++] != 0xff)
            {
                if (!scan) return false;
                continue;
            }
            while (position < bytes.Length && bytes[position] == 0xff) position++;
            if (position == bytes.Length) return false;
            byte marker = bytes[position++];
            if (scan && (marker == 0 || marker is >= 0xd0 and <= 0xd7)) continue;
            if (marker == 0xd9) return scan && position == bytes.Length;
            if (marker is 0 or 0xd8 || position > bytes.Length - 2) return false;
            int segmentLength = BinaryPrimitives.ReadUInt16BigEndian(bytes[position..]);
            if (segmentLength < 2 || segmentLength > bytes.Length - position) return false;
            position += segmentLength;
            scan = marker == 0xda;
        }
        return false;
    }

    public void Dispose() => slots.Dispose();

    private sealed class SlotLease(SemaphoreSlim slots) : IDisposable
    {
        private bool released;
        public void Dispose()
        {
            if (released) return;
            released = true;
            slots.Release();
        }
    }
}
