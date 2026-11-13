namespace Legivum.Modules.Libraries.Domain;

// A compact projection signal, not a historical audit event. A removed
// membership retains no library name, description or former role.
internal sealed class LibraryMembershipChange
{
    internal Guid AccountId { get; private set; }

    internal Guid LibraryId { get; private set; }

    internal long Version { get; private set; }

    internal LibraryMembershipChangeKind State { get; private set; }

    internal DateTimeOffset OccurredAt { get; private set; }
}

internal enum LibraryMembershipChangeKind
{
    Upserted,
    Removed,
}
