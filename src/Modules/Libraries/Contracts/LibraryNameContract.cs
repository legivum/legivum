namespace Legivum.Modules.Libraries.Contracts;

// One spelling of a publisher or an author, with the books that have it.
public sealed record LibraryNameResponse(string Name, int BookCount);

public sealed record LibraryNameListResponse(IReadOnlyList<LibraryNameResponse> Items);

public sealed record RenameLibraryNamesRequest(
    IReadOnlyList<string> Names,
    string NewName);

public sealed record RenameLibraryNamesResponse(int ChangedBooks);
