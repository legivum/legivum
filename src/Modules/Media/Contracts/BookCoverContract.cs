namespace Legivum.Modules.Media.Contracts;

public sealed record BookCoverResponse(long Revision, bool Present, bool CanEdit, int? Width, int? Height);

public sealed record BookCoverMutationResponse(long Revision, bool Present);
