using Legivum.Modules.IdentityAccess.Contracts;

namespace Legivum.Modules.Libraries.Contracts;

// Reads categories for another module. Every member of a library sees them, and
// only members: membership is checked in the query itself.
public interface IAccountCategoryReader
{
    // The names of each book's categories; books without any are absent.
    Task<IReadOnlyDictionary<LibraryBookKey, IReadOnlyList<string>>> ReadForBooksAsync(
        Guid accountId,
        IReadOnlyCollection<LibraryBookKey> books,
        CancellationToken cancellationToken);

    // Keyed by library; one without categories is absent.
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<LibraryCategoryResponse>>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken);

    // The libraries whose books, and so whose categories, the account may edit now.
    Task<IReadOnlySet<Guid>> ListEditableLibrariesAsync(
        Guid accountId,
        CancellationToken cancellationToken);
}

public static class CategoryPlanLimits
{
    public const int Books = 200;
    public const int CategoriesPerBook = 10;
    public const int NameLength = 80;

    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan UndoWindow = TimeSpan.FromDays(30);
}

// All the categories one book is to have afterwards.
public sealed record PlannedBookCategories(Guid CopyId, IReadOnlyList<string> Categories);

// Changes the categories of many books in two steps, so that a person can see
// the whole change before it happens. Whoever may edit the books of the library
// at the time of the call may do it, and nobody else.
public interface IAssistantCategoryPlanner
{
    // Stores the plan and changes no book. A new plan of the same credential
    // for the same library replaces the one that was not carried out.
    Task<CategoryPlanAnswer> PrepareAsync(
        AssistantActor actor,
        IReadOnlyList<PlannedBookCategories> books,
        CancellationToken cancellationToken);

    // Carries out exactly what was prepared, once, or nothing at all.
    Task<CategoryPlanAnswer> CommitAsync(
        AssistantActor actor,
        string confirmationToken,
        CancellationToken cancellationToken);

    // Gives the books back what they had before the plan. A book that got other
    // categories since then keeps them. Any credential of the account may ask.
    Task<CategoryPlanAnswer> UndoAsync(
        AssistantActor actor,
        Guid planId,
        CancellationToken cancellationToken);

    // The account's latest plan that can still be undone.
    Task<CarriedOutCategoryPlan?> FindLatestAsync(
        AssistantActor actor,
        CancellationToken cancellationToken);
}

public enum CategoryPlanOutcome
{
    Prepared,
    CarriedOut,
    Undone,
    NothingToChange,
    BooksInvalid,
    BookNotFound,
    BookTwice,
    SeveralLibraries,
    Forbidden,
    NameInvalid,
    TooManyForBook,
    TooManyForLibrary,
    TokenUnknown,
    Expired,
    AlreadyCarriedOut,
    Changed,
    PlanNotFound,
    AlreadyUndone,
}

public sealed record CategoryPlanAnswer(
    CategoryPlanOutcome Outcome,
    PreparedCategoryPlan? Prepared = null,
    CarriedOutCategoryPlan? CarriedOut = null,
    UndoneCategoryPlan? Undone = null,
    // The copies the caller has to mend.
    IReadOnlyList<Guid>? Faulty = null);

public sealed record PreparedCategoryPlan(
    // Given out once; the server keeps only its hash.
    string ConfirmationToken,
    DateTimeOffset ExpiresAt,
    Guid LibraryId,
    string LibraryName,
    // Only the books that change.
    IReadOnlyList<PlannedBookChange> Books,
    int UnchangedBooks,
    IReadOnlyList<PlannedCategory> Categories);

public sealed record PlannedBookChange(
    Guid CopyId,
    string Title,
    IReadOnlyList<string> Before,
    IReadOnlyList<string> After);

// A category that the plan makes, gives or takes.
public sealed record PlannedCategory(string Name, bool IsNew, int GivenTo, int TakenFrom);

public sealed record CarriedOutCategoryPlan(Guid PlanId, DateTimeOffset At, int Books);

public sealed record UndoneCategoryPlan(int RestoredBooks, int LeftAloneBooks, int RemovedCategories);
