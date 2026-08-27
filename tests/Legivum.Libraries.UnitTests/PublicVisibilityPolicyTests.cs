using Legivum.Modules.Libraries.Domain;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class PublicVisibilityPolicyTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void CanExposeCopy_NeverExpandsTheLibraryBoundary(
        bool isLibraryVisibleOnProfile,
        bool hideCopyFromPublic,
        bool expected) =>
        Assert.Equal(
            expected,
            PublicVisibilityPolicy.CanExposeCopy(
                isLibraryVisibleOnProfile,
                hideCopyFromPublic));
}
