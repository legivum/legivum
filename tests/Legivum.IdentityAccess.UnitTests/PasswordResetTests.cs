using System.Security.Cryptography;
using Legivum.Modules.IdentityAccess.Domain;
using Xunit;

namespace Legivum.IdentityAccess.UnitTests;

public sealed class PasswordResetTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CanConsume_AcceptsOnlyTheCurrentUnexpiredCredential()
    {
        byte[] first = SHA256.HashData("first"u8);
        byte[] second = SHA256.HashData("second"u8);
        PasswordReset reset = PasswordReset.Issue(
            Guid.CreateVersion7(),
            first,
            1,
            Now,
            Now.AddMinutes(15));

        Assert.True(reset.CanConsume(1, first, Now.AddMinutes(14)));
        Assert.False(reset.CanConsume(1, first, Now.AddMinutes(15)));
        Assert.False(reset.CanConsume(2, first, Now));
        Assert.False(reset.CanConsume(1, second, Now));
        Assert.False(reset.CanConsume(1, first.AsSpan(0, 16), Now));

        reset.Rotate(second, 1, Now.AddMinutes(1), Now.AddMinutes(16));

        Assert.False(reset.CanConsume(1, first, Now.AddMinutes(2)));
        Assert.True(reset.CanConsume(1, second, Now.AddMinutes(2)));
    }

    [Fact]
    public void Issue_RejectsMalformedCredentialsAndTimestamps()
    {
        Guid accountId = Guid.CreateVersion7();
        byte[] hash = SHA256.HashData("valid"u8);

        Assert.Throws<ArgumentException>(() =>
            PasswordReset.Issue(Guid.Empty, hash, 1, Now, Now.AddMinutes(15)));
        Assert.Throws<ArgumentException>(() =>
            PasswordReset.Issue(accountId, new byte[16], 1, Now, Now.AddMinutes(15)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PasswordReset.Issue(accountId, hash, 0, Now, Now.AddMinutes(15)));
        Assert.Throws<ArgumentException>(() =>
            PasswordReset.Issue(accountId, hash, 1, Now, Now));
        Assert.Throws<ArgumentException>(() =>
            PasswordReset.Issue(
                accountId,
                hash,
                1,
                Now.ToOffset(TimeSpan.FromHours(3)),
                Now.AddMinutes(15)));
    }

    [Fact]
    public void Issue_KeepsItsOwnCopyOfTheHash()
    {
        byte[] hash = SHA256.HashData("copied"u8);
        PasswordReset reset = PasswordReset.Issue(
            Guid.CreateVersion7(),
            hash,
            1,
            Now,
            Now.AddMinutes(15));
        byte[] original = [.. hash];

        hash[0] ^= 0xFF;

        Assert.True(reset.CanConsume(1, original, Now));
    }
}
