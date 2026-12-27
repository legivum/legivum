namespace Legivum.Modules.Libraries.Contracts;

// The count covers books with a copy that is not archived.
public sealed record LibraryCategoryResponse(Guid Id, string Name, int BookCount);

public sealed record LibraryCategoryListResponse(IReadOnlyList<LibraryCategoryResponse> Items);

public sealed record RenameLibraryCategoryRequest(string Name);

public sealed record BookCategoryResponse(Guid Id, string Name);

public sealed record BookCategoryListResponse(IReadOnlyList<BookCategoryResponse> Items);

// All categories of the book, by name; one the library lacks is created.
public sealed record SetBookCategoriesRequest(IReadOnlyList<string> Names);

public sealed record ChangeBookCategoriesRequest(
    IReadOnlyList<Guid> CatalogEntryIds,
    // Names to give to all of these books; one the library lacks is created.
    IReadOnlyList<string> Add,
    IReadOnlyList<Guid> Remove);
