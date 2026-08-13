using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Domain;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class CopyTests
{
    [Theory]
    [InlineData(CatalogEditionFormat.Print, CopyMedium.Physical)]
    [InlineData(CatalogEditionFormat.EBook, CopyMedium.Digital)]
    [InlineData(CatalogEditionFormat.Audiobook, CopyMedium.Physical)]
    [InlineData(CatalogEditionFormat.Audiobook, CopyMedium.Digital)]
    internal void Create_AcceptsTheDurableFormatMediumMatrix(
        CatalogEditionFormat format,
        CopyMedium medium)
    {
        Copy copy = Create(format, medium, new byte[32]);

        Assert.Equal(format.ToString(), copy.CatalogFormat);
        Assert.Equal(medium, copy.Medium);
        Assert.Equal(CopyState.Active, copy.State);
    }

    [Theory]
    [InlineData(CatalogEditionFormat.Print, CopyMedium.Digital)]
    [InlineData(CatalogEditionFormat.EBook, CopyMedium.Physical)]
    internal void Create_RejectsAnIncompatibleFormatMediumPair(
        CatalogEditionFormat format,
        CopyMedium medium)
    {
        Assert.Throws<ArgumentException>(() => Create(format, medium, new byte[32]));
    }

    [Fact]
    public void Create_RequiresAndCopiesAnExactSha256Fingerprint()
    {
        Assert.Throws<ArgumentException>(() => Create(
            CatalogEditionFormat.Print,
            CopyMedium.Physical,
            new byte[31]));

        byte[] fingerprint = new byte[32];
        Copy copy = Create(CatalogEditionFormat.Print, CopyMedium.Physical, fingerprint);
        fingerprint[0] = 1;

        Assert.Equal(0, copy.RequestFingerprint[0]);
    }

    private static Copy Create(
        CatalogEditionFormat format,
        CopyMedium medium,
        byte[] fingerprint) =>
        Copy.Create(
            Guid.CreateVersion7(),
            new CatalogLibraryEditionId(Guid.CreateVersion7()),
            format,
            Guid.CreateVersion7(),
            Guid.NewGuid(),
            fingerprint,
            medium,
            DateTimeOffset.UtcNow);
}
