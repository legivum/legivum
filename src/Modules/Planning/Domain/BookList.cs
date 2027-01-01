namespace Legivum.Modules.Planning.Domain;

// An ordered list of books that belongs to one account. Its revision moves when
// books come, go or change places, so an order chosen on an outdated screen is
// refused instead of undoing what another device did. An entry's own revision
// covers its note.
internal sealed class BookList
{
    private readonly List<BookListEntry> entries = [];

    private BookList()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid AccountId { get; private set; }
    internal BookListKind Kind { get; private set; }
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    // The entries that were loaded; those taken off are among them only when
    // they were asked for.
    internal IReadOnlyCollection<BookListEntry> Entries => entries;

    internal static BookList CreateToRead(Guid accountId, DateTimeOffset now)
    {
        if (accountId == Guid.Empty || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("List identity is invalid.");
        }
        return new BookList
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            Kind = BookListKind.ToRead,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal IReadOnlyList<BookListEntry> InOrder() =>
        [.. entries
            .Where(entry => entry.IsListed)
            .OrderBy(entry => entry.Position)
            .ThenBy(entry => entry.Id)];

    internal BookListEntry? FindWork(Guid workId) =>
        entries.FirstOrDefault(entry => entry.IsListed && entry.WorkId == workId);

    internal BookListEntry Add(
        BookListBook book,
        string? note,
        BookListRequest request,
        DateTimeOffset now)
    {
        IReadOnlyList<BookListEntry> order = InOrder();
        EnsureNotListed(book.WorkId);
        BookListEntry entry = BookListEntry.Create(
            Id,
            book,
            note,
            order.Count == 0 ? 1 : order[^1].Position + 1,
            request,
            now);
        entries.Add(entry);
        Advance(now);
        return entry;
    }

    // Puts the entry right after another one, or first. False when it is
    // already there, so a repeated move is harmless.
    internal bool Move(BookListEntry entry, Guid? afterEntryId, DateTimeOffset now)
    {
        List<BookListEntry> order = [.. InOrder()];
        int from = order.IndexOf(entry);
        if (from < 0 || afterEntryId == entry.Id)
        {
            throw new ArgumentException("The moved list entry is invalid.", nameof(entry));
        }
        order.RemoveAt(from);
        int to = afterEntryId is null
            ? 0
            : order.FindIndex(candidate => candidate.Id == afterEntryId) + 1;
        if (afterEntryId is not null && to == 0)
        {
            throw new ArgumentException("The neighbouring list entry is invalid.", nameof(afterEntryId));
        }
        if (to == from)
        {
            return false;
        }
        order.Insert(to, entry);
        Number(order);
        Advance(now);
        return true;
    }

    internal void TakeOff(
        BookListEntry entry,
        TakenOffReason reason,
        Guid? finishedAttemptId,
        DateTimeOffset now)
    {
        entry.TakeOff(reason, finishedAttemptId, now);
        Advance(now);
    }

    // Undo: the entry returns to the place it had, before whatever took it.
    internal void PutBack(BookListEntry entry, DateTimeOffset now)
    {
        List<BookListEntry> order = [.. InOrder()];
        EnsureNotListed(entry.WorkId);
        int to = order.FindIndex(candidate => candidate.Position >= entry.Position);
        order.Insert(to < 0 ? order.Count : to, entry);
        entry.PutBack(now);
        Number(order);
        Advance(now);
    }

    // For good, unlike TakeOff. The other entries keep their order.
    internal void Delete(IReadOnlySet<Guid> entryIds, DateTimeOffset now)
    {
        if (entries.RemoveAll(entry => entryIds.Contains(entry.Id)) > 0)
        {
            Advance(now);
        }
    }

    internal void Connect(BookListEntry entry, BookListBook book, DateTimeOffset now)
    {
        if (book.WorkId is Guid workId && FindWork(workId) is not null)
        {
            throw new AlreadyListedException();
        }
        entry.Connect(book, now);
    }

    private void EnsureNotListed(Guid? workId)
    {
        if (workId is Guid known && FindWork(known) is not null)
        {
            throw new AlreadyListedException();
        }
    }

    private static void Number(List<BookListEntry> order)
    {
        for (int index = 0; index < order.Count; index++)
        {
            order[index].MoveTo(index + 1);
        }
    }

    private void Advance(DateTimeOffset now)
    {
        Revision = checked(Revision + 1);
        UpdatedAt = now > UpdatedAt ? now : UpdatedAt;
    }
}

internal enum BookListKind
{
    ToRead = 1,
}

internal sealed class AlreadyListedException()
    : InvalidOperationException("The work is already on the list.");
