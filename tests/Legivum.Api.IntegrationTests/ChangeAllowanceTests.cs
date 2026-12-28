using Legivum.Modules.Assistants.Features;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class ChangeAllowanceTests
{
    private static readonly Guid Credential = Guid.Parse("7a000000-0000-0000-0000-000000000001");

    private readonly Clock clock = new();

    [Fact]
    [Trait("Category", "Integration")]
    public void Minute_GivesRoomBackWhenItsFirstChangeIsAMinuteOld()
    {
        var allowance = new ChangeAllowance(clock);
        Assert.Null(allowance.Take(Credential, ChangeKind.ReadingList));
        clock.Advance(TimeSpan.FromSeconds(20));
        for (int change = 1; change < ChangeKind.ReadingList.PerMinute; change++)
        {
            Assert.Null(allowance.Take(Credential, ChangeKind.ReadingList));
        }

        ChangeRefusal refusal = Assert.IsType<ChangeRefusal>(allowance.Take(Credential, ChangeKind.ReadingList));
        Assert.Equal(new ChangeRefusal(false, 20, 40), refusal);
        Assert.Null(allowance.Take(Guid.NewGuid(), ChangeKind.ReadingList));

        // The number of seconds is the truth, and being refused costs nothing.
        clock.Advance(TimeSpan.FromSeconds(39.5));
        Assert.Equal(1, allowance.Take(Credential, ChangeKind.ReadingList)?.RetryAfterSeconds);
        clock.Advance(TimeSpan.FromSeconds(0.5));
        Assert.Null(allowance.Take(Credential, ChangeKind.ReadingList));
        Assert.Equal(20, allowance.Take(Credential, ChangeKind.ReadingList)?.RetryAfterSeconds);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Day_IsNamedWhenItIsUsedUp()
    {
        var allowance = new ChangeAllowance(clock);
        for (int change = 0; change < ChangeKind.ReadingList.PerDay; change++)
        {
            Assert.Null(allowance.Take(Credential, ChangeKind.ReadingList));
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(
            new ChangeRefusal(true, 100, (int)TimeSpan.FromMinutes((24 * 60) - 100).TotalSeconds),
            allowance.Take(Credential, ChangeKind.ReadingList));
        clock.Advance(TimeSpan.FromMinutes((24 * 60) - 100));
        Assert.Null(allowance.Take(Credential, ChangeKind.ReadingList));
        Assert.Equal(new ChangeRefusal(true, 100, 60), allowance.Take(Credential, ChangeKind.ReadingList));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void ManyCredentials_AreTidiedAway_WithoutForgettingRecentOnes()
    {
        var allowance = new ChangeAllowance(clock);
        for (int other = 0; other < 1_001; other++)
        {
            Assert.Null(allowance.Take(Guid.NewGuid(), ChangeKind.ReadingList));
        }
        clock.Advance(TimeSpan.FromDays(1));
        for (int change = 0; change < ChangeKind.ReadingList.PerMinute; change++)
        {
            Assert.Null(allowance.Take(Credential, ChangeKind.ReadingList));
        }
        Assert.NotNull(allowance.Take(Credential, ChangeKind.ReadingList));
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        internal void Advance(TimeSpan by) => now += by;
    }
}
