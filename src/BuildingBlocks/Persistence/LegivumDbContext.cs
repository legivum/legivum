using Microsoft.EntityFrameworkCore;

namespace Legivum.BuildingBlocks.Persistence;

public sealed class LegivumDbContext(
    DbContextOptions<LegivumDbContext> options,
    IEnumerable<ILegivumModelConfiguration> modelConfigurations) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        foreach (ILegivumModelConfiguration configuration in modelConfigurations)
        {
            configuration.Configure(modelBuilder);
        }
    }
}
