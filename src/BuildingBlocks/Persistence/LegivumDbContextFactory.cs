using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Legivum.BuildingBlocks.Persistence;

public sealed class LegivumDbContextFactory
    : IDesignTimeDbContextFactory<LegivumDbContext>
{
    public LegivumDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<LegivumDbContext>();
        PersistenceOptions.Configure(
            options,
            "Host=localhost;Database=legivum");

        return new LegivumDbContext(options.Options);
    }
}
