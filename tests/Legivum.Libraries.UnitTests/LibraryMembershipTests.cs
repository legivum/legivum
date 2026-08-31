using Legivum.Modules.Libraries.Domain;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class LibraryMembershipTests
{
    private static readonly DateTimeOffset JoinedAt =
        new(2026, 8, 11, 12, 30, 0, TimeSpan.Zero);

    [Fact]
    public void CreateOwner_WithValidMetadata_CreatesOwnerMembership()
    {
        Guid libraryId = Guid.CreateVersion7();
        Guid accountId = Guid.CreateVersion7();

        LibraryMembership membership = LibraryMembership.CreateOwner(
            libraryId,
            accountId,
            JoinedAt);

        Assert.Equal(libraryId, membership.LibraryId);
        Assert.Equal(accountId, membership.AccountId);
        Assert.Equal(LibraryRole.Owner, membership.Role);
        Assert.Equal(JoinedAt, membership.JoinedAt);
    }

    [Fact]
    public void LibraryRole_DefinesTheFourSupportedRoles()
    {
        LibraryRole[] roles = Enum.GetValues<LibraryRole>();

        Assert.Equal(
            [LibraryRole.Owner, LibraryRole.Admin, LibraryRole.Editor, LibraryRole.Viewer],
            roles);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Editor")]
    [InlineData("Viewer")]
    public void CreateInvited_WithNonOwnerRole_CreatesMembership(string roleValue)
    {
        LibraryRole role = Enum.Parse<LibraryRole>(roleValue);
        LibraryMembership membership = LibraryMembership.CreateInvited(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            role,
            JoinedAt);

        Assert.Equal(role, membership.Role);
        Assert.Equal(JoinedAt, membership.JoinedAt);
    }

    [Fact]
    public void CreateInvited_WithOwnerRole_RejectsPrivilegeEscalation()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            LibraryMembership.CreateInvited(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                LibraryRole.Owner,
                JoinedAt));

        Assert.Equal("role", exception.ParamName);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Viewer")]
    public void ChangeRole_ForInvitedMember_ChangesOnlyManagedRoles(string roleValue)
    {
        LibraryMembership membership = LibraryMembership.CreateInvited(
            Guid.NewGuid(),
            Guid.NewGuid(),
            LibraryRole.Editor,
            JoinedAt);

        bool changed = membership.ChangeRole(Enum.Parse<LibraryRole>(roleValue));

        Assert.True(changed);
        Assert.Equal(Enum.Parse<LibraryRole>(roleValue), membership.Role);
        Assert.False(membership.ChangeRole(membership.Role));
    }

    [Fact]
    public void ChangeRole_ForOwnerOrOwnerTarget_RejectsOwnershipMutation()
    {
        LibraryMembership owner = LibraryMembership.CreateOwner(
            Guid.NewGuid(),
            Guid.NewGuid(),
            JoinedAt);
        LibraryMembership member = LibraryMembership.CreateInvited(
            Guid.NewGuid(),
            Guid.NewGuid(),
            LibraryRole.Editor,
            JoinedAt);

        Assert.Throws<InvalidOperationException>(() => owner.ChangeRole(LibraryRole.Admin));
        Assert.Throws<InvalidOperationException>(() => member.ChangeRole(LibraryRole.Owner));
    }

    [Fact]
    public void AssignSyncVersion_WithAllocatedVersion_UpdatesMembershipVersion()
    {
        LibraryMembership membership = LibraryMembership.CreateOwner(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            JoinedAt);

        membership.AssignSyncVersion(42);

        Assert.Equal(42, membership.SyncVersion);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AssignSyncVersion_WithNonPositiveVersion_RejectsValue(long version)
    {
        LibraryMembership membership = LibraryMembership.CreateOwner(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            JoinedAt);

        ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => membership.AssignSyncVersion(version));

        Assert.Equal("version", exception.ParamName);
        Assert.Equal(0, membership.SyncVersion);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CreateOwner_WithEmptyIdentity_RejectsValue(
        bool emptyLibraryId,
        bool emptyAccountId)
    {
        Guid libraryId = emptyLibraryId ? Guid.Empty : Guid.CreateVersion7();
        Guid accountId = emptyAccountId ? Guid.Empty : Guid.CreateVersion7();

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            LibraryMembership.CreateOwner(libraryId, accountId, JoinedAt));

        Assert.StartsWith(
            "Library membership identity is invalid.",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void CreateOwner_WithNonUtcTimestamp_RejectsValue()
    {
        var nonUtcJoinedAt =
            new DateTimeOffset(2026, 8, 11, 15, 30, 0, TimeSpan.FromHours(3));

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            LibraryMembership.CreateOwner(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                nonUtcJoinedAt));

        Assert.Equal("joinedAt", exception.ParamName);
        Assert.StartsWith("Timestamp must use UTC.", exception.Message, StringComparison.Ordinal);
    }
}
