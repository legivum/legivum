using Legivum.Modules.Media.Contracts;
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
        Assert.True(cover.TryReplace(0, CoverSide.Front, firstObject));
        Assert.False(cover.TryReplace(0, CoverSide.Front, Guid.NewGuid()));
        Assert.Equal(firstObject, cover.ObjectId);
        Assert.True(cover.TryReplace(1, CoverSide.Front, null));
        Assert.Null(cover.ObjectId);
        Assert.Equal(2, cover.Revision);
        Assert.False(cover.TryReplace(0, CoverSide.Front, Guid.NewGuid()));
        Assert.True(cover.TryReplace(2, CoverSide.Front, Guid.NewGuid()));
        Assert.Equal(3, cover.Revision);
    }

    [Fact]
    public void DesignSharesTheRevisionAndKeepsThePhoto()
    {
        BookCover cover = BookCover.Create(Guid.NewGuid(), Guid.NewGuid());
        Guid photo = Guid.NewGuid();
        Assert.True(cover.TryReplace(0, CoverSide.Front, photo));
        Assert.True(cover.TrySetDesign(1, "minimal:15"));
        Assert.Equal(photo, cover.ObjectId);
        Assert.Equal("minimal:15", cover.Design);
        Assert.False(cover.TrySetDesign(1, "band:0"));
        Assert.True(cover.TryReplace(2, CoverSide.Front, null));
        Assert.Equal("minimal:15", cover.Design);
        Assert.True(cover.TrySetDesign(3, null));
        Assert.Null(cover.Design);
        Assert.Equal(4, cover.Revision);
        Assert.Throws<ArgumentException>(() => cover.TrySetDesign(4, "band:16"));
    }

    [Fact]
    public void SpineAndFrontAreReplacedIndependentlyUnderOneRevision()
    {
        BookCover cover = BookCover.Create(Guid.NewGuid(), Guid.NewGuid());
        Guid front = Guid.NewGuid();
        Guid spine = Guid.NewGuid();
        Assert.True(cover.TryReplace(0, CoverSide.Front, front));
        Assert.False(cover.TryReplace(0, CoverSide.Spine, spine));
        Assert.True(cover.TryReplace(1, CoverSide.Spine, spine));
        Assert.Equal(front, cover.ObjectOf(CoverSide.Front));
        Assert.Equal(spine, cover.ObjectOf(CoverSide.Spine));
        Assert.True(cover.TryReplace(2, CoverSide.Front, null));
        Assert.Null(cover.ObjectId);
        Assert.Equal(spine, cover.SpineObjectId);
        Assert.Equal(3, cover.Revision);
    }

    [Theory]
    [InlineData("classic:0", true)]
    [InlineData("band:9", true)]
    [InlineData("rules:10", true)]
    [InlineData("minimal:15", true)]
    [InlineData(null, true)]
    [InlineData("minimal:16", false)]
    [InlineData("band:01", false)]
    [InlineData("band:-1", false)]
    [InlineData("Band:1", false)]
    [InlineData("band:", false)]
    [InlineData("neon:1", false)]
    [InlineData("band:1:2", false)]
    [InlineData("", false)]
    public void DesignVocabularyIsClosed(string? design, bool valid)
    {
        Assert.Equal(valid, CoverDesign.IsValid(design));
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
