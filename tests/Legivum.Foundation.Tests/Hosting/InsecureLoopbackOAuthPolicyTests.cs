using Legivum.Host.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Legivum.Foundation.Tests.Hosting;

public sealed class InsecureLoopbackOAuthPolicyTests
{
    [Theory]
    [InlineData("http://127.0.0.1:8080")]
    [InlineData("http://[::1]:8080")]
    [InlineData("http://localhost:8080")]
    public void GivenExplicitOptIn_WhenOriginIsHttpLoopback_ThenAllowsDebugTransport(
        string origin)
    {
        IConfiguration configuration = Configuration(true);

        bool allowed = InsecureLoopbackOAuthPolicy.Resolve(
            configuration,
            new Uri(origin));

        Assert.True(allowed);
    }

    [Theory]
    [InlineData("http://192.168.1.20:8080")]
    [InlineData("https://books.example")]
    public void GivenExplicitOptIn_WhenOriginIsNotHttpLoopback_ThenFailsClosed(
        string origin)
    {
        IConfiguration configuration = Configuration(true);

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            InsecureLoopbackOAuthPolicy.Resolve(configuration, new Uri(origin)));

        Assert.Equal(
            "Insecure OAuth transport is inconsistent with the canonical origin.",
            exception.Message);
    }

    [Fact]
    public void GivenNoOptIn_ThenTransportRequirementRemainsEnabled()
    {
        Assert.False(InsecureLoopbackOAuthPolicy.Resolve(
            Configuration(false),
            new Uri("http://127.0.0.1:8080")));
    }

    [Fact]
    public void GivenExplicitHttpOptIn_WhenOriginIsLan_ThenAllowsTransport()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LEGIVUM_ALLOW_INSECURE_HTTP"] = "true",
            })
            .Build();

        Assert.True(InsecureLoopbackOAuthPolicy.Resolve(
            configuration,
            new Uri("http://192.168.1.29:8080")));
        Assert.Throws<InvalidOperationException>(() => InsecureLoopbackOAuthPolicy.Resolve(
            configuration,
            new Uri("https://books.example")));
        Assert.Throws<InvalidOperationException>(() => InsecureLoopbackOAuthPolicy.Resolve(
            configuration,
            new Uri("http://8.8.8.8:8080")));
    }

    private static IConfiguration Configuration(bool enabled) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [InsecureLoopbackOAuthPolicy.ConfigurationKey] = enabled.ToString(),
            })
            .Build();
}
