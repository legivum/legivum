using System.Globalization;
using Legivum.Modules.Reading.Domain;
using Xunit;

namespace Legivum.Reading.UnitTests;

public sealed class WorkRatingTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("0.5", 1)]
    [InlineData("1", 2)]
    [InlineData("2.5", 5)]
    [InlineData("4.50", 9)]
    [InlineData("5", 10)]
    public void TryParseStars_WithHalfSteps_CountsHalfStars(string stars, int expected)
    {
        Assert.True(WorkRating.TryParseStars(Parse(stars), out short halfStars));
        Assert.Equal(expected, halfStars);
        Assert.Equal(Parse(stars), WorkRating.ToStars(halfStars));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("0.4")]
    [InlineData("2.25")]
    [InlineData("4.9999")]
    [InlineData("5.5")]
    [InlineData("79228162514264337593543950335")]
    public void TryParseStars_OutsideTheHalfSteps_Rejects(string stars) =>
        Assert.False(WorkRating.TryParseStars(Parse(stars), out _));

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void Create_OutsideTheScale_Throws(int halfStars) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkRating.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            (short)halfStars,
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
        Assert.Equal(9, rating.HalfStars);
        Assert.Equal(2, rating.Revision);
        Assert.Equal(Now.AddMinutes(2), rating.UpdatedAt);
    }

    private static decimal Parse(string value) =>
        decimal.Parse(value, CultureInfo.InvariantCulture);
}
