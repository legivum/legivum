using System.Text.Json.Serialization;
using Legivum.Modules.Libraries.Contracts;

namespace Legivum.Modules.Sync.Contracts;

public sealed record LibraryPullItemResponse(
    Guid LibraryId,
    string Version,
    string State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LibraryListItemResponse? Library = null);

public sealed record LibraryPullResponse(
    string Phase,
    IReadOnlyList<LibraryPullItemResponse> Items,
    string NextCursor,
    bool HasMore,
    DateTimeOffset? OfflineAccessExpiresAt);
