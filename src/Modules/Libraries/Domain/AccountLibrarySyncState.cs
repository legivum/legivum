namespace Legivum.Modules.Libraries.Domain;

// Allocated by the membership capture trigger in the source transaction.
internal sealed class AccountLibrarySyncState
{
    internal Guid AccountId { get; private set; }

    internal long CurrentVersion { get; private set; }

    internal long PurgedThroughVersion { get; private set; }
}
