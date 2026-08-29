using Legivum.Modules.Sync.Domain;
using Xunit;

namespace Legivum.Sync.UnitTests;

public sealed class SyncOperationIdTests
{
    [Fact]
    public void IsVersion7_WithCreatedVersion7Identifier_ReturnsTrue() =>
        Assert.True(SyncOperationId.IsVersion7(Guid.CreateVersion7()));

    [Fact]
    public void IsVersion7_WithEmptyIdentifier_ReturnsFalse() =>
        Assert.False(SyncOperationId.IsVersion7(Guid.Empty));

    [Fact]
    public void IsVersion7_WithVersion4Identifier_ReturnsFalse() =>
        Assert.False(SyncOperationId.IsVersion7(Guid.NewGuid()));

    [Theory]
    [InlineData("0198f3c2-1c40-4b7a-9a1e-3f5c7d2b4e60")]
    [InlineData("0198f3c2-1c40-1b7a-9a1e-3f5c7d2b4e60")]
    [InlineData("0198f3c2-1c40-8b7a-9a1e-3f5c7d2b4e60")]
    public void IsVersion7_WithForeignVersionNibble_ReturnsFalse(string candidate) =>
        Assert.False(SyncOperationId.IsVersion7(Guid.Parse(candidate)));

    [Theory]
    [InlineData("0198f3c2-1c40-7b7a-1a1e-3f5c7d2b4e60")]
    [InlineData("0198f3c2-1c40-7b7a-7a1e-3f5c7d2b4e60")]
    [InlineData("0198f3c2-1c40-7b7a-ca1e-3f5c7d2b4e60")]
    [InlineData("0198f3c2-1c40-7b7a-fa1e-3f5c7d2b4e60")]
    public void IsVersion7_WithNonRfc9562Variant_ReturnsFalse(string candidate) =>
        Assert.False(SyncOperationId.IsVersion7(Guid.Parse(candidate)));

    [Theory]
    [InlineData("0198f3c2-1c40-7b7a-8a1e-3f5c7d2b4e60")]
    [InlineData("0198f3c2-1c40-7b7a-9a1e-3f5c7d2b4e60")]
    [InlineData("0198f3c2-1c40-7b7a-aa1e-3f5c7d2b4e60")]
    [InlineData("0198f3c2-1c40-7b7a-ba1e-3f5c7d2b4e60")]
    public void IsVersion7_WithRfc9562Variant_ReturnsTrue(string candidate) =>
        Assert.True(SyncOperationId.IsVersion7(Guid.Parse(candidate)));
}
