using Legivum.BuildingBlocks.Security;
using Legivum.Modules.Libraries.Features.Invitations;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class InvitationRequestOriginPolicyTests
{
    [Theory]
    [InlineData("umbrel.local:8095", "http://umbrel.local:8095", true)]
    [InlineData("umbrel.local:8095", "http://other.local:8095", false)]
    [InlineData("books.example.org", "http://books.example.org", false)]
    public void IsSameOrigin_FollowsTheAddressOfTheHome(
        string host,
        string origin,
        bool expected)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CanonicalOriginPolicy.InsecureHttpConfigurationKey] = "true",
                [CanonicalOriginPolicy.HomeAddressesConfigurationKey] = "true",
            })
            .Build();
        var context = new DefaultHttpContext();
        context.Request.Host = new HostString(host);
        context.Request.Headers.Origin = origin;

        Assert.Equal(
            expected,
            new InvitationRequestOriginPolicy(configuration).IsSameOrigin(context.Request));
    }
}
