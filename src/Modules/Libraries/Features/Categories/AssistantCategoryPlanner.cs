using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.IdentityAccess.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Features.Categories;

internal sealed class AssistantCategoryPlanner(
    LegivumDbContext database,
    BookCategoryService categories,
    ICatalogBookProjectionReader catalog,
    IAssistantAuditRecorder audit,
    TimeProvider timeProvider) : IAssistantCategoryPlanner
{
    private const int TokenBytes = 32;
    // An expired plan stays a little longer, so its token can be told apart from
    // an invented one.
    private static readonly TimeSpan ExpiredPlanRetention = TimeSpan.FromDays(1);

    public async Task<CategoryPlanAnswer> PrepareAsync(
        AssistantActor actor,
        IReadOnlyList<PlannedBookCategories> books,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (books is null or { Count: 0 or > CategoryPlanLimits.Books } ||
            books.Any(book => book?.Categories is null))
        {
            return new(CategoryPlanOutcome.BooksInvalid);
        }

        Guid[] copyIds = [.. books.Select(book => book.CopyId).Distinct()];
        Dictionary<Guid, OwnCopy> copies = await (
            from copy in database.Set<Copy>().AsNoTracking()
            join membership in database.Set<LibraryMembership>().AsNoTracking()
                on copy.LibraryId equals membership.LibraryId
            where membership.AccountId == actor.AccountId && copyIds.Contains(copy.Id)
            select new OwnCopy(copy.Id, copy.LibraryId, copy.CatalogEntryId))
            .ToDictionaryAsync(copy => copy.CopyId, cancellationToken);
        Guid[] missing = [.. copyIds.Where(id => !copies.ContainsKey(id))];
        if (missing.Length > 0)
        {
            return new(CategoryPlanOutcome.BookNotFound, Faulty: missing);
        }
        if (copies.Values.Select(copy => copy.LibraryId).Distinct().Skip(1).Any())
        {
            return new(CategoryPlanOutcome.SeveralLibraries);
        }
        Guid libraryId = copies.Values.First().LibraryId;
        if (await categories.CheckEditAsync(actor.AccountId, libraryId, cancellationToken)
            is not BookCategoryStatus.Ok)
        {
            return new(CategoryPlanOutcome.Forbidden);
        }

        // Keyed by the book, not by the copy: two copies share its categories.
        var wanted = new Dictionary<Guid, (Guid CopyId, Dictionary<string, string> Names)>();
        foreach (PlannedBookCategories book in books)
        {
            if (book.Categories.Count > CategoryPlanLimits.CategoriesPerBook)
            {
                return new(CategoryPlanOutcome.TooManyForBook, Faulty: [book.CopyId]);
            }
            if (!BookCategoryService.TryReadNames(book.Categories, out Dictionary<string, string> names))
            {
                return new(CategoryPlanOutcome.NameInvalid, Faulty: [book.CopyId]);
            }
            Guid entryId = copies[book.CopyId].CatalogEntryId;
            if (wanted.TryGetValue(entryId, out var earlier))
            {
                if (!earlier.Names.Keys.ToHashSet().SetEquals(names.Keys))
                {
                    return new(CategoryPlanOutcome.BookTwice, Faulty: [earlier.CopyId, book.CopyId]);
                }
                continue;
            }
            wanted.Add(entryId, (book.CopyId, names));
        }

        List<BookCategory> known = await categories.LoadAsync(libraryId, cancellationToken);
        Dictionary<string, CategoryPlanCategory> byKey = known.ToDictionary(
            category => SearchKey.Fold(category.Name),
            category => new CategoryPlanCategory(category.Id, category.Name, IsNew: false));
        foreach ((string key, string name) in wanted.Values.SelectMany(book => book.Names))
        {
            // The first spelling of a new name is the one it gets.
            byKey.TryAdd(key, new CategoryPlanCategory(Guid.CreateVersion7(), name, IsNew: true));
        }
        if (byKey.Count > BookCategory.MaximumPerLibrary)
        {
            return new(CategoryPlanOutcome.TooManyForLibrary);
        }

        ILookup<Guid, Guid> present = await ReadPresentAsync(libraryId, [.. wanted.Keys], cancellationToken);
        var changes = new List<CategoryPlanBook>();
        foreach ((Guid entryId, (_, Dictionary<string, string> names)) in wanted)
        {
            Guid[] after = [.. names.Keys.Select(key => byKey[key].Id)];
            if (!present[entryId].ToHashSet().SetEquals(after))
            {
                changes.Add(new CategoryPlanBook(entryId, [.. present[entryId]], after));
            }
        }
        if (changes.Count == 0)
        {
            return new(CategoryPlanOutcome.NothingToChange);
        }

        HashSet<Guid> named = [.. changes.SelectMany(book => book.Before.Concat(book.After))];
        var content = new CategoryPlanContent(
            [.. byKey.Values.Where(category => named.Contains(category.Id))],
            changes);
        byte[] secret = RandomNumberGenerator.GetBytes(TokenBytes);
        string token = Base64Url.EncodeToString(secret);
        DateTimeOffset now = timeProvider.GetUtcNow();
        CategoryPlan plan = CategoryPlan.Create(
            libraryId,
            actor.AccountId,
            actor.CredentialId,
            Hash(token),
            content,
            now,
            now + CategoryPlanLimits.Validity);

        await using (var transaction = await database.Database.BeginTransactionAsync(cancellationToken))
        {
            await TidyAsync(actor, libraryId, now, cancellationToken);
            database.Add(plan);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        string libraryName = await database.Set<Library>()
            .AsNoTracking()
            .Where(library => library.Id == libraryId)
            .Select(library => library.Name)
            .SingleAsync(cancellationToken);
        return new(CategoryPlanOutcome.Prepared, Prepared: new PreparedCategoryPlan(
            token,
            plan.ExpiresAt,
            libraryId,
            libraryName,
            await DescribeAsync(content, wanted.ToDictionary(book => book.Key, book => book.Value.CopyId), cancellationToken),
            wanted.Count - changes.Count,
            Summarize(content)));
    }

    public async Task<CategoryPlanAnswer> CommitAsync(
        AssistantActor actor,
        string confirmationToken,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        byte[] hash = Hash(confirmationToken ?? string.Empty);
        // The same answer for an invented token and one of another credential.
        IQueryable<CategoryPlan> own = database.Set<CategoryPlan>().Where(plan =>
            plan.TokenHash == hash &&
            plan.AccountId == actor.AccountId &&
            plan.CredentialId == actor.CredentialId);
        Guid? libraryId = await own.Select(plan => (Guid?)plan.LibraryId).SingleOrDefaultAsync(cancellationToken);
        if (libraryId is null)
        {
            return new(CategoryPlanOutcome.TokenUnknown);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Everything below is read after the lock, so two calls with one token
        // cannot both find it unused.
        await categories.LockAsync(libraryId.Value, cancellationToken);
        CategoryPlan? plan = await own.SingleOrDefaultAsync(cancellationToken);
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (plan is null)
        {
            return new(CategoryPlanOutcome.TokenUnknown);
        }
        if (plan.CarriedOutAt is { } earlier)
        {
            return new(
                CategoryPlanOutcome.AlreadyCarriedOut,
                CarriedOut: new CarriedOutCategoryPlan(plan.Id, earlier, plan.BookCount));
        }
        if (now >= plan.ExpiresAt)
        {
            return new(CategoryPlanOutcome.Expired);
        }
        if (await categories.CheckEditAsync(actor.AccountId, plan.LibraryId, cancellationToken)
            is not BookCategoryStatus.Ok)
        {
            return new(CategoryPlanOutcome.Forbidden);
        }

        CategoryPlanContent content = plan.ReadContent();
        List<BookCategory> known = await categories.LoadAsync(plan.LibraryId, cancellationToken);
        ILookup<Guid, BookCategoryAssignment> present =
            await LoadAssignmentsAsync(plan.LibraryId, content, cancellationToken);
        if (!StillHolds(content, known, present) ||
            !await categories.HasBooksAsync(
                plan.LibraryId,
                [.. content.Books.Select(book => book.CatalogEntryId)],
                cancellationToken))
        {
            // What the person agreed to is no longer what would happen.
            database.Remove(plan);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(CategoryPlanOutcome.Changed);
        }

        Dictionary<Guid, BookCategory> byId = known.ToDictionary(category => category.Id);
        foreach (CategoryPlanCategory planned in content.Categories.Where(category => category.IsNew))
        {
            BookCategory category = BookCategory.Create(plan.LibraryId, planned.Name, now, planned.Id);
            byId.Add(category.Id, category);
            database.Add(category);
        }
        foreach (CategoryPlanBook book in content.Books)
        {
            Replace(book.CatalogEntryId, present[book.CatalogEntryId], book.After, byId);
        }
        plan.CarryOut(now);
        audit.RecordCategoryChange(actor, AssistantCategoryChange.PlanCarriedOut);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Somebody removed a category or a book in this very moment.
            database.ChangeTracker.Clear();
            return new(CategoryPlanOutcome.Changed);
        }
        await transaction.CommitAsync(cancellationToken);
        return new(
            CategoryPlanOutcome.CarriedOut,
            CarriedOut: new CarriedOutCategoryPlan(plan.Id, plan.CarriedOutAt!.Value, plan.BookCount));
    }

    public async Task<CategoryPlanAnswer> UndoAsync(
        AssistantActor actor,
        Guid planId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset oldest = now - CategoryPlanLimits.UndoWindow;
        IQueryable<CategoryPlan> own = database.Set<CategoryPlan>().Where(plan =>
            plan.Id == planId && plan.AccountId == actor.AccountId && plan.CarriedOutAt >= oldest);
        Guid? libraryId = await own.Select(plan => (Guid?)plan.LibraryId).SingleOrDefaultAsync(cancellationToken);
        if (libraryId is null)
        {
            return new(CategoryPlanOutcome.PlanNotFound);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await categories.LockAsync(libraryId.Value, cancellationToken);
        CategoryPlan? plan = await own.SingleOrDefaultAsync(cancellationToken);
        if (plan is null)
        {
            return new(CategoryPlanOutcome.PlanNotFound);
        }
        if (plan.UndoneAt is not null)
        {
            return new(CategoryPlanOutcome.AlreadyUndone);
        }
        if (await categories.CheckEditAsync(actor.AccountId, plan.LibraryId, cancellationToken)
            is not BookCategoryStatus.Ok)
        {
            return new(CategoryPlanOutcome.Forbidden);
        }

        CategoryPlanContent content = plan.ReadContent();
        Dictionary<Guid, BookCategory> byId = (await categories.LoadAsync(plan.LibraryId, cancellationToken))
            .ToDictionary(category => category.Id);
        ILookup<Guid, BookCategoryAssignment> present =
            await LoadAssignmentsAsync(plan.LibraryId, content, cancellationToken);
        Guid[] entryIds = [.. content.Books.Select(book => book.CatalogEntryId)];
        HashSet<Guid> owned = [.. await database.Set<Copy>()
            .AsNoTracking()
            .Where(copy => copy.LibraryId == plan.LibraryId && entryIds.Contains(copy.CatalogEntryId))
            .Select(copy => copy.CatalogEntryId)
            .Distinct()
            .ToListAsync(cancellationToken)];
        int restored = 0;
        foreach (CategoryPlanBook book in content.Books)
        {
            BookCategoryAssignment[] current = [.. present[book.CatalogEntryId]];
            if (!owned.Contains(book.CatalogEntryId) ||
                !current.Select(assignment => assignment.CategoryId).ToHashSet().SetEquals(book.After))
            {
                continue;
            }
            // A category that was removed since then does not come back.
            Replace(book.CatalogEntryId, current, [.. book.Before.Where(byId.ContainsKey)], byId);
            restored++;
        }
        if (restored == 0)
        {
            return new(CategoryPlanOutcome.Changed);
        }

        plan.Undo(now);
        audit.RecordCategoryChange(actor, AssistantCategoryChange.PlanUndone);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            database.ChangeTracker.Clear();
            return new(CategoryPlanOutcome.Changed);
        }

        // Categories the plan made go too, unless somebody uses or changed them.
        int removed = 0;
        foreach (CategoryPlanCategory made in content.Categories.Where(category => category.IsNew))
        {
            removed += await database.Set<BookCategory>()
                .Where(category =>
                    category.Id == made.Id &&
                    category.Name == made.Name &&
                    category.Subject == null &&
                    !database.Set<BookCategoryAssignment>().Any(assignment => assignment.CategoryId == category.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return new(
            CategoryPlanOutcome.Undone,
            Undone: new UndoneCategoryPlan(restored, content.Books.Count - restored, removed));
    }

    public async Task<CarriedOutCategoryPlan?> FindLatestAsync(
        AssistantActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        DateTimeOffset oldest = timeProvider.GetUtcNow() - CategoryPlanLimits.UndoWindow;
        return await database.Set<CategoryPlan>()
            .AsNoTracking()
            .Where(plan =>
                plan.AccountId == actor.AccountId &&
                plan.UndoneAt == null &&
                plan.CarriedOutAt >= oldest)
            .OrderByDescending(plan => plan.CarriedOutAt)
            .ThenByDescending(plan => plan.Id)
            .Select(plan => new CarriedOutCategoryPlan(plan.Id, plan.CarriedOutAt!.Value, plan.BookCount))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // The same categories, with the same names, on the same books, and no
    // category that the plan wants to make.
    private static bool StillHolds(
        CategoryPlanContent content,
        List<BookCategory> known,
        ILookup<Guid, BookCategoryAssignment> present)
    {
        Dictionary<Guid, string> names = known.ToDictionary(category => category.Id, category => category.Name);
        HashSet<string> keys = [.. known.Select(category => SearchKey.Fold(category.Name))];
        return content.Categories.All(category => category.IsNew
                ? !keys.Contains(SearchKey.Fold(category.Name))
                : names.GetValueOrDefault(category.Id) == category.Name) &&
            known.Count + content.Categories.Count(category => category.IsNew) <= BookCategory.MaximumPerLibrary &&
            content.Books.All(book =>
                present[book.CatalogEntryId].Select(assignment => assignment.CategoryId)
                    .ToHashSet().SetEquals(book.Before));
    }

    private void Replace(
        Guid catalogEntryId,
        IEnumerable<BookCategoryAssignment> current,
        IReadOnlyList<Guid> wanted,
        Dictionary<Guid, BookCategory> byId)
    {
        BookCategoryAssignment[] assignments = [.. current];
        database.RemoveRange(assignments.Where(assignment => !wanted.Contains(assignment.CategoryId)));
        foreach (Guid categoryId in wanted.Except(assignments.Select(assignment => assignment.CategoryId)))
        {
            database.Add(BookCategoryAssignment.Create(byId[categoryId], catalogEntryId));
        }
    }

    private async Task<ILookup<Guid, Guid>> ReadPresentAsync(
        Guid libraryId,
        Guid[] entryIds,
        CancellationToken cancellationToken) =>
        (await database.Set<BookCategoryAssignment>()
            .AsNoTracking()
            .Where(assignment =>
                assignment.LibraryId == libraryId && entryIds.Contains(assignment.CatalogEntryId))
            .ToListAsync(cancellationToken))
            .ToLookup(assignment => assignment.CatalogEntryId, assignment => assignment.CategoryId);

    private async Task<ILookup<Guid, BookCategoryAssignment>> LoadAssignmentsAsync(
        Guid libraryId,
        CategoryPlanContent content,
        CancellationToken cancellationToken)
    {
        Guid[] entryIds = [.. content.Books.Select(book => book.CatalogEntryId)];
        return (await database.Set<BookCategoryAssignment>()
            .Where(assignment =>
                assignment.LibraryId == libraryId && entryIds.Contains(assignment.CatalogEntryId))
            .ToListAsync(cancellationToken))
            .ToLookup(assignment => assignment.CatalogEntryId);
    }

    // One open plan for each credential and library, and none kept for longer
    // than it can be used.
    private Task<int> TidyAsync(
        AssistantActor actor,
        Guid libraryId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        DateTimeOffset expiredBefore = now - ExpiredPlanRetention;
        DateTimeOffset carriedOutBefore = now - CategoryPlanLimits.UndoWindow;
        return database.Set<CategoryPlan>()
            .Where(plan => plan.AccountId == actor.AccountId &&
                (plan.CarriedOutAt == null
                    ? plan.ExpiresAt < expiredBefore ||
                        (plan.CredentialId == actor.CredentialId && plan.LibraryId == libraryId)
                    : plan.CarriedOutAt < carriedOutBefore))
            .ExecuteDeleteAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<PlannedBookChange>> DescribeAsync(
        CategoryPlanContent content,
        Dictionary<Guid, Guid> copies,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, string> names = content.Categories.ToDictionary(
            category => category.Id,
            category => category.Name);
        var described = new List<PlannedBookChange>(content.Books.Count);
        foreach (CategoryPlanBook[] page in content.Books.Chunk(CatalogProjectionQuery.MaximumEntryCount))
        {
            Dictionary<Guid, string> titles = (await catalog.ReadAsync(
                new CatalogProjectionQuery(
                    [.. page.Select(book => new CatalogLibraryEditionId(book.CatalogEntryId))]),
                cancellationToken))
                .ToDictionary(book => book.CatalogEntryId.Value, book => book.PrintedTitle);
            described.AddRange(page.Select(book => new PlannedBookChange(
                copies[book.CatalogEntryId],
                titles[book.CatalogEntryId],
                Names(book.Before),
                Names(book.After))));
        }
        return described;

        string[] Names(IReadOnlyList<Guid> ids) =>
            [.. ids.Select(id => names[id]).OrderBy(SearchKey.Fold, StringComparer.Ordinal)];
    }

    private static PlannedCategory[] Summarize(CategoryPlanContent content) =>
    [
        .. content.Categories
            .Select(category => new PlannedCategory(
                category.Name,
                category.IsNew,
                content.Books.Count(book =>
                    book.After.Contains(category.Id) && !book.Before.Contains(category.Id)),
                content.Books.Count(book =>
                    book.Before.Contains(category.Id) && !book.After.Contains(category.Id))))
            .Where(category => category.GivenTo + category.TakenFrom > 0)
            .OrderBy(category => SearchKey.Fold(category.Name), StringComparer.Ordinal),
    ];

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private sealed record OwnCopy(Guid CopyId, Guid LibraryId, Guid CatalogEntryId);
}
