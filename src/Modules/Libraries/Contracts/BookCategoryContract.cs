namespace Legivum.Modules.Libraries.Contracts;

// The count covers books with a copy that is not archived.
public sealed record LibraryCategoryResponse(
    Guid Id,
    string Name,
    int BookCount,
    // What the category is in every Legivum; null when it means something only here.
    string? Subject);

public sealed record LibraryCategoryListResponse(IReadOnlyList<LibraryCategoryResponse> Items);

// Replaces both; without a subject the category is no longer tied to one.
public sealed record ChangeLibraryCategoryRequest(string Name, string? Subject = null);

public sealed record BookCategoryResponse(Guid Id, string Name);

public sealed record BookCategoryListResponse(IReadOnlyList<BookCategoryResponse> Items);

// All categories of the book, by name; one the library lacks is created.
public sealed record SetBookCategoriesRequest(IReadOnlyList<string> Names);

public sealed record ChangeBookCategoriesRequest(
    IReadOnlyList<Guid> CatalogEntryIds,
    // Names to give to all of these books; one the library lacks is created.
    IReadOnlyList<string> Add,
    IReadOnlyList<Guid> Remove);

/// <summary>The codes of the common subjects, for the published contract.</summary>
public static class BookCategorySubjects
{
    public static IReadOnlyList<string> All => Domain.CommonSubjects.All;
}
