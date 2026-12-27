using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Catalog.Domain;
using Xunit;

namespace Legivum.Catalog.UnitTests;

public sealed class CatalogDomainTests
{
    [Fact]
    public void Promotion_CreatesOneWayLocalToSharedMappingsWithoutMutatingSource()
    {
        Guid libraryId = Guid.CreateVersion7();
        DateTimeOffset now = new(2026, 8, 13, 16, 30, 0, TimeSpan.Zero);
        Work localWork = Work.Create(CatalogOwnership.ForLibrary(libraryId), "Republic", "en", now);
        Edition localEdition = Edition.Create(
            localWork.Id,
            CatalogOwnership.ForLibrary(libraryId),
            "Republic",
            EditionFormat.Print,
            416,
            null,
            now);
        Work sharedWork = Work.Create(CatalogOwnership.Shared, "Republic", "en", now);
        Edition sharedEdition = Edition.Create(
            sharedWork.Id,
            CatalogOwnership.Shared,
            "Republic",
            EditionFormat.Print,
            416,
            null,
            now);

        CatalogWorkPromotion workPromotion = CatalogWorkPromotion.Create(localWork, sharedWork, now);
        CatalogEditionPromotion editionPromotion = CatalogEditionPromotion.Create(
            localEdition,
            sharedEdition,
            workPromotion,
            now);

        Assert.Equal(localWork.Id, workPromotion.LocalWorkId);
        Assert.Equal(sharedWork.Id, workPromotion.SharedWorkId);
        Assert.Equal(localEdition.Id, editionPromotion.LocalEditionId);
        Assert.Equal(sharedEdition.Id, editionPromotion.SharedEditionId);
        Assert.Equal(CatalogScope.Library, localWork.Scope);
        Assert.Equal(CatalogScope.Library, localEdition.Scope);
        Assert.Equal(CatalogScope.Shared, sharedWork.Scope);
        Assert.Equal(CatalogScope.Shared, sharedEdition.Scope);
    }

    [Fact]
    public void Promotion_DefaultDeniesNonLocalSourceAndNonSharedTarget()
    {
        Guid libraryId = Guid.CreateVersion7();
        DateTimeOffset now = new(2026, 8, 13, 16, 30, 0, TimeSpan.Zero);
        Work sharedSource = Work.Create(CatalogOwnership.Shared, "Republic", "en", now);
        Work localTarget = Work.Create(CatalogOwnership.ForLibrary(libraryId), "Republic", "en", now);

        Assert.Throws<ArgumentException>(() =>
            CatalogWorkPromotion.Create(sharedSource, localTarget, now));
    }

    [Fact]
    public void LocalOwnership_UsesTheOwningLibraryAsItsDurableScopeKey()
    {
        Guid libraryId = Guid.CreateVersion7();

        CatalogOwnership ownership = CatalogOwnership.ForLibrary(libraryId);

        Assert.Equal(CatalogScope.Library, ownership.Scope);
        Assert.Equal(libraryId, ownership.OwnerLibraryId);
        Assert.Equal(libraryId, ownership.ScopeKey);
    }

    [Fact]
    public void SharedOwnership_UsesTheReservedEmptyScopeKey()
    {
        CatalogOwnership ownership = CatalogOwnership.Shared;

        Assert.Equal(CatalogScope.Shared, ownership.Scope);
        Assert.Null(ownership.OwnerLibraryId);
        Assert.Equal(Guid.Empty, ownership.ScopeKey);
    }

