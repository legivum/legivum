using Legivum.Modules.Libraries.Features.Listing;

namespace Legivum.Modules.Libraries.Features.Books;

internal readonly record struct BookCursor(
    DateTimeOffset CreatedAt,
    Guid CopyId);

internal static class BookCursorCodec
{
    internal static string Encode(BookCursor cursor) =>
        DescendingCursorTokenCodec.Encode(cursor.CreatedAt, cursor.CopyId);

    internal static bool TryDecode(string? encoded, out BookCursor cursor)
    {
        bool valid = DescendingCursorTokenCodec.TryDecode(
            encoded,
            out DateTimeOffset createdAt,
            out Guid copyId);
        cursor = valid ? new BookCursor(createdAt, copyId) : default;
        return valid;
    }
}
