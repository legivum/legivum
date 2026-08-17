using Legivum.Modules.Libraries.Domain;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class LocationTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithValidValues_CreatesVersionSevenLocation()
    {
        Guid libraryId = Guid.CreateVersion7();
        Guid parentId = Guid.CreateVersion7();
        Guid actorId = Guid.CreateVersion7();
        Guid requestId = Guid.CreateVersion7();

        Location location = Location.Create(
            libraryId,
            parentId,
            "  Shelf 3  ",
            "Shelf",
            "Ancient philosophy",
            depth: 3,
            sortOrder: 20,
            actorId,
            requestId,
            Now);

        Assert.Equal(7, location.Id.Version);
        Assert.Equal(libraryId, location.LibraryId);
        Assert.Equal(parentId, location.ParentLocationId);
        Assert.Equal("Shelf 3", location.Name);
        Assert.Equal("Shelf", location.Type);
        Assert.Equal("Ancient philosophy", location.Description);
        Assert.Equal(3, location.Depth);
        Assert.Equal(20, location.SortOrder);
        Assert.Equal(actorId, location.CreatedByAccountId);
        Assert.Equal(requestId, location.CreationRequestId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("line\nbreak")]
    [InlineData("contains\0nul")]
    public void Create_WithInvalidName_RejectsValue(string name)
    {
        Assert.Throws<ArgumentException>(() => Create(name: name));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(17)]
    public void Create_WithDepthOutsideBound_RejectsValue(int depth)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(depth: depth));
    }

    [Fact]
    public void Create_WithRootDepthAndParent_RejectsValue()
    {
        Assert.Throws<ArgumentException>(() => Create(
            parentLocationId: Guid.CreateVersion7(),
            depth: 0));
    }

    private static Location Create(
        string name = "Shelf",
        Guid? parentLocationId = null,
        int depth = 0) =>
        Location.Create(
            Guid.CreateVersion7(),
            parentLocationId,
            name,
            null,
            null,
            depth,
            sortOrder: 0,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Now);
}
