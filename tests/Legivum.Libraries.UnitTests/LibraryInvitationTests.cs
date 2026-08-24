using Legivum.Modules.Libraries.Domain;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class LibraryInvitationTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_WithValidInput_CreatesPendingVersionedInvitation()
    {
        byte[] credentialHash = Enumerable.Range(0, 32)
            .Select(static value => (byte)value)
            .ToArray();

        LibraryInvitation invitation = Create(
            LibraryRole.Editor,
            allowsAccountCreation: true,
            credentialHash);
        credentialHash[0] = byte.MaxValue;

        Assert.Equal(7, invitation.Id.Version);
        Assert.Equal(LibraryRole.Editor, invitation.Role);
        Assert.True(invitation.AllowsAccountCreation);
        Assert.Equal((short)1, invitation.CredentialVersion);
        Assert.Equal(0, invitation.CredentialHash[0]);
        Assert.Equal(1, invitation.Revision);
        Assert.Equal(Now, invitation.CreatedAt);
        Assert.Equal(Now, invitation.UpdatedAt);
        Assert.Equal(Now.AddDays(7), invitation.ExpiresAt);
        Assert.Null(invitation.ConsumedAt);
        Assert.Null(invitation.RevokedAt);
        Assert.True(invitation.IsPendingAt(Now.AddDays(6)));
        Assert.False(invitation.IsPendingAt(Now.AddDays(7)));
    }

    [Fact]
    public void Create_WithOwnerRole_RejectsPrivilegeEscalation()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            Create(LibraryRole.Owner, allowsAccountCreation: false));

        Assert.Equal("role", exception.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void Create_WithInvalidCredentialHashLength_RejectsValue(int length)
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            Create(
                LibraryRole.Viewer,
                allowsAccountCreation: false,
                new byte[length]));

        Assert.Equal("credentialHash", exception.ParamName);
    }

    [Fact]
    public void Revoke_WithExpectedRevision_IsRecoverablyTerminal()
    {
        LibraryInvitation invitation = Create(
            LibraryRole.Admin,
            allowsAccountCreation: false);

        InvitationTransitionResult result = invitation.Revoke(1, Now.AddHours(1));

        Assert.Equal(InvitationTransitionResult.Applied, result);
        Assert.Equal(Now.AddHours(1), invitation.RevokedAt);
        Assert.Equal(Now.AddHours(1), invitation.UpdatedAt);
        Assert.Equal(2, invitation.Revision);
        Assert.False(invitation.IsPendingAt(Now.AddHours(1)));
        Assert.Equal(
            InvitationTransitionResult.NotPending,
            invitation.Revoke(2, Now.AddHours(2)));
    }

    [Fact]
    public void Consume_WithExpectedRevision_TransitionsExactlyOnce()
    {
        LibraryInvitation invitation = Create(
            LibraryRole.Viewer,
            allowsAccountCreation: false);

        InvitationTransitionResult result = invitation.Consume(1, Now.AddHours(1));

        Assert.Equal(InvitationTransitionResult.Applied, result);
        Assert.Equal(Now.AddHours(1), invitation.ConsumedAt);
        Assert.Equal(2, invitation.Revision);
        Assert.Equal(
            InvitationTransitionResult.NotPending,
            invitation.Consume(2, Now.AddHours(2)));
    }

    [Fact]
    public void Mutation_WithStaleRevision_DoesNotChangeInvitation()
    {
        LibraryInvitation invitation = Create(
            LibraryRole.Editor,
            allowsAccountCreation: false);

        InvitationTransitionResult result = invitation.Consume(2, Now.AddHours(1));

        Assert.Equal(InvitationTransitionResult.RevisionConflict, result);
        Assert.Equal(1, invitation.Revision);
        Assert.Null(invitation.ConsumedAt);
        Assert.Equal(Now, invitation.UpdatedAt);
    }

    [Fact]
    public void Mutation_AtExpiry_DoesNotChangeInvitation()
    {
        LibraryInvitation invitation = Create(
            LibraryRole.Editor,
            allowsAccountCreation: false);

        InvitationTransitionResult result = invitation.Consume(1, Now.AddDays(7));

        Assert.Equal(InvitationTransitionResult.NotPending, result);
        Assert.Equal(1, invitation.Revision);
        Assert.Null(invitation.ConsumedAt);
    }

    [Fact]
    public void Create_WithInvalidIdentityOrTime_RejectsValue()
    {
        Assert.Throws<ArgumentException>(() =>
            LibraryInvitation.Create(
                Guid.Empty,
                Guid.CreateVersion7(),
                LibraryRole.Editor,
                false,
                new byte[32],
                1,
                Guid.CreateVersion7(),
                Now,
                Now.AddDays(7)));
        Assert.Throws<ArgumentException>(() =>
            LibraryInvitation.Create(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                LibraryRole.Editor,
                false,
                new byte[32],
                1,
                Guid.CreateVersion7(),
                Now,
                Now));
        Assert.Throws<ArgumentException>(() =>
            LibraryInvitation.Create(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                LibraryRole.Editor,
                false,
                new byte[32],
                0,
                Guid.CreateVersion7(),
                Now,
                Now.AddDays(7)));
    }

    private static LibraryInvitation Create(
        LibraryRole role,
        bool allowsAccountCreation,
        byte[]? credentialHash = null) =>
        LibraryInvitation.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            role,
            allowsAccountCreation,
            credentialHash ?? new byte[32],
            credentialVersion: 1,
            Guid.CreateVersion7(),
            Now,
            Now.AddDays(7));
}
