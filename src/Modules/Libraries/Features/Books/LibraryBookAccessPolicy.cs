using Legivum.Modules.Libraries.Domain;

namespace Legivum.Modules.Libraries.Features.Books;

internal static class LibraryBookAccessPolicy
{
    internal static bool CanAdd(LibraryRole role)
    {
        return role is LibraryRole.Owner or LibraryRole.Admin or LibraryRole.Editor;
    }

    internal static bool CanList(LibraryRole role)
    {
        return role is LibraryRole.Owner or LibraryRole.Admin or LibraryRole.Editor or LibraryRole.Viewer;
    }
}
