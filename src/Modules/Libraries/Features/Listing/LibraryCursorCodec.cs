namespace Legivum.Modules.Libraries.Features.Listing;

internal readonly record struct LibraryCursor(
    DateTimeOffset JoinedAt,
    Guid LibraryId);

internal static class LibraryCursorCodec
{
    internal static string Encode(LibraryCursor cursor) =>
        DescendingCursorTokenCodec.Encode(cursor.JoinedAt, cursor.LibraryId);

    internal static bool TryDecode(
        string? encoded,
        out LibraryCursor cursor)
    {
        bool valid = DescendingCursorTokenCodec.TryDecode(
            encoded,
            out DateTimeOffset joinedAt,
            out Guid libraryId);
        cursor = valid ? new LibraryCursor(joinedAt, libraryId) : default;
        return valid;
    }
}
