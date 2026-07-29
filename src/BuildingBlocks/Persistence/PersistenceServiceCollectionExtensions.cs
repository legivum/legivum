using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Legivum.BuildingBlocks.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    private const string ConnectionStringName = "Database";
    private const string MissingConnectionStringMessage =
        "The Database connection string is required.";

    public static IServiceCollection AddLegivumPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(
            ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                MissingConnectionStringMessage);
        }

        services.AddSingleton<NpgsqlDataSource>(
            _ => NpgsqlDataSource.Create(connectionString));
        services.AddDbContext<LegivumDbContext>(
            (serviceProvider, options) =>
                PersistenceOptions.Configure(
                    options,
                    serviceProvider.GetRequiredService<NpgsqlDataSource>()));

        return services;
    }
}
