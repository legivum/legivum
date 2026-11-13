using System.Buffers.Binary;
using Legivum.Modules.Media.Features.Covers;
using SkiaSharp;
using Xunit;

namespace Legivum.Media.UnitTests;

public sealed class CoverImageProcessorTests
{
    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    public void ReencodesBoundedRasterAndRejectsAppendedOrTruncatedInput(SKEncodedImageFormat format)
    {
        byte[] input = CreateImage(1800, 1200, format);
        EncodedCover output = Assert.IsType<EncodedCover>(CoverImageProcessor.Encode(input, CancellationToken.None));
        Assert.Equal(1600, output.Width);
        Assert.Equal(1067, output.Height);
        Assert.InRange(output.Bytes.Length, 1, CoverImageProcessor.MaximumOutputBytes);
        Assert.Equal(0xff, output.Bytes[0]);
        Assert.Equal(0xd8, output.Bytes[1]);
        Assert.Null(CoverImageProcessor.Encode([.. input, 60, 115, 118, 103, 62], CancellationToken.None));
        Assert.Null(CoverImageProcessor.Encode(input.AsSpan(0, input.Length - 4), CancellationToken.None));
        using var decoded = SKBitmap.Decode(output.Bytes);
        Assert.Equal(output.Width, decoded.Width);
    }

    [Fact]
    public void RejectsActiveUnsupportedOversizedAndPixelBombInput()
    {
        Assert.Null(CoverImageProcessor.Encode("<svg xmlns='http://www.w3.org/2000/svg'></svg>"u8, CancellationToken.None));
        Assert.Null(CoverImageProcessor.Encode(new byte[CoverImageProcessor.MaximumInputBytes + 1], CancellationToken.None));
        Assert.Null(CoverImageProcessor.Encode(CreateImage(8193, 1, SKEncodedImageFormat.Png), CancellationToken.None));
        Assert.Null(CoverImageProcessor.Encode(CreateImage(4001, 4000, SKEncodedImageFormat.Png), CancellationToken.None));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => CoverImageProcessor.Encode(
            CreateImage(10, 10, SKEncodedImageFormat.Png), cancellation.Token));
    }

    [Fact]
    public void CapacityIsAcquiredBeforeInputCanBeBufferedAndReleasedExactlyOnce()
    {
        using var processor = new CoverImageProcessor();
        using IDisposable first = Assert.IsAssignableFrom<IDisposable>(processor.TryAcquire());
        using IDisposable second = Assert.IsAssignableFrom<IDisposable>(processor.TryAcquire());
        Assert.Null(processor.TryAcquire());
        first.Dispose();
        first.Dispose();
        using IDisposable next = Assert.IsAssignableFrom<IDisposable>(processor.TryAcquire());
        Assert.Null(processor.TryAcquire());
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(2, 1, 0)]
    [InlineData(3, 1, 1)]
    [InlineData(4, 0, 1)]
    [InlineData(5, 0, 0)]
    [InlineData(6, 1, 0)]
    [InlineData(7, 1, 1)]
    [InlineData(8, 0, 1)]
    public void AppliesExifOrientationAndStripsMetadata(int orientation, int cornerX, int cornerY)
    {
        byte[] original = CreateImage(120, 80, SKEncodedImageFormat.Jpeg);
        byte[] exif = [0xff, 0xe1, 0, 34, 69, 120, 105, 102, 0, 0,
            73, 73, 42, 0, 8, 0, 0, 0, 1, 0, 18, 1, 3, 0, 1, 0, 0, 0,
            (byte)orientation, 0, 0, 0, 0, 0, 0, 0];
        byte[] input = [.. original.AsSpan(0, 2), .. exif, .. original.AsSpan(2)];
        EncodedCover output = Assert.IsType<EncodedCover>(CoverImageProcessor.Encode(input, CancellationToken.None));
        Assert.Equal(orientation <= 4 ? 120 : 80, output.Width);
        Assert.Equal(orientation <= 4 ? 80 : 120, output.Height);
        Assert.False(output.Bytes.AsSpan().IndexOf("Exif"u8) >= 0);
        using var image = SKBitmap.Decode(output.Bytes);
        SKColor pixel = image.GetPixel(cornerX == 0 ? 10 : output.Width - 11, cornerY == 0 ? 10 : output.Height - 11);
        Assert.True(pixel.Red > 200 && pixel.Blue < 50 && pixel.Green < 50);
    }

    [Fact]
    public void RejectsAnimatedPngRatherThanSilentlySelectingOneFrame()
    {
        byte[] image = CreateImage(10, 10, SKEncodedImageFormat.Png);
        byte[] animationChunk = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(animationChunk, 8);
        "acTL"u8.CopyTo(animationChunk.AsSpan(4));
        byte[] animated = [.. image.AsSpan(0, 33), .. animationChunk, .. image.AsSpan(33)];
        Assert.Null(CoverImageProcessor.Encode(animated, CancellationToken.None));
    }

    private static byte[] CreateImage(int width, int height, SKEncodedImageFormat format)
    {
        using var image = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(image))
        {
            canvas.Clear(SKColors.Blue);
            using var paint = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(0, 0, width / 2f, height / 2f, paint);
        }
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }
}
