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

    internal long SyncVersion { get; private set; }

    internal void AssignSyncVersion(long version)
    {
        if (version <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(version),
                version,
                "An allocated sync version must be positive.");
        }

        SyncVersion = version;
    }

    internal static LibraryMembership CreateOwner(
        Guid libraryId,
        Guid accountId,
        DateTimeOffset joinedAt) =>
        Create(libraryId, accountId, LibraryRole.Owner, joinedAt);

    internal static LibraryMembership CreateInvited(
        Guid libraryId,
        Guid accountId,
        LibraryRole role,
        DateTimeOffset joinedAt)
    {
        if (role is LibraryRole.Owner || !Enum.IsDefined(role))
        {
            throw new ArgumentException(
                "Invited library membership role is invalid.",
                nameof(role));
        }

        return Create(libraryId, accountId, role, joinedAt);
    }

    internal bool ChangeRole(LibraryRole role)
    {
        if (Role is LibraryRole.Owner ||
            role is LibraryRole.Owner ||
            !Enum.IsDefined(role))
        {
            throw new InvalidOperationException(
                "The owner membership cannot be changed.");
        }

        if (Role == role)
        {
            return false;
        }

        Role = role;
        return true;
    }

    private static LibraryMembership Create(
        Guid libraryId,
        Guid accountId,
        LibraryRole role,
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
            Role = role,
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
