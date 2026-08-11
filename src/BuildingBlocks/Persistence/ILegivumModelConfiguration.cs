using Microsoft.EntityFrameworkCore;

namespace Legivum.BuildingBlocks.Persistence;

public interface ILegivumModelConfiguration
{
    void Configure(ModelBuilder modelBuilder);
}
