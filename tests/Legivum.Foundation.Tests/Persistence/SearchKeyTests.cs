using Legivum.BuildingBlocks.Persistence;
using Xunit;

namespace Legivum.Foundation.Tests.Persistence;

public sealed class SearchKeyTests
{
    [Theory]
    [InlineData("İnce Memed", "ince memed")]
    [InlineData("INCE", "ince")]
    [InlineData("KIRMIZI", "kirmizi")]
    [InlineData("kırmızı", "kirmizi")]
    [InlineData("Işık", "işik")]
    [InlineData("ÇĞÖŞÜ", "çğöşü")]
    [InlineData("The Republic", "the republic")]
    public void Fold_TreatsEveryTurkishIAsTheSameLetter(string value, string expected)
    {
        Assert.Equal(expected, SearchKey.Fold(value));
    }

    [Fact]
    public void Sql_FoldsTheSameLettersAsTheQueryForm()
    {
        Assert.Equal(
            "lower(translate(edition.publisher, 'İIı', 'iii'))",
            SearchKey.Sql("edition.publisher"));
    }
}
