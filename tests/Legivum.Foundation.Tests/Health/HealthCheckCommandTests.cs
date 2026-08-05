using Legivum.Host.Health;
using Xunit;

namespace Legivum.Foundation.Tests.Health;

public sealed class HealthCheckCommandTests
{
    [Fact]
    public void IsRequested_WhenFlagIsPresent_ReturnsTrue()
    {
        Assert.True(HealthCheckCommand.IsRequested(["--health-check"]));
        Assert.True(HealthCheckCommand.IsRequested(
            ["--environment=Production", "--health-check"]));
    }

    [Fact]
    public void IsRequested_WhenFlagIsAbsent_ReturnsFalse()
    {
        Assert.False(HealthCheckCommand.IsRequested([]));
        Assert.False(HealthCheckCommand.IsRequested(["--urls=http://+:8080"]));
        Assert.False(HealthCheckCommand.IsRequested(["--health"]));
    }

    [Theory]
    [InlineData("http://+:8080", "http://localhost:8080/health/ready")]
    [InlineData("http://*:9000", "http://localhost:9000/health/ready")]
    [InlineData("http://0.0.0.0:5000", "http://localhost:5000/health/ready")]
    [InlineData("http://[::]:8080", "http://localhost:8080/health/ready")]
    [InlineData(
        "https://+:8443;http://+:8080",
        "http://localhost:8080/health/ready")]
    [InlineData("http://+:8080/", "http://localhost:8080/health/ready")]
    // A malformed http entry is skipped and a later valid entry wins.
    [InlineData("http://:bad;http://+:9000", "http://localhost:9000/health/ready")]
    [InlineData("http://;http://+:9100", "http://localhost:9100/health/ready")]
    // An out-of-range explicit port is malformed; scanning continues.
    [InlineData("http://+:99999;http://+:7000", "http://localhost:7000/health/ready")]
    // An http entry without an explicit port resolves to the http default 80.
    [InlineData("http://+", "http://localhost:80/health/ready")]
    [InlineData("http://localhost", "http://localhost:80/health/ready")]
    [InlineData("http://+/health", "http://localhost:80/health/ready")]
    [InlineData("http://+:99999;http://+", "http://localhost:80/health/ready")]
    public void ResolveProbeUrl_MapsBindToLoopbackReadiness(
        string urls,
        string expected)
    {
        Assert.Equal(new Uri(expected), HealthCheckCommand.ResolveProbeUrl(urls));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tcp://+:5000")]
    public void ResolveProbeUrl_WhenUnset_UsesDefaultLoopbackPort(string? urls)
    {
        Assert.Equal(
            new Uri("http://localhost:8080/health/ready"),
            HealthCheckCommand.ResolveProbeUrl(urls));
    }
}
