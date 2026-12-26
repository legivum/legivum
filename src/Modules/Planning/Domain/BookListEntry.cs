namespace Legivum.Modules.Planning.Domain;

// A book on a list: a work Legivum knows, or a book the reader does not have
// yet, kept as the title and author they typed. The title and author of a known
// work are remembered so the entry stays readable when its library goes away.
internal sealed class BookListEntry
{
    internal const int MaximumDeclinedWorks = 50;

    private BookListEntry()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid ListId { get; private set; }
    internal Guid? WorkId { get; private set; }
    internal string Title { get; private set; } = string.Empty;
    internal string? Author { get; private set; }
    internal string? Note { get; private set; }
    internal int Position { get; private set; }

    // Works the reader said are not this book, so they are not offered again.
    internal Guid[] DeclinedWorkIds { get; private set; } = [];
    internal DateTimeOffset? TakenOffAt { get; private set; }
    internal TakenOffReason? TakenOffReason { get; private set; }
    internal Guid? FinishedAttemptId { get; private set; }
    internal Guid CreationRequestId { get; private set; }
    internal byte[] CreationFingerprint { get; private set; } = [];
    internal long Revision { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    internal bool IsListed => TakenOffAt is null;

    internal static BookListEntry Create(
        Guid listId,
        BookListBook book,
        string? note,
        int position,
        BookListRequest request,
        DateTimeOffset now)
    {
        if (listId == Guid.Empty || request.Id == Guid.Empty || request.Fingerprint.Length != 32)
        {
            throw new ArgumentException("List entry identity is invalid.");
        }
        return new BookListEntry
        {
            Id = Guid.CreateVersion7(),
            ListId = listId,
            WorkId = book.WorkId,
            Title = book.Title,
            Author = book.Author,
            Note = PlanningText.Note(note),
            Position = position,
            CreationRequestId = request.Id,
            CreationFingerprint = request.Fingerprint,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    internal bool ChangeNote(string? note, DateTimeOffset now)
    {
        string? canonical = PlanningText.Note(note);
        if (canonical == Note)
        {
            return false;
        }
        Note = canonical;
        Advance(now);
        return true;
    }

    // Mends what was typed. The title of a known work comes from the library.
    internal void Correct(BookListBook book, string? note, DateTimeOffset now)
    {
        if (WorkId is not null || book.WorkId is not null)
        {
            throw new InvalidOperationException("The list entry is not a typed book.");
        }
        string? canonicalNote = PlanningText.Note(note);
        if (book.Title == Title && book.Author == Author && canonicalNote == Note)
        {
            return;
        }
        Title = book.Title;
        Author = book.Author;
        Note = canonicalNote;
        Advance(now);
    }

    internal void Connect(BookListBook book, DateTimeOffset now)
    {
        if (WorkId is not null || book.WorkId is null)
        {
            throw new InvalidOperationException("The list entry cannot be connected.");
        }
        WorkId = book.WorkId;
        Title = book.Title;
        Author = book.Author;
        DeclinedWorkIds = [];
        Advance(now);
    }

    internal bool Decline(Guid workId, DateTimeOffset now)
    {
        if (workId == Guid.Empty)
        {
            throw new ArgumentException("Declined work is invalid.", nameof(workId));
        }
        if (WorkId is not null || DeclinedWorkIds.Contains(workId))
        {
            return false;
        }
        DeclinedWorkIds = [.. DeclinedWorkIds.TakeLast(MaximumDeclinedWorks - 1), workId];
        Advance(now);
        return true;
    }

    internal void MoveTo(int position) => Position = position;

    internal void TakeOff(TakenOffReason reason, Guid? finishedAttemptId, DateTimeOffset now)
    {
        TakenOffAt = now;
        TakenOffReason = reason;
        FinishedAttemptId = finishedAttemptId;
        Advance(now);
    }

    internal void PutBack(DateTimeOffset now)
    {
        TakenOffAt = null;
        TakenOffReason = null;
        FinishedAttemptId = null;
        Advance(now);
    }

    private void Advance(DateTimeOffset now)
    {
        Revision = checked(Revision + 1);
        UpdatedAt = now > UpdatedAt ? now : UpdatedAt;
    }
}

internal enum TakenOffReason
{
    Removed = 1,
    Finished = 2,
}

internal sealed record BookListBook
{
    private BookListBook(Guid? workId, string title, string? author)
    {
        WorkId = workId;
        Title = title;
        Author = author;
    }

    internal Guid? WorkId { get; }
    internal string Title { get; }
    internal string? Author { get; }

    internal static BookListBook Known(Guid workId, string title, IEnumerable<string> authors) =>
        workId == Guid.Empty
            ? throw new ArgumentException("Listed work is invalid.", nameof(workId))
            : new(workId, PlanningText.Title(title), PlanningText.JoinAuthors(authors));

    internal static BookListBook Wanted(string? title, string? author) =>
        new(null, PlanningText.Title(title), PlanningText.Author(author));
}

internal sealed record BookListRequest(Guid Id, byte[] Fingerprint);
