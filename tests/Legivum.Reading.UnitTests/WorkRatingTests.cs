using System.Globalization;
using Legivum.Modules.Reading.Domain;
using Xunit;

namespace Legivum.Reading.UnitTests;

public sealed class WorkRatingTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("0.25", 1)]
    [InlineData("1", 4)]
    [InlineData("2.5", 10)]
    [InlineData("4.750", 19)]
    [InlineData("5", 20)]
    public void TryParseStars_WithQuarterSteps_CountsQuarterStars(string stars, int expected)
    {
        Assert.True(WorkRating.TryParseStars(Parse(stars), out short quarterStars));
        Assert.Equal(expected, quarterStars);
        Assert.Equal(Parse(stars), WorkRating.ToStars(quarterStars));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("0.2")]
    [InlineData("2.3")]
    [InlineData("4.9999")]
    [InlineData("5.25")]
    [InlineData("79228162514264337593543950335")]
    public void TryParseStars_OutsideTheQuarterSteps_Rejects(string stars) =>
        Assert.False(WorkRating.TryParseStars(Parse(stars), out _));

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void Create_OutsideTheScale_Throws(int quarterStars) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkRating.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            (short)quarterStars,
            Now));

    [Fact]
    public void Change_AdvancesTheRevisionOnlyForAnotherValue()
    {
        WorkRating rating = WorkRating.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            5,
            Now);

        rating.Change(5, Now.AddMinutes(1));
        Assert.Equal(1, rating.Revision);
        Assert.Equal(Now, rating.UpdatedAt);

        rating.Change(9, Now.AddMinutes(2));
        Assert.Equal(9, rating.QuarterStars);
        Assert.Equal(2, rating.Revision);
        Assert.Equal(Now.AddMinutes(2), rating.UpdatedAt);
    }

    private static decimal Parse(string value) =>
        decimal.Parse(value, CultureInfo.InvariantCulture);
}
