using Legivum.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Legivum.Modules.Libraries.Infrastructure;

internal sealed class LibrariesModelConfiguration : ILegivumModelConfiguration
{
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfiguration(new LibraryConfiguration());
        modelBuilder.ApplyConfiguration(new LibraryMembershipConfiguration());
    }
}
