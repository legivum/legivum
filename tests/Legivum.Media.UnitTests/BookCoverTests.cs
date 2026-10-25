using Legivum.Modules.Media.Domain;
using Xunit;

namespace Legivum.Media.UnitTests;

public sealed class BookCoverTests
{
    [Fact]
    public void RemovalRetainsRevisionAndRejectsStaleAbsentVersion()
    {
        BookCover cover = BookCover.Create(Guid.NewGuid(), Guid.NewGuid());
        Guid firstObject = Guid.NewGuid();
        Assert.True(cover.TryReplace(0, firstObject));
        Assert.False(cover.TryReplace(0, Guid.NewGuid()));
        Assert.Equal(firstObject, cover.ObjectId);
        Assert.True(cover.TryReplace(1, null));
        Assert.Null(cover.ObjectId);
        Assert.Equal(2, cover.Revision);
        Assert.False(cover.TryReplace(0, Guid.NewGuid()));
        Assert.True(cover.TryReplace(2, Guid.NewGuid()));
        Assert.Equal(3, cover.Revision);
    }

    [Fact]
    public void InvalidObjectCannotBecomeReady()
    {
        Assert.Throws<ArgumentException>(() => CoverObject.Create(Guid.NewGuid(), new string('a', 64),
            1_048_577, 100, 100, 100, DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => CoverObject.Create(Guid.NewGuid(), new string('a', 64),
            100, 100, 1601, 100, DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => CoverObject.Create(Guid.Empty, new string('a', 64),
            100, 100, 100, 100, DateTimeOffset.UtcNow));
    }
}
