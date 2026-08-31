namespace Legivum.Modules.Libraries.Domain;

internal sealed class AccountLibrarySyncState
{
    private AccountLibrarySyncState()
    {
    }

    internal Guid AccountId { get; private set; }

    internal long CurrentVersion { get; private set; }
}
