using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;
using Legivum.Modules.Libraries.Features.Books;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class ManualBookDraftTests
{
    [Fact]
    public void Create_CanonicalizesTheRequestAndProducesAStableFingerprint()
    {
        Guid libraryId = Guid.CreateVersion7();
        AddBookRequest first = Request(
            title: "  Devlet  ",
            titleLanguage: "TR-latn-tr",
            isbn: "978-0-306-40615-7",
            authors: ["  Platon  ", "Çeviri yazımı korunur"],
            translators: ["  Sabahattin Eyüboğlu  "]);
        AddBookRequest equivalent = Request(
            title: "Devlet",
            titleLanguage: "tr-Latn-TR",
            isbn: "9780306406157",
            authors: ["Platon", "Çeviri yazımı korunur"],
            translators: ["Sabahattin Eyüboğlu"]);

        ManualBookDraft canonical = ManualBookDraft.Create(libraryId, first);
        ManualBookDraft replay = ManualBookDraft.Create(libraryId, equivalent);

        Assert.Equal("Devlet", canonical.CatalogDraft.Title);
        Assert.Equal("tr-Latn-TR", canonical.CatalogDraft.TitleLanguage);
        Assert.Equal("9780306406157", canonical.CatalogDraft.Isbn);
        Assert.Equal(["Platon", "Çeviri yazımı korunur"], canonical.CatalogDraft.Authors);
        Assert.Equal(["Sabahattin Eyüboğlu"], canonical.CatalogDraft.Translators);
        Assert.Equal(canonical.Fingerprint, replay.Fingerprint);
    }

    [Fact]
    public void Create_FingerprintIncludesLibraryAndContributorOrder()
    {
        Guid libraryId = Guid.CreateVersion7();
        AddBookRequest request = Request(authors: ["A", "B"]);

        ManualBookDraft baseline = ManualBookDraft.Create(libraryId, request);
        ManualBookDraft otherLibrary = ManualBookDraft.Create(Guid.CreateVersion7(), request);
        ManualBookDraft reordered = ManualBookDraft.Create(
            libraryId,
            request with { Authors = ["B", "A"] });

        Assert.NotEqual(baseline.Fingerprint, otherLibrary.Fingerprint);
        Assert.NotEqual(baseline.Fingerprint, reordered.Fingerprint);
    }

    [Fact]
    public void Create_FingerprintCoversThePlaceOnlyWhenGiven()
    {
        Guid libraryId = new("0198b7a0-0000-7000-8000-000000000001");
        AddBookRequest request = new("Devlet", "Print", "Physical");

        ManualBookDraft without = ManualBookDraft.Create(libraryId, request);
        ManualBookDraft blank = ManualBookDraft.Create(libraryId, request with { PublicationPlace = "  " });
        ManualBookDraft with = ManualBookDraft.Create(libraryId, request with { PublicationPlace = " Ankara " });
        ManualBookDraft inSeries = ManualBookDraft.Create(libraryId, request with { SeriesTitle = "Ankara" });
        ManualBookDraft tall = ManualBookDraft.Create(libraryId, request with { HeightMillimetres = 210 });
        DateTimeOffset then = new(2024, 3, 5, 21, 0, 0, TimeSpan.FromHours(3));
        ManualBookDraft earlier = ManualBookDraft.Create(libraryId, request with { AddedAt = then });
        ManualBookDraft sameMoment = ManualBookDraft.Create(libraryId, request with { AddedAt = then.ToUniversalTime() });
        Assert.Equal(earlier.Fingerprint, sameMoment.Fingerprint);

        Assert.Equal(5, new[] { without, with, inSeries, tall, earlier }
            .Select(draft => Convert.ToHexStringLower(draft.Fingerprint)).Distinct().Count());

        Assert.Equal("Ankara", with.CatalogDraft.PublicationPlace);
        Assert.Equal(without.Fingerprint, blank.Fingerprint);
        Assert.NotEqual(without.Fingerprint, with.Fingerprint);
        // Stored by copies added before the field existed; it must not move.
        Assert.Equal("aec427f54cf71560e8a2ef81a8d48bdab73aa980f268e0aa254e147707a5e704", Convert.ToHexStringLower(without.Fingerprint));
    }

    [Fact]
    public void Create_FingerprintIncludesThePublicVisibilityOverride()
    {
        Guid libraryId = Guid.CreateVersion7();
        AddBookRequest visible = Request();
        AddBookRequest hidden = visible with { HideFromPublic = true };

        ManualBookDraft visibleDraft = ManualBookDraft.Create(libraryId, visible);
        ManualBookDraft hiddenDraft = ManualBookDraft.Create(libraryId, hidden);

        Assert.False(visibleDraft.HideFromPublic);
        Assert.True(hiddenDraft.HideFromPublic);
        Assert.NotEqual(visibleDraft.Fingerprint, hiddenDraft.Fingerprint);
    }

    [Fact]
    public void SharedReuseFingerprintIncludesThePublicVisibilityOverride()
    {
        Guid libraryId = Guid.CreateVersion7();
        Guid editionId = Guid.CreateVersion7();

        byte[] visible = SharedBookRequestFingerprint.Compute(
            libraryId,
            editionId,
            CopyMedium.Physical,
            hideFromPublic: false,
            locationId: null);
        byte[] hidden = SharedBookRequestFingerprint.Compute(
            libraryId,
            editionId,
            CopyMedium.Physical,
            hideFromPublic: true,
            locationId: null);

        Assert.NotEqual(visible, hidden);
    }

    [Fact]
    public void FingerprintsIncludeTheCopyDetailsOnlyWhenGiven()
    {
        Guid libraryId = Guid.CreateVersion7();
        Guid editionId = Guid.CreateVersion7();
        AddBookRequest plain = Request();
        AddBookRequest[] requests =
        [
            plain,
            plain with { Binding = "Hardcover" },
            plain with { Condition = "Good" },
            plain with { AcquisitionSource = "Good" },
            plain with { Note = "Good" },
            plain with { AcquiredOn = new DateOnly(2026, 8, 1) },
        ];

        Assert.Equal(
            requests.Length,
            requests.Select(request => Convert.ToHexString(
                ManualBookDraft.Create(libraryId, request).Fingerprint)).Distinct().Count());
        Assert.Equal(
            ManualBookDraft.Create(libraryId, plain).Fingerprint,
            ManualBookDraft.Create(libraryId, plain with { Binding = "", Condition = " " }).Fingerprint);
        Assert.Throws<ArgumentException>(() => ManualBookDraft.Create(
            libraryId,
            plain with { Format = "EBook", CopyMedium = "Digital", Binding = "Hardcover" }));

        byte[] Shared(CopyDetails? details) => SharedBookRequestFingerprint.Compute(
            libraryId, editionId, CopyMedium.Physical, false, null, details);
        Assert.Equal(Shared(null), Shared(CopyDetails.Empty));
        Assert.NotEqual(
            Shared(null),
            Shared(CopyDetails.Create("Hardcover", null, null, null, null)));
    }

    [Fact]
    public void SharedReuseFingerprintIncludesTheLocationAssignment()
    {
        Guid libraryId = Guid.CreateVersion7();
        Guid editionId = Guid.CreateVersion7();
        Guid locationId = Guid.CreateVersion7();

        byte[] noLocation = SharedBookRequestFingerprint.Compute(
            libraryId,
            editionId,
            CopyMedium.Physical,
            hideFromPublic: false,
            locationId: null);
        byte[] withLocation = SharedBookRequestFingerprint.Compute(
            libraryId,
            editionId,
            CopyMedium.Physical,
            hideFromPublic: false,
            locationId);
        byte[] otherLocation = SharedBookRequestFingerprint.Compute(
            libraryId,
            editionId,
            CopyMedium.Physical,
            hideFromPublic: false,
            Guid.CreateVersion7());

        Assert.NotEqual(noLocation, withLocation);
        Assert.NotEqual(withLocation, otherLocation);
    }

    [Fact]
    public void ManualDraftFingerprintIncludesTheLocationAssignment()
    {
        Guid libraryId = Guid.CreateVersion7();
        Guid locationId = Guid.CreateVersion7();

        ManualBookDraft noLocation = ManualBookDraft.Create(
            libraryId,
            Request());
        ManualBookDraft withLocation = ManualBookDraft.Create(
            libraryId,
            Request() with { LocationId = locationId });
        ManualBookDraft otherLocation = ManualBookDraft.Create(
            libraryId,
            Request() with { LocationId = Guid.CreateVersion7() });

        Assert.Equal(locationId, withLocation.LocationId);
        Assert.NotEqual(noLocation.Fingerprint, withLocation.Fingerprint);
        Assert.NotEqual(withLocation.Fingerprint, otherLocation.Fingerprint);
    }

    [Fact]
    public void Create_RejectsInvalidPairsAndConditionalFields()
    {
        Guid libraryId = Guid.CreateVersion7();

        Assert.Throws<ArgumentException>(() => ManualBookDraft.Create(
            libraryId,
            Request(format: "Print", medium: "Digital")));
        Assert.Throws<ArgumentException>(() => ManualBookDraft.Create(
            libraryId,
            Request(format: "EBook", medium: "Digital", durationSeconds: 10)));
        Assert.Throws<ArgumentException>(() => ManualBookDraft.Create(
            libraryId,
            Request(originalTitleLanguage: "en")));
        Assert.Throws<ArgumentException>(() => ManualBookDraft.Create(
            libraryId,
            Request(isbn: "9780306406158")));
    }

    [Fact]
    public void Create_RejectsControlCharactersAndUnboundedContributorLists()
    {
        Guid libraryId = Guid.CreateVersion7();

        Assert.Throws<ArgumentException>(() => ManualBookDraft.Create(
            libraryId,
            Request(title: "line one\nline two")));
        Assert.Throws<ArgumentException>(() => ManualBookDraft.Create(
            libraryId,
            Request(authors: Enumerable.Repeat("Author", 17).ToArray())));
    }

    private static AddBookRequest Request(
        string title = "The Republic",
        string? titleLanguage = null,
        string? originalTitleLanguage = null,
        string? isbn = null,
        IReadOnlyList<string>? authors = null,
        IReadOnlyList<string>? translators = null,
        string format = "Print",
        string medium = "Physical",
        int? durationSeconds = null) =>
        new(
            Title: title,
            Format: format,
            CopyMedium: medium,
            TitleLanguage: titleLanguage,
            OriginalTitle: null,
            OriginalTitleLanguage: originalTitleLanguage,
            Isbn: isbn,
            DurationSeconds: durationSeconds,
            Authors: authors,
            Translators: translators);
}
