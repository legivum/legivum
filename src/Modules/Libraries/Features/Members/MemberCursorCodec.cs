using Legivum.Modules.Libraries.Features.Listing;

namespace Legivum.Modules.Libraries.Features.Members;

internal readonly record struct MemberCursor(DateTimeOffset JoinedAt, Guid AccountId);

internal static class MemberCursorCodec
{
    internal static string Encode(MemberCursor cursor) =>
        DescendingCursorTokenCodec.Encode(cursor.JoinedAt, cursor.AccountId);

    internal static bool TryDecode(string? encoded, out MemberCursor cursor)
    {
        bool valid = DescendingCursorTokenCodec.TryDecode(
            encoded,
            out DateTimeOffset joinedAt,
            out Guid accountId);
        cursor = valid ? new MemberCursor(joinedAt, accountId) : default;
        return valid;
    }
}
