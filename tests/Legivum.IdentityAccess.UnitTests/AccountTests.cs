using Legivum.Modules.IdentityAccess.Domain;
using Xunit;

namespace Legivum.IdentityAccess.UnitTests;

public sealed class AccountTests
{
    [Theory]
    [InlineData("  Arda  ", "Arda", "ARDA")]
    [InlineData("Ａrda", "Arda", "ARDA")]
    [InlineData("Straße", "Straße", "STRAßE")]
    public void CreateAdministrator_WithValidUsername_NormalizesAndCreatesActiveAdmin(
        string input,
        string expectedDisplay,
        string expectedNormalized)
    {
        var now = new DateTimeOffset(2026, 8, 6, 12, 0, 0, TimeSpan.Zero);

        Account account = Account.CreateAdministrator(input, now);

        Assert.Equal(expectedDisplay, account.Username);
        Assert.Equal(expectedNormalized, account.NormalizedUsername);
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.True(account.IsInstanceAdmin);
        Assert.Equal(now, account.CreatedAt);
        Assert.Equal(now, account.UpdatedAt);
        Assert.NotEqual(Guid.Empty, account.Id);
        Assert.NotEqual(Guid.Empty, account.SecurityStamp);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ab")]
    public void CreateAdministrator_WithInvalidUsername_RejectsValue(string input)
    {
        var now = new DateTimeOffset(2026, 8, 6, 12, 0, 0, TimeSpan.Zero);

        Assert.Throws<ArgumentException>(() =>
            Account.CreateAdministrator(input, now));
    }

    [Fact]
    public void CreateAdministrator_WithNonUtcTimestamp_RejectsValue()
    {
        var now = new DateTimeOffset(2026, 8, 6, 12, 0, 0, TimeSpan.FromHours(3));

        Assert.Throws<ArgumentException>(() =>
            Account.CreateAdministrator("Arda", now));
    }

    [Fact]
    public void CreateMember_WithValidUsername_CreatesActiveNonAdministrator()
    {
        var now = new DateTimeOffset(2026, 8, 24, 12, 0, 0, TimeSpan.Zero);

        Account account = Account.CreateMember("  InvitedReader  ", now);

        Assert.Equal("InvitedReader", account.Username);
        Assert.Equal("INVITEDREADER", account.NormalizedUsername);
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.False(account.IsInstanceAdmin);
        Assert.Equal(now, account.CreatedAt);
        Assert.Equal(now, account.UpdatedAt);
    }
}
