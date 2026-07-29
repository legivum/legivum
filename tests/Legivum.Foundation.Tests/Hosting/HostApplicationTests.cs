using System.Net;
using Legivum.Host;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Foundation.Tests.Hosting;

public sealed class HostApplicationTests
{
    [Fact]
    public async Task HostApplication_WhenStarted_BindsAndStopsCleanly()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var app = HostApplication.Build(
        [
            "--urls",
            "http://127.0.0.1:0",
            "--ConnectionStrings:Database",
            "Host=127.0.0.1;Database=legivum",
        ]);

        await app.StartAsync(timeout.Token);

        try
        {
            var server = app.Services.GetRequiredService<IServer>();
            var addresses = server.Features.Get<IServerAddressesFeature>();
            var address = Assert.Single(addresses?.Addresses ?? []);
            using var client = new HttpClient
            {
                BaseAddress = new Uri(address),
            };

            using var response = await client.GetAsync(
                "/not-a-product-route",
                timeout.Token);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await app.StopAsync(timeout.Token);
        }
    }

    [Fact]
    public void HostApplication_WithoutDatabaseConnectionString_FailsSafely()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => HostApplication.Build(
            [
                "--ConnectionStrings:Database=",
            ]));

        Assert.Equal(
            "The Database connection string is required.",
            exception.Message);
    }
}
