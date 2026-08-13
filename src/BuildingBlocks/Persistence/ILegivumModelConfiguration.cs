using Microsoft.EntityFrameworkCore;

namespace Legivum.BuildingBlocks.Persistence;

public interface ILegivumModelConfiguration
{
    int Order { get; }

    void Configure(ModelBuilder modelBuilder);
}
