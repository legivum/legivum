namespace Legivum.Modules.Libraries.Contracts;

// The count covers books with a copy that is not archived.
public sealed record LibraryCategoryResponse(
    Guid Id,
    string Name,
    int BookCount,
    // The code of what the category is in every Legivum, such as "philosophy";
    // null when it means something only here. A newer server may know more codes.
    string? Subject,
    // The category it lies under; null at the top.
    Guid? ParentId = null,
    // Together with the books of all categories below it, each counted once.
    int TotalBookCount = 0);

public sealed record LibraryCategoryListResponse(
    IReadOnlyList<LibraryCategoryResponse> Items,
    // Books in none of them, counted as above.
    int BooksWithoutCategory);

// Replaces both; without a subject the category is no longer tied to one. It
// stays where it is unless a parent is given: an app that does not know of
// parents must not move it.
public sealed record ChangeLibraryCategoryRequest(
    string Name,
    string? Subject = null,
    CategoryParentRequest? Parent = null);

// Without an ID the category goes to the top.
public sealed record CategoryParentRequest(Guid? Id);

public sealed record CreateLibraryCategoryRequest(string Name, Guid? ParentId = null);

public sealed record BookCategoryResponse(Guid Id, string Name);

public sealed record BookCategoryListResponse(IReadOnlyList<BookCategoryResponse> Items);

// All categories of the book, by name; one the library lacks is created.
public sealed record SetBookCategoriesRequest(IReadOnlyList<string> Names);

public sealed record ChangeBookCategoriesRequest(
    IReadOnlyList<Guid> CatalogEntryIds,
    // Names to give to all of these books; one the library lacks is created.
    IReadOnlyList<string> Add,
    IReadOnlyList<Guid> Remove);
