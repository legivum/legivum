namespace Legivum.Modules.Libraries.Domain;

// A restored stream has a new identity even when its version numbers repeat.
internal sealed class LibrarySyncStream
{
    internal bool Singleton { get; private set; }

    internal Guid Incarnation { get; private set; }
}
