namespace Legivum.Modules.Media.Contracts;

// The two photographs a book can have: its front cover and its spine.
public enum CoverSide { Front, Spine }

public sealed record BookCoverResponse(
    long Revision,
    bool Present,
    bool CanEdit,
    int? Width,
    int? Height,
    string? Design = null,
    bool SpinePresent = false);

public sealed record BookCoverMutationResponse(long Revision, bool Present, string? Design = null, bool SpinePresent = false);

// Null returns the book to the binding derived from its title.
public sealed record SetBookCoverDesignRequest(string? Design);
