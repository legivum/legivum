using Legivum.BuildingBlocks.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
        var firstDataSource =
            provider.GetRequiredService<NpgsqlDataSource>();
        var secondDataSource =
            provider.GetRequiredService<NpgsqlDataSource>();

        Assert.Same(firstDataSource, secondDataSource);
    }
}
