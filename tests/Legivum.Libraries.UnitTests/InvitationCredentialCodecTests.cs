using Legivum.Modules.Libraries.Features.Invitations;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class InvitationCredentialCodecTests
{
    [Fact]
    public void Issue_CreatesCanonicalCredentialAndStableHash()
    {
        IssuedInvitationCredential issued = InvitationCredentialCodec.Issue();

        Assert.Equal(46, issued.Credential.Length);
        Assert.StartsWith("v1.", issued.Credential, StringComparison.Ordinal);
        Assert.Equal((short)1, issued.Version);
        Assert.Equal(32, issued.Hash.Length);
        Assert.True(InvitationCredentialCodec.TryHash(
            issued.Credential,
            out short version,
            out byte[] hash));
        Assert.Equal(issued.Version, version);
        Assert.Equal(issued.Hash, hash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v1.short")]
    [InlineData("V1.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("v2.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("v1.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+")]
    [InlineData("v1.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void TryHash_RejectsMalformedOrNonCanonicalCredential(string? credential)
    {
        Assert.False(InvitationCredentialCodec.TryHash(
            credential,
            out short version,
            out byte[] hash));
        Assert.Equal(0, version);
        Assert.Empty(hash);
    }

    [Fact]
    public void Issue_UsesIndependentRandomCredentials()
    {
        IssuedInvitationCredential first = InvitationCredentialCodec.Issue();
        IssuedInvitationCredential second = InvitationCredentialCodec.Issue();

        Assert.NotEqual(first.Credential, second.Credential);
        Assert.NotEqual(first.Hash, second.Hash);
    }
}
