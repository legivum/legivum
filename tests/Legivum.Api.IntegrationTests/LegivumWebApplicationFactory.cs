using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Legivum.Api.IntegrationTests;

public sealed class LegivumWebApplicationFactory
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting(
            "ConnectionStrings:Database",
            "Host=127.0.0.1;Database=legivum_test");
        builder.UseSetting(
            "Legivum:DataProtection:KeyRingPath",
            Path.Combine(
                Path.GetTempPath(),
                $"legivum-dp-tests-{Guid.NewGuid():N}"));
    }
}
