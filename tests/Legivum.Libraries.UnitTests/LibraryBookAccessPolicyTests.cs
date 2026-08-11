using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Books;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class LibraryBookAccessPolicyTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void CanAdd_UsesTheApprovedRoleMatrix(int roleValue, bool expected)
    {
        var role = (LibraryRole)roleValue;

        Assert.Equal(expected, LibraryBookAccessPolicy.CanAdd(role));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void CanList_AllowsKnownMembershipRoles(int roleValue)
    {
        var role = (LibraryRole)roleValue;

        Assert.True(LibraryBookAccessPolicy.CanList(role));
    }

    [Fact]
    public void UnknownRole_IsDeniedByDefault()
    {
        var unknown = (LibraryRole)int.MaxValue;

        Assert.False(LibraryBookAccessPolicy.CanAdd(unknown));
        Assert.False(LibraryBookAccessPolicy.CanList(unknown));
    }
}
