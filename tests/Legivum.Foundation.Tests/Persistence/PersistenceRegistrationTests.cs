using Legivum.BuildingBlocks.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Legivum.Foundation.Tests.Persistence;

public sealed class PersistenceRegistrationTests
{
    [Fact]
    public async Task AddLegivumPersistence_WhenConfigured_RegistersOneContextAndDataSource()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Database"] =
                        "Host=127.0.0.1;Database=legivum",
                })
            .Build();
        var services = new ServiceCollection();

        services.AddLegivumPersistence(configuration);

        Assert.Single(
            services,
            descriptor =>
                descriptor.ServiceType == typeof(LegivumDbContext));

        await using var provider = services.BuildServiceProvider();
        var healthOptions = provider
            .GetRequiredService<IOptions<HealthCheckServiceOptions>>()
            .Value;
        var readiness = Assert.Single(healthOptions.Registrations);
        var firstDataSource =
            provider.GetRequiredService<NpgsqlDataSource>();
        var secondDataSource =
            provider.GetRequiredService<NpgsqlDataSource>();

        Assert.Same(firstDataSource, secondDataSource);
        Assert.Equal("database-schema", readiness.Name);
        Assert.Equal(
            HealthStatus.Unhealthy,
            readiness.FailureStatus);
        Assert.Equal(TimeSpan.FromSeconds(3), readiness.Timeout);
        Assert.Equal(["ready"], readiness.Tags);
    }

    // Without it every program complains about a missing Kerberos library.
    [Theory]
    [InlineData("Host=127.0.0.1;Database=legivum", GssEncryptionMode.Disable)]
    [InlineData(
        "Host=127.0.0.1;Database=legivum;GSS Encryption Mode=Require",
        GssEncryptionMode.Require)]
    public async Task AddLegivumPersistence_TriesKerberosOnlyWhenAsked(
        string connectionString,
        GssEncryptionMode expected)
    {
        var services = new ServiceCollection();
        services.AddLegivumPersistence(
            new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:Database"] = connectionString,
                    })
                .Build());

        await using var provider = services.BuildServiceProvider();
        var used = new NpgsqlConnectionStringBuilder(
            provider.GetRequiredService<NpgsqlDataSource>().ConnectionString);

        Assert.Equal(expected, used.GssEncryptionMode);
        Assert.Equal("legivum", used.Database);
    }
}
