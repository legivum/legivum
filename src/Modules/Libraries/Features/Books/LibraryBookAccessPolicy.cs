using Legivum.Modules.Libraries.Domain;

namespace Legivum.Modules.Libraries.Features.Books;

internal static class LibraryBookAccessPolicy
{
    internal static bool CanAdd(LibraryRole role)
    {
        return role is LibraryRole.Owner or LibraryRole.Admin or LibraryRole.Editor;
    }

    /// <summary>Taking the whole library away in a file is for who runs it.</summary>
    internal static bool CanExport(LibraryRole role)
    {
        return role is LibraryRole.Owner or LibraryRole.Admin;
    }

    internal static bool CanList(LibraryRole role)
    {
        return role is LibraryRole.Owner or LibraryRole.Admin or LibraryRole.Editor or LibraryRole.Viewer;
    }
}
