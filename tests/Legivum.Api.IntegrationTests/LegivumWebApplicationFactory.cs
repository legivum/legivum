using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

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
        // The fixed runtime key-ring path is not writable in tests and cannot be
        // redirected through configuration. Override the persistence target
        // through the test-services composition seam, which re-runs
        // PersistKeysToFileSystem after the production default and therefore wins.
        builder.ConfigureTestServices(services =>
            services
                .AddDataProtection()
                .PersistKeysToFileSystem(
                    new DirectoryInfo(
                        Path.Combine(
                            Path.GetTempPath(),
                            $"legivum-dp-tests-{Guid.NewGuid():N}"))));
    }
}
