namespace Legivum.Modules.Libraries.Contracts;

public sealed record LibraryPublisherResponse(string Name, int BookCount);

public sealed record LibraryPublisherListResponse(IReadOnlyList<LibraryPublisherResponse> Items);

public sealed record RenameLibraryPublishersRequest(
    IReadOnlyList<string> Names,
    string NewName);

public sealed record RenameLibraryPublishersResponse(int ChangedBooks);
