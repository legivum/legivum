namespace Legivum.Modules.Libraries.Domain;

internal static class PublicVisibilityPolicy
{
    internal static bool CanExposeCopy(
        bool isLibraryVisibleOnProfile,
        bool hideCopyFromPublic) =>
        isLibraryVisibleOnProfile && !hideCopyFromPublic;
}
