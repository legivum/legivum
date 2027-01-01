using System.Security.Cryptography;
using System.Text;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Planning.Contracts;
using Legivum.Modules.Planning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Planning.Features.ToRead;

internal sealed class ToReadImporter(
    LegivumDbContext database,
    ToReadStore store,
    TimeProvider timeProvider) : IToReadImporter
{
    public bool IsValid(ToReadImport book)
    {
        ArgumentNullException.ThrowIfNull(book);
        try
        {
            ToBook(book);
            PlanningText.Note(book.Note);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public async Task<IReadOnlySet<string>> FindMissingAsync(
        Guid accountId,
        IReadOnlyCollection<ToReadImport> books,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);
        if (books.Count == 0)
        {
            return new HashSet<string>();
        }
        BookList? list = await database.Set<BookList>()
            .AsNoTracking()
            .Include(candidate => candidate.Entries.Where(entry => entry.TakenOffAt == null))
            .SingleOrDefaultAsync(
                candidate => candidate.AccountId == accountId && candidate.Kind == BookListKind.ToRead,
                cancellationToken);
        return Missing(books, list, await FindImportedAsync(accountId, books, cancellationToken))
            .Select(book => book.Key)
            .ToHashSet();
    }

    public async Task<IReadOnlyDictionary<string, Guid>> StageAsync(
        Guid accountId,
        IReadOnlyList<ToReadImport> books,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(books);
        if (books.Count == 0)
        {
            return new Dictionary<string, Guid>();
        }
        await store.LockAsync(accountId, cancellationToken);
        BookList? list = await store.LoadAsync(accountId, null, cancellationToken);
        ToReadImport[] missing =
            [.. Missing(books, list, await FindImportedAsync(accountId, books, cancellationToken))];
        if (missing.Length == 0)
        {
            return new Dictionary<string, Guid>();
        }
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (list is null)
        {
            list = BookList.CreateToRead(accountId, now);
            database.Add(list);
        }
        var entries = new Dictionary<string, Guid>(missing.Length, StringComparer.Ordinal);
        foreach (ToReadImport book in missing)
        {
            BookListEntry entry = list.Add(
                ToBook(book),
                book.Note,
                new BookListRequest(
                    RequestId(accountId, book.Key),
                    SHA256.HashData(Encoding.UTF8.GetBytes(book.Key))),
                now);
            entries.Add(book.Key, entry.Id);
        }
        return entries;
    }

    // Leaves out what was brought in before, also when the reader has taken it
    // off since, what is on the list by another way, and repeats.
    private static IEnumerable<ToReadImport> Missing(
        IEnumerable<ToReadImport> books,
        BookList? list,
        HashSet<Guid> imported)
    {
        IReadOnlyList<BookListEntry> entries = list?.InOrder() ?? [];
        HashSet<Guid> works = [.. entries
            .Where(entry => entry.WorkId is not null)
            .Select(entry => entry.WorkId!.Value)];
        Dictionary<string, List<WantedBookKey>> titles = entries
            .Select(entry => new WantedBookKey(entry.Title, entry.Author))
            .GroupBy(key => key.Title)
            .ToDictionary(group => group.Key, group => group.ToList());
        foreach (ToReadImport book in books)
        {
            BookListBook wanted = ToBook(book);
            var key = new WantedBookKey(wanted.Title, wanted.Author);
            if (!titles.TryGetValue(key.Title, out List<WantedBookKey>? same))
            {
                titles[key.Title] = same = [];
            }
            if (imported.Contains(RequestId(list?.AccountId ?? Guid.Empty, book.Key)) ||
                same.Exists(key.IsSameAs) ||
                book.WorkId is Guid workId && !works.Add(workId))
            {
                continue;
            }
            same.Add(key);
            yield return book;
        }
    }

    private async Task<HashSet<Guid>> FindImportedAsync(
        Guid accountId,
        IEnumerable<ToReadImport> books,
        CancellationToken cancellationToken)
    {
        Guid[] requests = [.. books.Select(book => RequestId(accountId, book.Key))];
        return await database.Set<BookList>()
            .AsNoTracking()
            .Where(list => list.AccountId == accountId && list.Kind == BookListKind.ToRead)
            .SelectMany(list => list.Entries)
            .Where(entry => requests.Contains(entry.CreationRequestId))
            .Select(entry => entry.CreationRequestId)
            .ToHashSetAsync(cancellationToken);
    }

    private static Guid RequestId(Guid accountId, string key) =>
        DerivedId.From("imported-to-read", accountId, key);

    private static BookListBook ToBook(ToReadImport book) =>
        book.WorkId is Guid workId
            ? BookListBook.Known(workId, book.Title, book.Authors)
            : BookListBook.Wanted(book.Title, PlanningText.JoinAuthors(book.Authors));
}
