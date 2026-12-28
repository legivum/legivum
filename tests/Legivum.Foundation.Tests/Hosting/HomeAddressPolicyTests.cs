using Legivum.BuildingBlocks.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Legivum.Foundation.Tests.Hosting;

public sealed class HomeAddressPolicyTests
{
    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.7", true)]
    [InlineData("172.31.255.1", true)]
    [InlineData("100.101.102.103", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("[fd12:3456::1]", true)]
    [InlineData("umbrel.local", true)]
    [InlineData("CasaOS", true)]
    [InlineData("books.home.arpa", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("100.128.0.1", false)]
    [InlineData("[2606:4700::1111]", false)]
    [InlineData("books.example.org", false)]
    [InlineData("192.168.1.20.evil.example", false)]
    [InlineData("evil-local.example", false)]
    [InlineData("bad host", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Matches_OnlyAddressesInsideAHome(string? host, bool expected) =>
        Assert.Equal(expected, HomeNetworkAddress.Matches(host));

    [Theory]
    [InlineData(null, "true", "true", "umbrel.local", 8095, "http://umbrel.local:8095/")]
    [InlineData(null, "true", "true", "192.168.1.20", null, "http://192.168.1.20/")]
    [InlineData(null, "true", "true", "books.example.org", null, "http://127.0.0.1:8080/")]
    // Both choices are needed, and an HTTPS address always stays the only one.
    [InlineData(null, "true", null, "umbrel.local", 8095, "http://127.0.0.1:8080/")]
    [InlineData(null, null, "true", "umbrel.local", 8095, "http://127.0.0.1:8080/")]
    [InlineData("https://books.example.org", "true", "true", "umbrel.local", 8095, "https://books.example.org/")]
    [InlineData("http://192.168.1.29:8080", "true", null, "192.168.1.30", 8080, "http://192.168.1.29:8080/")]
    public void ResolveForRequest_FollowsTheAddressOnlyInsideAHome(
        string? origin,
        string? insecure,
        string? home,
        string host,
        int? port,
        string expected)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CanonicalOriginPolicy.ConfigurationKey] = origin,
                [CanonicalOriginPolicy.InsecureHttpConfigurationKey] = insecure,
                [CanonicalOriginPolicy.HomeAddressesConfigurationKey] = home,
            })
            .Build();

        Assert.Equal(
            new Uri(expected),
            CanonicalOriginPolicy.ResolveForRequest(configuration, host, port));
    }
}
