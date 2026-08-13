using Legivum.Modules.Libraries.Contracts;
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
            title,
            titleLanguage,
            OriginalTitle: null,
            originalTitleLanguage,
            Subtitle: null,
            EditionLanguage: null,
            Publisher: null,
            PublicationYear: null,
            EditionNumber: null,
            EditionStatement: null,
            isbn,
            PageCount: null,
            durationSeconds,
            authors,
            translators,
            format,
            medium);
}
