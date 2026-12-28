using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Features.Imports;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class BookImportMatchingTests
{
    [Theory]
    [InlineData("0441478123", "9780441478125", "0441478123")]
    [InlineData("978-0-441-47812-5", "9780441478125", "0441478123")]
    [InlineData("080442957X", "9780804429573", "080442957X")]
    [InlineData("9780804429573", "9780804429573", "080442957X")]
    // Numbers that start with 979 have no shorter form.
    [InlineData("9791032305690", "9791032305690", null)]
    [InlineData("9780441478120", null, null)]
    [InlineData(null, null, null)]
    public void BothForms_KnowsTheSameBookByEitherNumber(string? isbn, string? isbn13, string? isbn10) =>
        Assert.Equal((isbn13, isbn10), LibraryBookImporter.BothForms(isbn));

    [Theory]
    [InlineData("J.R.R. Tolkien", "John Ronald Reuel Tolkien", true)]
    [InlineData("Yaşar Kemal", "YASAR KEMAL", true)]
    [InlineData("Emily Dickinson", "W. B. Yeats", false)]
    [InlineData(null, "Emily Dickinson", true)]
    [InlineData("Emily Dickinson", null, true)]
    public void MayShareAuthor_GoesBySurname(string? left, string? right, bool expected) =>
        Assert.Equal(expected, LibraryBookImporter.MayShareAuthor(
            left is null ? null : [left],
            right is null ? [] : [right]));

    [Fact]
    public void DerivedId_IsTheSameForTheSamePartsOnly()
    {
        var library = Guid.Parse("0198ba45-4b40-7d87-b299-5099e34e0001");
        Guid id = DerivedId.From("copy", library, "goodreads:1");

        // Written down: a change would make every earlier import look new.
        Assert.Equal(Guid.Parse("9d70d6b7-f61f-8c07-af7a-65eec25c8e9d"), id);
        Assert.Equal(8, id.Version);
        Assert.NotEqual(id, DerivedId.From("copy", library, "goodreads:2"));
        Assert.NotEqual(id, DerivedId.From("note", library, "goodreads:1"));
        Assert.NotEqual(DerivedId.From("copy", "a", "bc"), DerivedId.From("copy", "ab", "c"));
    }
}
