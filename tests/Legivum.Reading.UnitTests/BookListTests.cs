using Legivum.Modules.Planning.Domain;
using Xunit;

namespace Legivum.Reading.UnitTests;

// The Planning module's list of books to read: order, uniqueness and undo.
public sealed class BookListTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Add_PutsEveryBookLastAndAdvancesTheRevision()
    {
        BookList list = CreateList("A", "B", "C");

        Assert.Equal("ABC", Order(list));
        Assert.Equal(4, list.Revision);
    }

    [Theory]
    [InlineData("A", "D", "BCDA")]
    [InlineData("D", null, "DABC")]
    [InlineData("D", "A", "ADBC")]
    [InlineData("B", "C", "ACBD")]
    [InlineData("C", "A", "ACBD")]
    public void Move_PutsTheEntryRightAfterItsNewNeighbour(string moved, string? after, string expected)
    {
        BookList list = CreateList("A", "B", "C", "D");

        Assert.True(list.Move(Find(list, moved), after is null ? null : Find(list, after).Id, Now));

        Assert.Equal(expected, Order(list));
        Assert.Equal([1, 2, 3, 4], list.InOrder().Select(entry => entry.Position));
        Assert.Equal(6, list.Revision);
        Assert.All(list.Entries, entry => Assert.Equal(1, entry.Revision));
    }

    [Theory]
    [InlineData("A", null)]
    [InlineData("B", "A")]
    [InlineData("C", "B")]
    public void Move_ToWhereTheEntryAlreadyIs_ChangesNothing(string moved, string? after)
    {
        BookList list = CreateList("A", "B", "C");

        Assert.False(list.Move(Find(list, moved), after is null ? null : Find(list, after).Id, Now));

        Assert.Equal("ABC", Order(list));
        Assert.Equal(4, list.Revision);
    }

    [Fact]
    public void Move_WithAnUnknownOrTakenOffNeighbour_IsRefusedAndKeepsEveryEntry()
    {
        BookList list = CreateList("A", "B", "C");
        BookListEntry gone = Find(list, "B");
        list.TakeOff(gone, TakenOffReason.Removed, null, Now);

        Assert.Throws<ArgumentException>(() => list.Move(Find(list, "A"), gone.Id, Now));
        Assert.Throws<ArgumentException>(() => list.Move(Find(list, "A"), Guid.CreateVersion7(), Now));
        Assert.Throws<ArgumentException>(() => list.Move(Find(list, "A"), Find(list, "A").Id, Now));
        Assert.Throws<ArgumentException>(() => list.Move(gone, null, Now));

        Assert.Equal("AC", Order(list));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    public void PutBack_ReturnsTheEntryToItsOldPlace(string title)
    {
        BookList list = CreateList("A", "B", "C");
        BookListEntry entry = Find(list, title);

        list.TakeOff(entry, TakenOffReason.Finished, Guid.CreateVersion7(), Now);
        Assert.DoesNotContain(title, Order(list), StringComparison.Ordinal);
        list.PutBack(entry, Now);

        Assert.Equal("ABC", Order(list));
        Assert.True(entry.IsListed);
        Assert.Null(entry.FinishedAttemptId);
    }

    [Fact]
    public void PutBack_AfterTheListWasReordered_KeepsEveryoneElseInOrder()
    {
        BookList list = CreateList("A", "B", "C", "D");
        BookListEntry entry = Find(list, "B");
        list.TakeOff(entry, TakenOffReason.Removed, null, Now);
        list.Move(Find(list, "D"), null, Now);

        list.PutBack(entry, Now);

        Assert.Equal("DBAC", Order(list));
    }

    [Fact]
    public void AWork_IsListedOnlyOnce_UntilItIsTakenOff()
    {
        var list = BookList.CreateToRead(Guid.CreateVersion7(), Now);
        BookListBook book = BookListBook.Known(Guid.CreateVersion7(), "The Republic", ["Plato"]);
        BookListEntry first = list.Add(book, null, Request(), Now);

        Assert.Throws<AlreadyListedException>(() => list.Add(book, null, Request(), Now));

        list.TakeOff(first, TakenOffReason.Removed, null, Now);
        list.Add(book, null, Request(), Now);
        Assert.Throws<AlreadyListedException>(() => list.PutBack(first, Now));
        Assert.Single(list.InOrder());
    }

    [Fact]
    public void Add_WhenTheListIsFull_IsRefused()
    {
        var list = BookList.CreateToRead(Guid.CreateVersion7(), Now);
        for (int index = 0; index < BookList.MaximumEntries; index++)
        {
            list.Add(BookListBook.Wanted($"Book {index}", null), null, Request(), Now);
        }

        Assert.Throws<ListFullException>(() =>
            list.Add(BookListBook.Wanted("One more", null), null, Request(), Now));
    }

    [Fact]
    public void Connect_TurnsAWantedBookIntoAKnownOne_AndKeepsPlaceAndNote()
    {
        BookList list = CreateList("A", "B", "C");
        BookListEntry wanted = Find(list, "B");
        wanted.ChangeNote("  Ayşe önerdi  ", Now);
        wanted.Decline(Guid.CreateVersion7(), Now);
        Guid workId = Guid.CreateVersion7();

        list.Connect(wanted, BookListBook.Known(workId, "İnce Memed", ["Yaşar Kemal"]), Now);

        Assert.Equal(workId, wanted.WorkId);
        Assert.Equal("İnce Memed", list.InOrder()[1].Title);
        Assert.Equal("Yaşar Kemal", wanted.Author);
        Assert.Equal("Ayşe önerdi", wanted.Note);
        Assert.Empty(wanted.DeclinedWorkIds);
        Assert.Throws<AlreadyListedException>(() =>
            list.Connect(Find(list, "A"), BookListBook.Known(workId, "İnce Memed", []), Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("Two\nlines")]
    public void Wanted_WithoutAUsableTitle_IsRefused(string? title) =>
        Assert.Throws<ArgumentException>(() => BookListBook.Wanted(title, null));

    [Fact]
    public void Known_WithMoreAuthorsThanFit_KeepsWholeNames()
    {
        string name = new('a', 140);

        BookListBook book = BookListBook.Known(Guid.CreateVersion7(), "Anthology", [name, name, name]);

        Assert.Equal($"{name}, {name}", book.Author);
    }

    private static BookList CreateList(params string[] titles)
    {
        var list = BookList.CreateToRead(Guid.CreateVersion7(), Now);
        foreach (string title in titles)
        {
            list.Add(BookListBook.Wanted(title, null), null, Request(), Now);
        }
        return list;
    }

    private static BookListRequest Request() => new(Guid.CreateVersion7(), new byte[32]);

    private static BookListEntry Find(BookList list, string title) =>
        list.Entries.Single(entry => entry.Title == title);

    private static string Order(BookList list) =>
        string.Concat(list.InOrder().Select(entry => entry.Title));
}
