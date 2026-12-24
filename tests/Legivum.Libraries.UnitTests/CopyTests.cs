using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Domain;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class CopyTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 17, 12, 0, 0, TimeSpan.Zero);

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
        Assert.False(copy.HideFromPublic);
    }

    [Fact]
    public void Visibility_CanOnlyHideTheCopyAndParticipatesInMetadataRevision()
    {
        Copy copy = Create(
            CatalogEditionFormat.Print,
            CopyMedium.Physical,
            new byte[32],
            hideFromPublic: true);

        Assert.True(copy.HideFromPublic);

        copy.UpdateDetails(
            null,
            CopyDetails.Empty,
            hideFromPublic: false,
            Now.AddMinutes(1));

        Assert.False(copy.HideFromPublic);
        Assert.Equal(2, copy.Revision);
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

    [Fact]
    public void UpdateDetails_ChangesMetadataAndLocationAndAdvancesRevision()
    {
        Copy copy = Create(CatalogEditionFormat.Print, CopyMedium.Physical, new byte[32]);
        Guid locationId = Guid.CreateVersion7();

        bool locationChanged = copy.UpdateDetails(
            locationId,
            CopyDetails.Create(
                "Hardcover",
                " Very good ",
                new DateOnly(2026, 8, 1),
                "Used bookshop",
                "Signed by the translator."),
            false,
            Now.AddMinutes(1));

        Assert.True(locationChanged);
        Assert.Equal(locationId, copy.LocationId);
        Assert.Equal(CopyBinding.Hardcover, copy.Binding);
        Assert.Equal("Very good", copy.Condition);
        Assert.Equal(new DateOnly(2026, 8, 1), copy.AcquiredOn);
        Assert.Equal("Used bookshop", copy.AcquisitionSource);
        Assert.Equal("Signed by the translator.", copy.Note);
        Assert.Equal(2, copy.Revision);
        Assert.Equal(Now.AddMinutes(1), copy.UpdatedAt);
    }

    [Fact]
    public void Binding_IsOnlyForPrintedCopiesAndKnownNames()
    {
        CopyDetails bound = CopyDetails.Create("Paperback", null, null, null, null);

        Assert.Equal(
            CopyBinding.Paperback,
            Create(CatalogEditionFormat.Print, CopyMedium.Physical, new byte[32], details: bound).Binding);
        Assert.Throws<ArgumentException>(() => Create(
            CatalogEditionFormat.EBook,
            CopyMedium.Digital,
            new byte[32],
            details: bound));
        Assert.Throws<ArgumentException>(() => Create(
                CatalogEditionFormat.Audiobook,
                CopyMedium.Physical,
                new byte[32])
            .UpdateDetails(null, bound, false, Now.AddMinutes(1)));
        Assert.Throws<ArgumentException>(() =>
            CopyDetails.Create("paperback", null, null, null, null));
        Assert.Throws<ArgumentException>(() => CopyDetails.Create("0", null, null, null, null));
        Assert.Null(CopyDetails.Create("", null, null, null, null).Binding);
    }

    [Fact]
    public void UpdateDetails_WithUnchangedLocation_DoesNotReportAMove()
    {
        Copy copy = Create(CatalogEditionFormat.Print, CopyMedium.Physical, new byte[32]);

        bool locationChanged = copy.UpdateDetails(
            null,
            CopyDetails.Empty,
            false,
            Now.AddMinutes(1));

        Assert.False(locationChanged);
        Assert.Equal(1, copy.Revision);
    }

    [Fact]
    public void ArchiveAndRestore_PreserveIdentityAndAdvanceRevision()
    {
        Copy copy = Create(CatalogEditionFormat.Print, CopyMedium.Physical, new byte[32]);
        Guid actorId = Guid.CreateVersion7();

        copy.Archive(actorId, Now.AddMinutes(1));

        Assert.Equal(CopyState.Archived, copy.State);
        Assert.Equal(actorId, copy.ArchivedByAccountId);
        Assert.Equal(Now.AddMinutes(1), copy.ArchivedAt);
        Assert.Equal(2, copy.Revision);

        copy.Restore(Now.AddMinutes(2));

        Assert.Equal(CopyState.Active, copy.State);
        Assert.Null(copy.ArchivedByAccountId);
        Assert.Null(copy.ArchivedAt);
        Assert.Equal(3, copy.Revision);
    }

    [Fact]
    public void Lifecycle_RejectsRepeatedOrInvalidTransitions()
    {
        Copy copy = Create(CatalogEditionFormat.Print, CopyMedium.Physical, new byte[32]);

        Assert.Throws<InvalidOperationException>(() => copy.Restore(Now.AddMinutes(1)));
        copy.Archive(Guid.CreateVersion7(), Now.AddMinutes(1));
        Assert.Throws<InvalidOperationException>(() =>
            copy.Archive(Guid.CreateVersion7(), Now.AddMinutes(2)));
    }

    [Fact]
    public void Create_AssignsAnInitialPhysicalLocationAtRevisionOne()
    {
        Guid locationId = Guid.CreateVersion7();

        Copy copy = Copy.Create(
            Guid.CreateVersion7(),
            new CatalogLibraryEditionId(Guid.CreateVersion7()),
            CatalogEditionFormat.Print,
            Guid.CreateVersion7(),
            Guid.NewGuid(),
            new byte[32],
            CopyMedium.Physical,
            Now,
            hideFromPublic: false,
            locationId);

        Assert.Equal(locationId, copy.LocationId);
        Assert.Equal(1, copy.Revision);
    }

    [Theory]
    [InlineData(CatalogEditionFormat.EBook, CopyMedium.Digital)]
    [InlineData(CatalogEditionFormat.Audiobook, CopyMedium.Digital)]
    internal void Create_RejectsALocationOnADigitalCopy(
        CatalogEditionFormat format,
        CopyMedium medium)
    {
        Assert.Throws<ArgumentException>(() => Copy.Create(
            Guid.CreateVersion7(),
            new CatalogLibraryEditionId(Guid.CreateVersion7()),
            format,
            Guid.CreateVersion7(),
            Guid.NewGuid(),
            new byte[32],
            medium,
            Now,
            hideFromPublic: false,
            Guid.CreateVersion7()));
    }

    [Fact]
    public void Create_RejectsAnEmptyLocationIdentifier()
    {
        Assert.Throws<ArgumentException>(() => Copy.Create(
            Guid.CreateVersion7(),
            new CatalogLibraryEditionId(Guid.CreateVersion7()),
            CatalogEditionFormat.Print,
            Guid.CreateVersion7(),
            Guid.NewGuid(),
            new byte[32],
            CopyMedium.Physical,
            Now,
            hideFromPublic: false,
            Guid.Empty));
    }

    private static Copy Create(
        CatalogEditionFormat format,
        CopyMedium medium,
        byte[] fingerprint,
        bool hideFromPublic = false,
        CopyDetails? details = null) =>
        Copy.Create(
            Guid.CreateVersion7(),
            new CatalogLibraryEditionId(Guid.CreateVersion7()),
            format,
            Guid.CreateVersion7(),
            Guid.NewGuid(),
            fingerprint,
            medium,
            Now,
            hideFromPublic,
            details: details);
}
