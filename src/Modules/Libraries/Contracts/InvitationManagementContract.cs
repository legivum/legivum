using System.ComponentModel.DataAnnotations;

namespace Legivum.Modules.Libraries.Contracts;

public sealed record CreateLibraryInvitationRequest(
    [property: StringLength(16, MinimumLength = 5)] string Role);

public sealed record CreateLibraryInvitationResponse(
    Guid Id,
    string Role,
    bool AllowsAccountCreation,
    [property: StringLength(46, MinimumLength = 46)] string Credential,
    DateTimeOffset ExpiresAt,
    long Revision);

public sealed record LibraryInvitationListItemResponse(
    Guid Id,
    string Role,
    bool AllowsAccountCreation,
    bool EffectiveAllowsAccountCreation,
    DateTimeOffset ExpiresAt,
    long Revision,
    DateTimeOffset CreatedAt);

public sealed record LibraryInvitationListResponse(
    IReadOnlyList<LibraryInvitationListItemResponse> Items,
    string? NextCursor);

public sealed record RevokeLibraryInvitationRequest(
    [property: Range(1, long.MaxValue)] long ExpectedRevision);

public sealed record AcceptLibraryInvitationRequest(
    [property: StringLength(46, MinimumLength = 46)] string Credential);

public sealed record AcceptLibraryInvitationResponse(
    Guid LibraryId,
    string Role,
    DateTimeOffset JoinedAt);
