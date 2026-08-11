namespace Legivum.Modules.Libraries.Domain;

internal sealed class LibraryMembership
{
    private LibraryMembership()
    {
    }

    internal Guid LibraryId { get; private set; }

    internal Guid AccountId { get; private set; }

    internal LibraryRole Role { get; private set; }

    internal DateTimeOffset JoinedAt { get; private set; }

    internal static LibraryMembership CreateOwner(
        Guid libraryId,
        Guid accountId,
        DateTimeOffset joinedAt)
    {
        if (libraryId == Guid.Empty || accountId == Guid.Empty)
        {
            throw new ArgumentException("Library membership identity is invalid.");
        }
        if (joinedAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(joinedAt));
        }

        return new LibraryMembership
        {
            LibraryId = libraryId,
            AccountId = accountId,
            Role = LibraryRole.Owner,
            JoinedAt = joinedAt,
        };
    }
}

internal enum LibraryRole
{
    Owner,
    Admin,
    Editor,
    Viewer,
}
