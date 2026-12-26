using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Legivum.Migrator;

internal static class MigrationRunner
{
    /// <summary>
    /// Waits until the database takes connections. Compose files ask for this
    /// order, but not every version of Docker Compose keeps to it. A wrong
    /// password or a missing database is not waited for.
    /// </summary>
    internal static async Task WaitForDatabaseAsync(
        IServiceProvider services,
        TimeSpan patience,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Not through the DbContext, which hides a failure worth waiting for
        // inside an InvalidOperationException.
        var dataSource = services.GetRequiredService<NpgsqlDataSource>();
        long started = TimeProvider.System.GetTimestamp();
        while (true)
        {
            try
            {
                await using NpgsqlConnection connection =
                    await dataSource.OpenConnectionAsync(cancellationToken);
                return;
            }
            catch (NpgsqlException exception) when (
                exception.IsTransient &&
                TimeProvider.System.GetElapsedTime(started) < patience)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
    }

    internal static async Task RunAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider
            .GetRequiredService<LegivumDbContext>();
        await dbContext.Database.MigrateAsync(cancellationToken);
    }
}
