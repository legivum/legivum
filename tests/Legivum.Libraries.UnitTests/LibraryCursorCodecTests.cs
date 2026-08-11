using Legivum.Modules.Libraries.Features.Listing;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class LibraryCursorCodecTests
{
    [Fact]
    public void Cursor_RoundTripsWithoutLosingOrderingPrecision()
    {
        var expected = new LibraryCursor(
            new DateTimeOffset(2026, 8, 11, 15, 30, 45, TimeSpan.Zero)
                .AddTicks(1_230),
            Guid.Parse("01989d56-e1db-7d8f-8f38-4f4b5ec04de7"));

        string encoded = LibraryCursorCodec.Encode(expected);

        Assert.True(LibraryCursorCodec.TryDecode(encoded, out LibraryCursor actual));
        Assert.Equal(expected, actual);
        Assert.DoesNotContain("+", encoded, StringComparison.Ordinal);
        Assert.DoesNotContain("/", encoded, StringComparison.Ordinal);
        Assert.DoesNotContain("=", encoded, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-base64!")]
    [InlineData("AQ")]
    public void Cursor_RejectsMalformedValues(string encoded)
    {
        Assert.False(LibraryCursorCodec.TryDecode(encoded, out _));
    }

    [Fact]
    public void Cursor_RejectsSingleCharacterMutation()
    {
        string encoded = LibraryCursorCodec.Encode(new LibraryCursor(
            DateTimeOffset.UtcNow,
            Guid.CreateVersion7()));
        char replacement = encoded[^1] == 'A' ? 'B' : 'A';
        string mutated = encoded[..^1] + replacement;

        Assert.False(LibraryCursorCodec.TryDecode(mutated, out _));
    }
}
