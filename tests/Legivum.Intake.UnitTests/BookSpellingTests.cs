using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Features;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class BookSpellingTests
{
    [Theory]
    // Capitals and punctuation stay as they are.
    [InlineData("Toplum Sozlesmesi", "Toplum sözleşmesi /", "Toplum Sözleşmesi")]
    [InlineData("Is Bankasi Kultur Yayinlari", "İş Bankası Kültür Yayınları", "İş Bankası Kültür Yayınları")]
    [InlineData("Is Bankasi", "iş bankası", "İş Bankası")]
    [InlineData("KIRMIZI PAZARTESI", "Kırmızı pazartesi", "KIRMIZI PAZARTESİ")]
    [InlineData("Jose Saramago", "José Saramago", "José Saramago")]
    // What is there already is never taken away.
    [InlineData("Toplum Sözleşmesi", "Toplum Sozlesmesı", "Toplum Sözleşmesi")]
    // Other words, or nothing better: left alone.
    [InlineData("Boyle Soylesi Zerdust", "Böyle Söyledi Zerdüşt", "Boyle Soylesi Zerdust")]
    [InlineData("Toplum Sozlesmesi", "Toplum Sözleşmesi Üzerine", "Toplum Sozlesmesi")]
    [InlineData("In Search of Lost Time", "In search of lost time", "In Search of Lost Time")]
    [InlineData("Devlet", null, "Devlet")]
    public void FillAccents_ChangesOnlyLostLetters(string text, string? better, string expected) =>
        Assert.Equal(expected, BookSpelling.FillAccents(text, better));

    [Fact]
    public void Share_SpreadsTheBestSpellingAmongRecordsOfOneBook()
    {
        IntakeBookCandidate[] shared = BookSpelling.Share(
        [
            Book("Toplum Sozlesmesi", "Jean-Jacques Rousseau", "Is Bankasi", null),
            Book("Toplum sözleşmesi", "J. J. Rousseau", "İş Bankası", "9789754587173"),
            Book("Kar", "Orhan Pamuk", "Iletisim", "9789750500000"),
            Book("Kâr", "Başka Biri", "İletişim", "9786053600008"),
        ]);

        Assert.Equal(["Toplum Sözleşmesi", "Toplum sözleşmesi", "Kar", "Kâr"], shared.Select(book => book.Title));
        Assert.Equal(["İş Bankası", "İş Bankası", "İletişim", "İletişim"], shared.Select(book => book.Publisher));
    }

    private static IntakeBookCandidate Book(string title, string author, string publisher, string? isbn) =>
        new(isbn, title, null, null, publisher, null, null, null, null, null, [author], [], "Print", null, "Test", null);
}
