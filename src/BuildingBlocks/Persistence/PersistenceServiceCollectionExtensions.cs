using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Legivum.BuildingBlocks.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    private const string ReadinessCheckName =
        "database-schema";

    private static readonly TimeSpan ReadinessTimeout =
        TimeSpan.FromSeconds(3);

    public static IServiceCollection AddLegivumPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString =
            DatabaseConnectionStringResolver.Resolve(configuration);

        services.AddSingleton<NpgsqlDataSource>(
            _ => NpgsqlDataSource.Create(connectionString));
        services.AddDbContext<LegivumDbContext>(
            (serviceProvider, options) =>
                PersistenceOptions.Configure(
                    options,
                    serviceProvider.GetRequiredService<NpgsqlDataSource>()));
        services
            .AddHealthChecks()
            .AddCheck<DatabaseReadinessHealthCheck>(
                ReadinessCheckName,
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready"],
                timeout: ReadinessTimeout);

        return services;
    }
}
