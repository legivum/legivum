namespace Legivum.Modules.Media.Contracts;

public sealed record BookCoverResponse(
    long Revision,
    bool Present,
    bool CanEdit,
    int? Width,
    int? Height,
    string? Design = null);

public sealed record BookCoverMutationResponse(long Revision, bool Present, string? Design = null);

// Null returns the book to the binding derived from its title.
public sealed record SetBookCoverDesignRequest(string? Design);