    [Fact]
    public void WorkTitle_RejectsMultilineOrOversizedVisibleText()
    {
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(Guid.CreateVersion7());
        var work = Work.Create(ownership, "Title", null, DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentException>(() => work.AddTitle(
            WorkTitleKind.Preferred,
            "line one\nline two",
            null,
            0));
        Assert.Throws<ArgumentException>(() => work.AddTitle(
            WorkTitleKind.Preferred,
            new string('x', 501),
            null,
            0));
    }

    [Fact]
    public void WorkTitle_CanonicalizesLanguageWithoutChangingVisibleText()
    {
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(Guid.CreateVersion7());
        var work = Work.Create(ownership, "Başlık", "tr", DateTimeOffset.UtcNow);

        WorkTitle title = work.AddTitle(
            WorkTitleKind.Preferred,
            "  İlyada  ",
            "TR-latn-tr",
            0);

        Assert.Equal("İlyada", title.Value);
        Assert.Equal("tr-Latn-TR", title.Language);
    }

    [Theory]
    [InlineData("1n")]
    [InlineData("en-abcdefghi")]
    [InlineData("en--US")]
    internal void WorkTitle_RejectsInvalidLanguageShape(string language)
    {
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(Guid.CreateVersion7());
        var work = Work.Create(ownership, "Title", null, DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentException>(() => work.AddTitle(
            WorkTitleKind.Preferred,
            "Title",
            language,
            0));
    }

    [Fact]
    public void Edition_EnforcesDurationBoundsAndCanonicalOptionalFields()
    {
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(Guid.CreateVersion7());
        var work = Work.Create(ownership, "Title", null, DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentException>(() => Edition.Create(
            work.Id,
            ownership,
            "Printed",
            EditionFormat.Print,
            120,
            10,
            DateTimeOffset.UtcNow));

        Edition edition = Edition.Create(
            work.Id,
            ownership,
            "Printed",
            EditionFormat.Audiobook,
            null,
            3_600,
            DateTimeOffset.UtcNow,
            language: "EN-us",
            publisher: "  Press  ");

        Assert.Equal("en-US", edition.Language);
        Assert.Equal("Press", edition.Publisher);
    }

    [Theory]
    [InlineData("0-306-40615-2", "0306406152")]
    [InlineData("978-0-306-40615-7", "9780306406157")]
    internal void EditionIdentifier_CanonicalizesChecksumValidIsbn(
        string input,
        string expected)
    {
        EditionIdentifier identifier = EditionIdentifier.CreateIsbn(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            input);

        Assert.Equal(expected, identifier.Value);
    }

    [Fact]
    public void EditionIdentifier_RejectsChecksumValidNonBooklandIsbn13()
    {
        Assert.Throws<ArgumentException>(() => EditionIdentifier.CreateIsbn(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "9770306406151"));
    }

    [Fact]
    public void EditionIdentifier_RejectsInvalidChecksum()
    {
        Assert.Throws<ArgumentException>(() => EditionIdentifier.CreateIsbn(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "9780306406158"));
    }

    [Theory]
    [InlineData(" \n ")]
    [InlineData("\t\r\t")]
    [InlineData(" \0 ")]
    internal void OptionalInputs_RejectControlCharactersBeforeWhitespaceCanonicalization(string value)
    {
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(Guid.CreateVersion7());
        Work work = Work.Create(ownership, "Title", null, DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentException>(() => Edition.Create(
            work.Id,
            ownership,
            "Printed",
            EditionFormat.Print,
            null,
            null,
            DateTimeOffset.UtcNow,
            subtitle: value));
        Assert.Throws<ArgumentException>(() => work.AddTitle(
            WorkTitleKind.Alternative,
            "Other",
            value,
            1));
    }

    [Theory]
    [InlineData("ZH-hans-cn", "zh-Hans-CN")]
    [InlineData("ES-419", "es-419")]
    internal void WorkTitle_AcceptsAndCanonicalizesStructurallyValidRfc5646Tags(
        string input,
        string expected)
    {
        Work work = Work.Create(
            CatalogOwnership.ForLibrary(Guid.CreateVersion7()),
            "Title",
            input,
            DateTimeOffset.UtcNow);

        Assert.Equal(expected, Assert.Single(work.Titles).Language);
    }

    [Theory]
    [InlineData("en-a")]
    [InlineData("en-x")]
    [InlineData("x")]
    [InlineData("abcd-abc")]
    [InlineData("en-GB-oed")]
    [InlineData("zh-cmn-Hans-CN")]
    [InlineData("sl-rozaj")]
    [InlineData("en-a-myext")]
    [InlineData("x-whatever")]
    internal void WorkTitle_RejectsStructurallyInvalidRfc5646Tags(string input)
    {
        Assert.Throws<ArgumentException>(() => Work.Create(
            CatalogOwnership.ForLibrary(Guid.CreateVersion7()),
            "Title",
            input,
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void LibraryBinding_RejectsAnotherLibrarysLocalEdition()
    {
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(Guid.CreateVersion7());
        var work = Work.Create(ownership, "Title", null, DateTimeOffset.UtcNow);
        Edition edition = Edition.Create(
            work.Id,
            ownership,
            "Printed",
            EditionFormat.Print,
            1,
            null,
            DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentException>(() => LibraryEditionBinding.Create(
            Guid.CreateVersion7(),
            edition,
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Work_CreateRequiresAndAtomicallyAddsAPreferredTitle()
    {
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(Guid.CreateVersion7());

        Assert.Throws<ArgumentException>(() => Work.Create(
            ownership,
            "   ",
            null,
            DateTimeOffset.UtcNow));

        Work work = Work.Create(ownership, "  The Republic  ", "EN-us", DateTimeOffset.UtcNow);
        WorkTitle preferred = Assert.Single(work.Titles);
        Assert.Equal(WorkTitleKind.Preferred, preferred.Kind);
        Assert.Equal("The Republic", preferred.Value);
        Assert.Equal("en-US", preferred.Language);
        Assert.Equal(CatalogProvenance.Manual, work.Provenance);
    }

    [Fact]
    public void DomainFactories_RejectUndefinedEnumValues()
    {
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(Guid.CreateVersion7());
        Work work = Work.Create(ownership, "Title", null, DateTimeOffset.UtcNow);

        Assert.Throws<ArgumentOutOfRangeException>(() => work.AddTitle(
            (WorkTitleKind)999,
            "Other",
            null,
            1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Edition.Create(
            work.Id,
            ownership,
            "Printed",
            (EditionFormat)999,
            null,
            null,
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void DomainFactories_RejectMissingOwnershipAndHardcodeManualProvenance()
    {
        Assert.Throws<ArgumentNullException>(() => Work.Create(
            null!,
            "Title",
            null,
            DateTimeOffset.UtcNow));

        Contributor contributor = Contributor.Create(
            CatalogOwnership.ForLibrary(Guid.CreateVersion7()),
            "Author",
            DateTimeOffset.UtcNow);
        Assert.Equal(CatalogProvenance.Manual, contributor.Provenance);
    }

    [Fact]
    public void LocalMetadataUpdate_ReplacesCanonicalValuesAndAdvancesOneRevision()
    {
        Guid libraryId = Guid.CreateVersion7();
        DateTimeOffset createdAt = new(2026, 8, 17, 20, 0, 0, TimeSpan.Zero);
        DateTimeOffset updatedAt = createdAt.AddMinutes(5);
        CatalogOwnership ownership = CatalogOwnership.ForLibrary(libraryId);
        Work work = Work.Create(ownership, "Old title", "en", createdAt);
        work.AddOptionalOriginalTitle("Original", "en");
        Edition edition = Edition.Create(
            work.Id,
            ownership,
            "Old title",
            EditionFormat.Print,
            100,
            null,
            createdAt);
        LibraryEditionBinding binding = LibraryEditionBinding.Create(
            libraryId,
            edition,
            createdAt);

        work.UpdateTitles("  Yeni başlık  ", "TR", null, null, updatedAt);
        edition.UpdateMetadata(
            "  Yeni başlık  ",
            " Alt başlık ",
            "TR",
            " Yayınevi ",
            " Ankara ",
            2026,
            2,
            " İkinci baskı ",
            240,
            null,
            CatalogSeriesAndSize.Create(" Dizi ", " 12 ", 210),
            updatedAt);
        Assert.Equal(("Dizi", "12", 210), (edition.SeriesTitle, edition.SeriesNumber, edition.HeightMillimetres));

        Assert.True(binding.TryAdvanceRevision(1));
        Assert.False(binding.TryAdvanceRevision(1));
        Assert.Equal(2, binding.Revision);
        Assert.Equal(updatedAt, work.UpdatedAt);
        Assert.Equal(updatedAt, edition.UpdatedAt);
        WorkTitle preferred = Assert.Single(
            work.Titles,
            title => title.Kind == WorkTitleKind.Preferred);
        Assert.Equal("Yeni başlık", preferred.Value);
        Assert.Equal("tr", preferred.Language);
        Assert.DoesNotContain(work.Titles, title => title.Kind == WorkTitleKind.Original);
        Assert.Equal("Yeni başlık", edition.PrintedTitle);
        Assert.Equal("Alt başlık", edition.Subtitle);
        Assert.Equal("Yayınevi", edition.Publisher);
        Assert.Equal(240, edition.PageCount);
        Assert.Equal(EditionFormat.Print.ToString(), edition.Format);
    }
}
