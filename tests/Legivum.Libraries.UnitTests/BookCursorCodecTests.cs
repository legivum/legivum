using Legivum.Modules.Libraries.Features.Books;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class BookCursorCodecTests
{
    [Fact]
    public void Cursor_RoundTripsTheExactCopyPosition()
    {
        var expected = new BookCursor(
            new DateTimeOffset(2026, 8, 13, 15, 30, 45, TimeSpan.Zero)
                .AddTicks(1_230),
            Guid.Parse("01989d56-e1db-7d8f-8f38-4f4b5ec04de7"));

        string encoded = BookCursorCodec.Encode(expected);

        Assert.True(BookCursorCodec.TryDecode(encoded, out BookCursor actual));
        Assert.Equal(expected, actual);
        Assert.DoesNotContain("=", encoded, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-base64!")]
    [InlineData("AQ")]
    public void Cursor_RejectsMalformedValues(string encoded)
    {
        Assert.False(BookCursorCodec.TryDecode(encoded, out _));
    }

    [Fact]
    public void Cursor_RejectsMutation()
    {
        string encoded = BookCursorCodec.Encode(new BookCursor(
            DateTimeOffset.UtcNow,
            Guid.CreateVersion7()));
        char replacement = encoded[^1] == 'A' ? 'B' : 'A';

        Assert.False(BookCursorCodec.TryDecode(encoded[..^1] + replacement, out _));
    }
}
