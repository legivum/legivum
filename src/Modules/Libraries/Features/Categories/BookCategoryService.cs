using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Books;
using Legivum.Modules.Libraries.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Categories;

internal sealed class BookCategoryService(
    LegivumDbContext database,
    TimeProvider timeProvider)
{
    internal const int MaximumBooksAtOnce = 100;

    internal async Task<BookCategoryResult> ListAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken)
    {
        if (await ReadRoleAsync(accountId, libraryId, cancellationToken) is null)
        {
            return new(BookCategoryStatus.NotFound);
        }
        List<BookCategory> categories = await database.Set<BookCategory>()
            .AsNoTracking()
            .Where(category => category.LibraryId == libraryId)
            .OrderBy(category => EF.Property<string>(category, BookCategoryConfiguration.SearchName))
            .ToListAsync(cancellationToken);
        Dictionary<Guid, CategoryBookCount> counts =
            await CategoryBookCounts.ReadAsync(database, [libraryId], cancellationToken);
        int without = await CategoryBookCounts.ReadWithoutAsync(database, libraryId, cancellationToken);
        return new(BookCategoryStatus.Ok, Library: new LibraryCategoryListResponse(
            [.. categories.Select(category => Describe(category, counts.GetValueOrDefault(category.Id)))],
            without));
    }

    internal static LibraryCategoryResponse Describe(BookCategory category, CategoryBookCount? count) =>
        new(category.Id, category.Name, count?.Own ?? 0, category.Subject, category.ParentId, count?.Total ?? 0);

    internal async Task<BookCategoryResult> CreateAsync(
        Guid accountId,
        Guid libraryId,
        CreateLibraryCategoryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        BookCategoryStatus access = await CheckEditAsync(accountId, libraryId, cancellationToken);
        if (access != BookCategoryStatus.Ok)
        {
            return new(access);
        }
        if (!TryCanonicalize(request.Name, out string name))
        {
            return new(BookCategoryStatus.Invalid);
        }
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(libraryId, cancellationToken);
        List<BookCategory> categories = await LoadAsync(libraryId, cancellationToken);
        if (IsTaken(categories, name))
        {
            return new(BookCategoryStatus.NameTaken);
        }
        if (categories.Count >= BookCategory.MaximumPerLibrary)
        {
            return new(BookCategoryStatus.TooMany);
        }
        DateTimeOffset now = timeProvider.GetUtcNow();
        BookCategory category = BookCategory.Create(libraryId, name, now);
        if (TryPlace(categories, category, request.ParentId, now) is var placed and not BookCategoryStatus.Ok)
        {
            return new(placed);
        }
        database.Add(category);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(BookCategoryStatus.Ok, Created: Describe(category, null));
    }

    private static bool IsTaken(List<BookCategory> categories, string name, BookCategory? except = null)
    {
        string key = SearchKey.Fold(name);
        return categories.Exists(other => other != except && SearchKey.Fold(other.Name) == key);
    }

    private static BookCategoryStatus TryPlace(
        List<BookCategory> categories,
        BookCategory category,
        Guid? parentId,
        DateTimeOffset now)
    {
        var tree = new CategoryTree(categories);
        if (parentId is Guid parent && !tree.Contains(parent))
        {
            return BookCategoryStatus.NotFound;
        }
        tree.Place(category.Id, parentId);
        switch (tree.Check())
        {
            case CategoryTreeFault.None:
                category.PutUnder(parentId, now);
                return BookCategoryStatus.Ok;
            case CategoryTreeFault.TooDeep:
                return BookCategoryStatus.TooDeep;
            default:
                return BookCategoryStatus.UnderItself;
        }
    }

    internal async Task<BookCategoryResult> ReadBookAsync(
        Guid accountId,
        Guid libraryId,
        Guid catalogEntryId,
        CancellationToken cancellationToken) =>
        await ReadRoleAsync(accountId, libraryId, cancellationToken) is null ||
        !await HasBooksAsync(libraryId, [catalogEntryId], cancellationToken)
            ? new(BookCategoryStatus.NotFound)
            : await DescribeBookAsync(libraryId, catalogEntryId, cancellationToken);

    internal async Task<BookCategoryResult> SetForBookAsync(
        Guid accountId,
        Guid libraryId,
        Guid catalogEntryId,
        SetBookCategoriesRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        BookCategoryStatus changed = await ChangeAsync(
            accountId,
            libraryId,
            [catalogEntryId],
            request.Names,
            assignment => assignment.CatalogEntryId == catalogEntryId,
            cancellationToken);
        return changed == BookCategoryStatus.Ok
            ? await DescribeBookAsync(libraryId, catalogEntryId, cancellationToken)
            : new(changed);
    }

    internal async Task<BookCategoryResult> ChangeForBooksAsync(
        Guid accountId,
        Guid libraryId,
        ChangeBookCategoriesRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CatalogEntryIds is null or { Count: 0 or > MaximumBooksAtOnce } ||
            request.Remove is null or { Count: > BookCategory.MaximumPerLibrary } ||
            request.Add is null or { Count: 0 } && request.Remove.Count == 0)
        {
            return new(BookCategoryStatus.Invalid);
        }
        Guid[] removed = [.. request.Remove.Distinct()];
        return new(await ChangeAsync(
            accountId,
            libraryId,
            [.. request.CatalogEntryIds.Distinct()],
            request.Add,
            assignment => removed.Contains(assignment.CategoryId),
            cancellationToken));
    }

    internal async Task<BookCategoryResult> ChangeCategoryAsync(
        Guid accountId,
        Guid libraryId,
        Guid categoryId,
        ChangeLibraryCategoryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        BookCategoryStatus access = await CheckEditAsync(accountId, libraryId, cancellationToken);
        if (access != BookCategoryStatus.Ok)
        {
            return new(access);
        }
        if (!TryCanonicalize(request.Name, out string name) ||
            request.Subject is not null && !CommonSubjects.IsKnown(request.Subject))
        {
            return new(BookCategoryStatus.Invalid);
        }
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(libraryId, cancellationToken);
        List<BookCategory> categories = await LoadAsync(libraryId, cancellationToken);
        BookCategory? category = categories.Find(candidate => candidate.Id == categoryId);
        if (category is null)
        {
            return new(BookCategoryStatus.NotFound);
        }
        if (IsTaken(categories, name, category))
        {
            return new(BookCategoryStatus.NameTaken);
        }
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (request.Parent is { } parent &&
            TryPlace(categories, category, parent.Id, now) is var placed and not BookCategoryStatus.Ok)
        {
            return new(placed);
        }
        category.Change(name, request.Subject, now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(BookCategoryStatus.Ok);
    }

    // The books stay; they only lose the category. What lay under it moves one
    // level up.
    internal async Task<BookCategoryResult> RemoveAsync(
        Guid accountId,
        Guid libraryId,
        Guid categoryId,
        CancellationToken cancellationToken)
    {
        BookCategoryStatus access = await CheckEditAsync(accountId, libraryId, cancellationToken);
        if (access != BookCategoryStatus.Ok)
        {
            return new(access);
        }
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(libraryId, cancellationToken);
        List<BookCategory> categories = await LoadAsync(libraryId, cancellationToken);
        if (categories.Find(candidate => candidate.Id == categoryId) is { } category)
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            foreach (BookCategory child in categories.Where(candidate => candidate.ParentId == categoryId))
            {
                child.PutUnder(category.ParentId, now);
            }
            await database.SaveChangesAsync(cancellationToken);
            await database.Set<BookCategory>()
                .Where(candidate => candidate.LibraryId == libraryId && candidate.Id == categoryId)
                .ExecuteDeleteAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return new(access);
    }

    // Gives the names to the books and takes away what the rule names, except a
    // category that is among the given ones.
    private async Task<BookCategoryStatus> ChangeAsync(
        Guid accountId,
        Guid libraryId,
        Guid[] catalogEntryIds,
        IReadOnlyList<string>? names,
        Func<BookCategoryAssignment, bool> isTakenAway,
        CancellationToken cancellationToken)
    {
        BookCategoryStatus access = await CheckEditAsync(accountId, libraryId, cancellationToken);
        if (access != BookCategoryStatus.Ok)
        {
            return access;
        }
        if (names is null || !TryReadNames(names, out Dictionary<string, string> wanted))
        {
            return BookCategoryStatus.Invalid;
        }
        if (!await HasBooksAsync(libraryId, catalogEntryIds, cancellationToken))
        {
            return BookCategoryStatus.NotFound;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await FindOrCreateAsync(libraryId, wanted, cancellationToken) is not { } given)
        {
            return BookCategoryStatus.TooMany;
        }

        ILookup<Guid, BookCategoryAssignment> present = (await database.Set<BookCategoryAssignment>()
            .Where(assignment =>
                assignment.LibraryId == libraryId &&
                catalogEntryIds.Contains(assignment.CatalogEntryId))
            .ToListAsync(cancellationToken))
            .ToLookup(assignment => assignment.CatalogEntryId);
        HashSet<Guid> givenIds = [.. given.Select(category => category.Id)];
        foreach (Guid catalogEntryId in catalogEntryIds)
        {
            BookCategoryAssignment[] removed =
            [
                .. present[catalogEntryId].Where(assignment =>
                    isTakenAway(assignment) && !givenIds.Contains(assignment.CategoryId)),
            ];
            HashSet<Guid> kept = [.. present[catalogEntryId].Except(removed).Select(assignment => assignment.CategoryId)];
            database.RemoveRange(removed);
            foreach (BookCategory category in given.Where(category => kept.Add(category.Id)))
            {
                database.Add(BookCategoryAssignment.Create(category, catalogEntryId));
            }
            if (kept.Count > BookCategory.MaximumPerBook)
            {
                return BookCategoryStatus.TooMany;
            }
        }
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return BookCategoryStatus.Ok;
    }

    internal static bool AreValid(IReadOnlyCollection<string> names) =>
        TryReadNames([.. names], out _);

    // For a book staged in the caller's transaction, by somebody who may add
    // books. False when the library would have too many categories.
    internal async Task<bool> StageForNewBookAsync(
        Guid libraryId,
        Guid catalogEntryId,
        IReadOnlyList<string> names,
        CancellationToken cancellationToken)
    {
        if (!TryReadNames(names, out Dictionary<string, string> wanted))
        {
            throw new ArgumentException("Category names are invalid.", nameof(names));
        }
        if (await FindOrCreateAsync(libraryId, wanted, cancellationToken) is not { } given)
        {
            return false;
        }
        database.AddRange(given.Select(category =>
            BookCategoryAssignment.Create(category, catalogEntryId)));
        return true;
    }

    // Null when the library would have too many.
    private async Task<List<BookCategory>?> FindOrCreateAsync(
        Guid libraryId,
        Dictionary<string, string> wanted,
        CancellationToken cancellationToken)
    {
        await LockAsync(libraryId, cancellationToken);
        List<BookCategory> categories = await LoadAsync(libraryId, cancellationToken);
        Dictionary<string, BookCategory> known = categories.ToDictionary(category => SearchKey.Fold(category.Name));
        DateTimeOffset now = timeProvider.GetUtcNow();
        var given = new List<BookCategory>(wanted.Count);
        foreach ((string key, string name) in wanted)
        {
            if (!known.TryGetValue(key, out BookCategory? category))
            {
                category = BookCategory.Create(libraryId, name, now);
                known.Add(key, category);
                database.Add(category);
            }
            given.Add(category);
        }
        return known.Count > BookCategory.MaximumPerLibrary ? null : given;
    }

    private async Task<BookCategoryResult> DescribeBookAsync(
        Guid libraryId,
        Guid catalogEntryId,
        CancellationToken cancellationToken) =>
        new(BookCategoryStatus.Ok, Book: new BookCategoryListResponse(await (
            from assignment in database.Set<BookCategoryAssignment>().AsNoTracking()
            join category in database.Set<BookCategory>().AsNoTracking()
                on assignment.CategoryId equals category.Id
            where assignment.LibraryId == libraryId && assignment.CatalogEntryId == catalogEntryId
            orderby EF.Property<string>(category, BookCategoryConfiguration.SearchName)
            select new BookCategoryResponse(category.Id, category.Name))
            .ToListAsync(cancellationToken)));

    internal Task<List<BookCategory>> LoadAsync(Guid libraryId, CancellationToken cancellationToken) =>
        database.Set<BookCategory>()
            .Where(category => category.LibraryId == libraryId)
            .ToListAsync(cancellationToken);

    internal async Task<bool> HasBooksAsync(
        Guid libraryId,
        Guid[] catalogEntryIds,
        CancellationToken cancellationToken) =>
        await database.Set<Copy>()
            .AsNoTracking()
            .Where(copy => copy.LibraryId == libraryId && catalogEntryIds.Contains(copy.CatalogEntryId))
            .Select(copy => copy.CatalogEntryId)
            .Distinct()
            .CountAsync(cancellationToken) == catalogEntryIds.Length;

    // Changes of one library's categories happen one after the other, so two
    // members cannot create the same name at once.
    internal async Task LockAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        string key = $"library-categories:{libraryId:D}";
        _ = await database.Database.SqlQuery<int>(
                $"SELECT 1 AS \"Value\" FROM pg_advisory_xact_lock(hashtextextended({key}, 0))")
            .SingleAsync(cancellationToken);
    }

    internal async Task<BookCategoryStatus> CheckEditAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        await ReadRoleAsync(accountId, libraryId, cancellationToken) is not LibraryRole role
            ? BookCategoryStatus.NotFound
            : LibraryBookAccessPolicy.CanAdd(role)
                ? BookCategoryStatus.Ok
                : BookCategoryStatus.Forbidden;

    private Task<LibraryRole?> ReadRoleAsync(
        Guid accountId,
        Guid libraryId,
        CancellationToken cancellationToken) =>
        database.Set<LibraryMembership>()
            .AsNoTracking()
            .Where(membership =>
                membership.AccountId == accountId &&
                membership.LibraryId == libraryId)
            .Select(membership => (LibraryRole?)membership.Role)
            .SingleOrDefaultAsync(cancellationToken);

    internal static bool TryReadNames(
        IReadOnlyList<string> names,
        out Dictionary<string, string> wanted)
    {
        wanted = [];
        if (names.Count > BookCategory.MaximumPerBook)
        {
            return false;
        }
        foreach (string name in names)
        {
            if (!TryCanonicalize(name, out string canonical))
            {
                return false;
            }
            wanted.TryAdd(SearchKey.Fold(canonical), canonical);
        }
        return true;
    }

    private static bool TryCanonicalize(string? name, out string canonical)
    {
        canonical = string.Empty;
        if (name is null)
        {
            return false;
        }
        try
        {
            canonical = BookCategory.Canonicalize(name);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

internal sealed record BookCategoryResult(
    BookCategoryStatus Status,
    LibraryCategoryListResponse? Library = null,
    BookCategoryListResponse? Book = null,
    LibraryCategoryResponse? Created = null);

internal enum BookCategoryStatus
{
    Ok,
    Invalid,
    NotFound,
    Forbidden,
    NameTaken,
    TooMany,
    UnderItself,
    TooDeep,
}
