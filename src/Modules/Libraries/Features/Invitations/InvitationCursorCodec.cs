namespace Legivum.Modules.Libraries.Features.Invitations;

internal readonly record struct InvitationCursor(
    DateTimeOffset CreatedAt,
    Guid InvitationId);

internal static class InvitationCursorCodec
{
    internal static string Encode(InvitationCursor cursor) =>
        Listing.DescendingCursorTokenCodec.Encode(
            cursor.CreatedAt,
            cursor.InvitationId);

    internal static bool TryDecode(
        string? encoded,
        out InvitationCursor cursor)
    {
        bool valid = Listing.DescendingCursorTokenCodec.TryDecode(
            encoded,
            out DateTimeOffset createdAt,
            out Guid invitationId);
        cursor = valid
            ? new InvitationCursor(createdAt, invitationId)
            : default;
        return valid;
    }
}
