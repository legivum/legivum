using Legivum.Modules.Intake.Infrastructure;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class MarcSeriesTests
{
    [Theory]
    [InlineData("Hasan Âli Yücel klasikler dizisi ;", "CCXII", "Hasan Âli Yücel klasikler dizisi", "CCXII")]
    [InlineData("Modern klasikler dizisi", "no. 45", "Modern klasikler dizisi", "45")]
    [InlineData("Felsefe dizisi ; 12", null, "Felsefe dizisi", "12")]
    [InlineData("(Dünya klasikleri dizisi ; Nu: 7)", null, "Dünya klasikleri dizisi", "7")]
    [InlineData("Anahtar kavramlar", null, "Anahtar kavramlar", null)]
    [InlineData("Can çağdaş ;", "88", "Can çağdaş", "88")]
    // The publisher's own numbering is no series.
    [InlineData("Can Yayınları ;", "2203", null, null)]
    [InlineData("CAN YAYINLARI ; 2203", null, null, null)]
    [InlineData("Can Sanat Yayınları", "14", null, null)]
    [InlineData("", "3", null, null)]
    [InlineData(null, null, null, null)]
    public void Read_KeepsRealSeriesOnly(string? title, string? number, string? series, string? position) =>
        Assert.Equal((series, position), MarcSeries.Read([(title, number)], "Can Sanat Yayınları"));

    [Fact]
    public void Read_PassesOverThePublisherToTheNextField() =>
        Assert.Equal(
            ("Çağdaş dünya edebiyatı", "9"),
            MarcSeries.Read([("Can Yayınları", "2203"), ("Çağdaş dünya edebiyatı", "9")], "Can Yayınları"));

    [Theory]
    [InlineData("20 cm.", 200)]
    [InlineData("19,5 cm", 195)]
    [InlineData("19.5 cm + 1 CD", 195)]
    [InlineData("13x20 cm.", 200)]
    [InlineData("21 x 13,5 cm", 210)]
    [InlineData("13 cm x 19 cm", 190)]
    [InlineData("20-23 cm", 230)]
    [InlineData("24cm.", 240)]
    [InlineData("4 cm", null)]
    [InlineData("250 cm", null)]
    [InlineData("188 s.", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Height_ReadsTheTallerSide(string? size, int? millimetres) =>
        Assert.Equal(millimetres, MarcSeries.HeightMillimetres(size));
}
