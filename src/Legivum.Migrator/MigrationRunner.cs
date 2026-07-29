using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Legivum.Migrator;

internal static class MigrationRunner
{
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
