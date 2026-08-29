using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Sync.Infrastructure;

internal sealed class SyncModelConfiguration : ILegivumModelConfiguration
{
    public int Order => 500;

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new SyncOperationReceiptConfiguration());
    }
}
