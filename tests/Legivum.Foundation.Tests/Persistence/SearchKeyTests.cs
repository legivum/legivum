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
    [InlineData("Işık", "isik")]
    [InlineData("Küçük Prens", "kucuk prens")]
    [InlineData("ÇĞÖŞÜ", "cgosu")]
    [InlineData("Kâğıt", "kagit")]
    [InlineData("Café Müller", "cafe muller")]
    [InlineData("Señor Gómez", "senor gomez")]
    [InlineData("Küçük", "kucuk")]
    [InlineData("The Republic", "the republic")]
    public void Fold_IgnoresCaseAndAccents(string value, string expected)
    {
        Assert.Equal(expected, SearchKey.Fold(value));
    }

    [Fact]
    public void Sql_TranslatesTheSameTableBeforeLowering()
    {
        string sql = SearchKey.Sql("edition.publisher");
        Assert.StartsWith("lower(translate(edition.publisher, 'İIıÇç", sql, StringComparison.Ordinal);
        Assert.EndsWith("uuuunn'))", sql, StringComparison.Ordinal);
    }
}
