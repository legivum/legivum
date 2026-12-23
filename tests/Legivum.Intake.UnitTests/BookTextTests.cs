using Legivum.Modules.Intake.Features;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class BookTextTests
{
    [Theory]
    [InlineData("KÜRK", "kurk")]
    [InlineData("SABAHATTİN", "sabahattin")]
    [InlineData("Işık", "isik")]
    [InlineData("Çağrı", "cagri")]
    public void Fold_IgnoresCaseAccentsAndTurkishDots(string word, string expected) =>
        Assert.Equal(expected, BookText.Fold(word));

    [Fact]
    public void SearchWords_DropPrintedNoiseButKeepTheBook()
    {
        IReadOnlyList<string> words = BookText.SearchWords(
            "Oğuz ATAY\nTUTUNAMAYANLAR\nroman · 52 · İletişim Yayınları");

        Assert.Equal(["Oğuz", "ATAY", "TUTUNAMAYANLAR", "İletişim"], words);
    }

    [Theory]
    [InlineData("Roman", "Roman")]
    [InlineData("1984", "1984")]
    public void SearchWords_KeepTitlesThatLookLikeNoise(string text, string expected) =>
        Assert.Equal([expected], BookText.SearchWords(text));

    [Fact]
    public void SearchWords_AreBoundedAndFreeOfQuerySyntax()
    {
        IReadOnlyList<string> words = BookText.SearchWords(
            "title:(a* OR \"x\")~ " + string.Join(' ', Enumerable.Range(1000, 50)));

        Assert.Equal(BookText.MaximumWords, words.Count);
        Assert.All(words, word => Assert.All(word, letter => Assert.True(char.IsLetterOrDigit(letter))));
    }

    [Theory]
    [InlineData("Kitap Hırsızı")]
    [InlineData("Bir Gün")]
    [InlineData("Roman Gibi")]
    [InlineData("The Road")]
    [InlineData("Of Mice and Men")]
    [InlineData("22/11/63")]
    [InlineData("O")]
    public void Coverage_CountsWordsThatAreNoiseElsewhere(string title) =>
        Assert.Equal(1, BookText.Coverage(BookText.ComparedWords($"YAYINLARI {title} yazar"), title));

    [Fact]
    public void Text_WithMeaninglessCodePoints_IsStillRead() =>
        Assert.Equal(["ab", "cd"], BookText.Words("a\uFFFEb \uD800 c\uFDD0d").Where(word => word.Length > 1));

    [Theory]
    [InlineData("modonna", "madonna", true)]
    [InlineData("tutunamayaniar", "tutunamayanlar", true)]
    [InlineData("ali", "ari", false)]
    [InlineData("devlet", "demir", false)]
    public void Similar_ForgivesOnlyAFewMisreadLetters(string left, string right, bool expected) =>
        Assert.Equal(expected, BookText.Similar(left, right));

    [Fact]
    public void Coverage_MeasuresHowMuchOfTheTitleWasSeen()
    {
        string[] seen = ["kurk", "modonna"];

        Assert.Equal(1, BookText.Coverage(seen, "Kürk Madonna"));
        Assert.InRange(BookText.Coverage(seen, "Kürk Mantolu Madonna"), 0.5, 0.7);
        Assert.Equal(0, BookText.Coverage(seen, "…"));
    }
}
