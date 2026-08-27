using Legivum.Modules.Libraries.Domain;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class LibraryTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 11, 12, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Create_DefaultsToHiddenAndPreservesExplicitProfileVisibility()
    {
        Library hidden = Library.Create(
            "Private shelves",
            null,
            Guid.CreateVersion7(),
            Guid.NewGuid(),
            Now);
        Library visible = Library.Create(
            "Shared shelves",
            null,
            Guid.CreateVersion7(),
            Guid.NewGuid(),
            Now,
            isVisibleOnProfile: true);

        Assert.False(hidden.IsVisibleOnProfile);
        Assert.True(visible.IsVisibleOnProfile);
    }

    [Fact]
    public void Create_WithValidMetadata_CreatesVersionSevenLibrary()
    {
        Guid creatorAccountId = Guid.CreateVersion7();
        Guid creationRequestId = Guid.CreateVersion7();

        Library library = Library.Create(
            "  History of Philosophy  ",
            "A chronological reading collection.",
            creatorAccountId,
            creationRequestId,
            Now);

        Assert.NotEqual(Guid.Empty, library.Id);
        Assert.Equal(7, library.Id.Version);
        Assert.Equal("History of Philosophy", library.Name);
        Assert.Equal("A chronological reading collection.", library.Description);
        Assert.Equal(creatorAccountId, library.CreatedByAccountId);
        Assert.Equal(creationRequestId, library.CreationRequestId);
        Assert.Equal(Now, library.CreatedAt);
        Assert.Equal(Now, library.UpdatedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Create_WithAbsentDescription_CanonicalizesToNull(string? description)
    {
        Library library = CreateLibrary("Library", description);

        Assert.Null(library.Description);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("  Preserve both edges  ")]
    [InlineData("First line\r\nSecond line")]
    [InlineData("Felsefe 📚 tarihi")]
    public void Create_WithNonEmptyDescription_PreservesValueVerbatim(string description)
    {
        Library library = CreateLibrary("Library", description);

        Assert.Equal(description, library.Description);
    }

    [Fact]
    public void Create_NameLengthCountsUnicodeScalarsRatherThanUtf16CodeUnits()
    {
        string maximumLengthName = string.Concat(Enumerable.Repeat("📚", 120));

        Library library = CreateLibrary(maximumLengthName, null);

        Assert.Equal(maximumLengthName, library.Name);
        Assert.Equal(240, library.Name.Length);
    }

    [Fact]
    public void Create_DescriptionLengthCountsUnicodeScalarsRatherThanUtf16CodeUnits()
    {
        string maximumLengthDescription = string.Concat(Enumerable.Repeat("📚", 2_000));

        Library library = CreateLibrary("Library", maximumLengthDescription);

        Assert.Equal(maximumLengthDescription, library.Description);
        Assert.Equal(4_000, library.Description!.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Line\nBreak")]
    [InlineData("Line\rBreak")]
    [InlineData("Contains\0Nul")]
    public void Create_WithInvalidName_RejectsValue(string? name)
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            CreateLibrary(name!, null));

        Assert.Equal("name", exception.ParamName);
        Assert.StartsWith("Library name is invalid.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_WithNameOverScalarLimit_RejectsValue()
    {
        string name = string.Concat(Enumerable.Repeat("📚", 121));

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            CreateLibrary(name, null));

        Assert.Equal("name", exception.ParamName);
        Assert.StartsWith("Library name is invalid.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_WithInvalidUnicodeInName_RejectsValue()
    {
        string invalidUnicode = new('\uD800', 1);

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            CreateLibrary(invalidUnicode, null));

        Assert.Equal("name", exception.ParamName);
        Assert.StartsWith("Library name is invalid.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_WithDescriptionOverScalarLimit_RejectsValue()
    {
        string description = string.Concat(Enumerable.Repeat("📚", 2_001));

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            CreateLibrary("Library", description));

        Assert.Equal("description", exception.ParamName);
        Assert.StartsWith("Library description is invalid.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_WithNulInDescription_RejectsValue()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            CreateLibrary("Library", "Contains\0Nul"));

        Assert.Equal("description", exception.ParamName);
        Assert.StartsWith("Library description is invalid.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_WithInvalidUnicodeInDescription_RejectsValue()
    {
        string invalidUnicode = new('\uDC00', 1);

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            CreateLibrary("Library", invalidUnicode));

        Assert.Equal("description", exception.ParamName);
        Assert.StartsWith("Library description is invalid.", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Create_WithEmptyCreationIdentity_RejectsValue(
        bool emptyCreatorAccountId,
        bool emptyCreationRequestId)
    {
        Guid creatorAccountId = emptyCreatorAccountId ? Guid.Empty : Guid.CreateVersion7();
        Guid creationRequestId = emptyCreationRequestId ? Guid.Empty : Guid.CreateVersion7();

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            Library.Create("Library", null, creatorAccountId, creationRequestId, Now));

        Assert.StartsWith(
            "Library creation identity is invalid.",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Create_WithNonUtcTimestamp_RejectsValue()
    {
        var nonUtcNow = new DateTimeOffset(2026, 8, 11, 15, 30, 0, TimeSpan.FromHours(3));

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            Library.Create(
                "Library",
                null,
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                nonUtcNow));

        Assert.Equal("now", exception.ParamName);
        Assert.StartsWith("Timestamp must use UTC.", exception.Message, StringComparison.Ordinal);
    }

    private static Library CreateLibrary(string name, string? description) =>
        Library.Create(
            name,
            description,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Now);
}
