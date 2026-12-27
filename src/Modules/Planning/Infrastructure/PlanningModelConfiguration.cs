using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Planning.Infrastructure;

internal sealed class PlanningModelConfiguration : ILegivumModelConfiguration
{
    public int Order => 700;

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new BookListConfiguration());
        modelBuilder.ApplyConfiguration(new BookListEntryConfiguration());
        modelBuilder.ApplyConfiguration(new ReadingGoalConfiguration());
    }
}
